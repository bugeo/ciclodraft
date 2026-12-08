using CicloDraft.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Polygonize;

namespace CicloDraft.Model;

/// <summary>
/// Cutter: con un elemento selezionato si mettono due punti; la linea tra i due taglia l'elemento in due.
/// Un tracciato resta un tracciato (due tratti della stessa linea, con larghezze e variatori al loro posto);
/// un poligono diventa due poligoni. Un riempimento tra due bordi diventa prima un poligono.
/// </summary>
public partial class Editor
{
    /// <summary>Primo punto della linea di taglio.</summary>
    public V2? CutStart;

    public static bool CanCut(Element? e) => e is { Error: null, IsPoint: false, IsJunction: false } && e.Polygon.Count >= 3;

    public void StartCut()
    {
        if (Selected is not { } e || !CanCut(e)) { Message = "Seleziona l'elemento da tagliare."; NotifyAll(); return; }
        if (Mode != Mode.Idle) CancelDraft(false);
        Mode = Mode.Cut; CutStart = null;
        Message = $"Taglia {e.Name}: clic sul primo punto della linea di taglio, poi sul secondo, da una parte all'altra dell'elemento. Esc annulla.";
        NotifyAll();
    }

    public void CutClick(V2 w)
    {
        if (Mode != Mode.Cut || Selected is not { } e) return;
        if (CutStart is not { } a) { CutStart = w; Message = $"Taglia {e.Name}: clic sul secondo punto."; NotifyAll(); return; }
        if (V2.Dist(a, w) < 0.2) return;
        var other = CutElement(e, a, w, out var err, out bool converted);
        CutStart = null;
        if (other == null) { Message = err ?? "Taglio non riuscito."; NotifyAll(); return; }
        Project.Regenerate();
        Mode = Mode.Idle;
        Selected = other;   // dopo il taglio si continua dal pezzo successivo
        Message = $"{e.Name} tagliato in due: {e.Name} ({e.Metrics.Area:0.0} m²) e {other.Name} ({other.Metrics.Area:0.0} m²)."
                  + (converted ? " Era un riempimento: i due pezzi sono poligoni." : "");
        NotifyAll();
    }

    /// <summary>Taglia l'elemento con il segmento a–w: restituisce il pezzo nuovo (quello dopo il taglio), o null con il motivo.</summary>
    Element? CutElement(Element e, V2 a, V2 w, out string? err, out bool converted)
    {
        err = null; converted = false;
        Element? other;
        var deps = Dependents(e);
        if (e.Mode == ElementMode.Offset && !e.IsBounded) other = CutTrack(e, a, w, out err);
        else
        {
            if (e.Mode != ElementMode.Polygon)
            {
                // riempimento: prima diventa un poligono (con il contorno di adesso)
                if (PolygonConversionBlocker() is { } why) { err = why; return null; }
                if (CutPieces(e.Polygon, a, w) == null) { err = "La linea di taglio deve attraversare l'elemento da una parte all'altra. Rifai i due punti."; return null; }
                FreezeLinksTo(e.Id);
                MakePolygon(e, CleanRing(e.Polygon));
                Project.Regenerate();
                converted = true;
            }
            other = CutPolygon(e, a, w, out err);
        }
        if (other == null) return null;
        Project.Regenerate();
        if (deps.Count > 0) { FixDependents(e, other, deps, _cutGuideStation); Project.Regenerate(); }
        // intersezioni agganciate: la testata finale ora è del nuovo pezzo; per i poligoni vale il pezzo più vicino alla testata
        foreach (var j in Project.Elements.Where(x => x.IsJunction))
            foreach (var l in j.Legs.Where(l => l.El == e.Id))
            {
                if (l.End == 1 && _cutGuideStation != null) l.El = other.Id;
                else if (l.End < 0 || _cutGuideStation == null)
                {
                    var p = new V2(l.X, l.Y);
                    double De(Element x) => x.Polygon.Count >= 3 ? PL.Project(new List<V2>(x.Polygon) { x.Polygon[0] }, p).Distance : double.MaxValue;
                    if (De(other) < De(e)) l.El = other.Id;
                    if (l.End >= 0) l.End = -1;   // diventato poligono: la testata è il lato più vicino
                }
            }
        return other;
    }

    /// <summary>Nuovo elemento uguale a e (stesso tipo, gruppo e opzioni), messo subito dopo di lui.</summary>
    Element Twin(Element e)
    {
        var c = e.CloneAs(Project.NextId++);
        c.Name = Project.NewName(e.Type);
        Project.Elements.Insert(Project.Elements.IndexOf(e) + 1, c);
        return c;
    }

    // ───────────── poligono ─────────────

    /// <summary>Pezzi del contorno tagliato dal segmento a–b (allungato di poco), o null se il segmento non lo attraversa.</summary>
    static List<Polygon>? CutPieces(List<V2> ring, V2 a, V2 b)
    {
        var poly = Project.ToNts(ring);
        if (poly == null) return null;
        NetTopologySuite.Geometries.Geometry g = poly.IsValid ? poly : poly.Buffer(0);
        var d = (b - a).Norm() * 0.02;
        var gf = new GeometryFactory();
        var cut = gf.CreateLineString(new[] { new Coordinate(a.X - d.X, a.Y - d.Y), new Coordinate(b.X + d.X, b.Y + d.Y) });
        var pz = new Polygonizer();
        pz.Add(g.Boundary.Union(cut));
        var pieces = pz.GetPolygons().OfType<Polygon>()
            .Where(p => p.Area > 0.01 && g.Contains(p.InteriorPoint)).OrderByDescending(p => p.Area).ToList();
        return pieces.Count >= 2 ? pieces : null;
    }

    /// <summary>Contorno di un pezzo nel formato degli elementi: l'esterno; con un foro, anello esterno chiuso + foro chiuso.</summary>
    static List<V2> PieceRing(Polygon p)
    {
        var ext = p.ExteriorRing.Coordinates.Select(c => new V2(c.X, c.Y)).ToList();
        if (p.NumInteriorRings == 0) { ext.RemoveAt(ext.Count - 1); return CleanRing(ext); }
        var hole = p.GetInteriorRingN(0).Coordinates.Select(c => new V2(c.X, c.Y)).ToList();
        return ext.Concat(hole).ToList();
    }

    Element? CutPolygon(Element e, V2 a, V2 b, out string? err)
    {
        err = null;
        _cutGuideStation = null;
        var pieces = CutPieces(e.Polygon, a, b);
        if (pieces == null) { err = "La linea di taglio deve attraversare l'elemento da una parte all'altra. Rifai i due punti."; return null; }
        FreezeLinksTo(e.Id);
        MakePolygon(e, PieceRing(pieces[0]));
        Element? first = null;
        foreach (var pc in pieces.Skip(1))
        {
            var c = Twin(e);
            c.Base = new EdgeRef(EdgeKind.Road, -1);   // la sua linea si crea in MakePolygon
            MakePolygon(c, PieceRing(pc));
            first ??= c;
        }
        return first;
    }

    // ───────────── tracciato ─────────────

    /// <summary>Progressive (sulla linea) dove la retta per a e b la attraversa, con la distanza dal segmento a–b (0 se dentro).</summary>
    static List<(double s, double off)> Crossings(List<V2> line, V2 a, V2 b)
    {
        var res = new List<(double, double)>();
        var u = b - a; double ul = u.Len;
        if (ul < 1e-9) return res;
        double Side(V2 p) => u.X * (p.Y - a.Y) - u.Y * (p.X - a.X);
        double acc = 0;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var p = line[i]; var q = line[i + 1]; double len = V2.Dist(p, q);
            double dp = Side(p), dq = Side(q);
            if (len > 1e-9 && (dp <= 0 && dq >= 0 || dp >= 0 && dq <= 0) && Math.Abs(dp - dq) > 1e-12)
            {
                double t = dp / (dp - dq);
                var x = p + (q - p) * t;
                double along = V2.Dot(x - a, u) / (ul * ul);   // 0..1 dentro il segmento
                double off = along < 0 ? -along * ul : along > 1 ? (along - 1) * ul : 0;
                res.Add((acc + t * len, off));
            }
            acc += len;
        }
        return res;
    }

    /// <summary>Divide una linea (con i suoi punti chiave) nella progressiva s: (prima, dopo).</summary>
    static (RoadEdge a, RoadEdge b) SplitEdge(RoadEdge ed, double s, RoadEdge into)
    {
        var pts = ed.Points; double L = PL.Length(pts);
        var cut = PL.PointAt(pts, s);
        var p1 = PL.Dedup(PL.Sub(pts, 0, s)); var p2 = PL.Dedup(PL.Sub(pts, s, L));
        if (ed.Anchors is { } an)
        {
            var a1 = new List<EdgeAnchor>(); var a2 = new List<EdgeAnchor>();
            foreach (var k in an)
            {
                double st = PL.Project(pts, new V2(k.X, k.Y)).Station;
                if (st < s - 0.01) a1.Add(k); else if (st > s + 0.01) a2.Add(k);
            }
            if (a1.Count > 0) { a1[^1].Follow = false; a1[^1].Curve = false; }
            if (a2.Count > 0) a2[0].Curve = false;
            a1.Add(new EdgeAnchor { X = cut.X, Y = cut.Y });
            a2.Insert(0, new EdgeAnchor { X = cut.X, Y = cut.Y });
            ed.Anchors = a1; into.Anchors = a2;
        }
        else into.Anchors = null;
        ed.Points = p1; into.Points = p2;
        return (ed, into);
    }

    Element? CutTrack(Element e, V2 a, V2 b, out string? err)
    {
        err = null;
        var baseLine = Project.GetEdge(e.Base);
        if (baseLine == null) { err = "La linea dell'elemento non esiste più."; return null; }
        double L = PL.Length(baseLine);
        double s0 = Math.Clamp(Math.Min(e.Start, e.End), 0, L);
        double s1 = e.ToEnd ? L : Math.Clamp(Math.Max(e.Start, e.End), 0, L);
        // dove la linea di taglio attraversa la linea dell'elemento (dentro il suo tratto, non troppo vicino ai capi)
        var mid = (a + b) * 0.5;
        var cands = Crossings(baseLine, a, b).Where(c => c.s > s0 + 0.3 && c.s < s1 - 0.3)
            .OrderBy(c => c.off).ThenBy(c => V2.Dist(PL.PointAt(baseLine, c.s), mid)).ToList();
        if (cands.Count == 0 || cands[0].off > Math.Max(5, e.MaxProfileWidth * 2))
        { err = "La linea di taglio deve attraversare l'elemento (lontano dai suoi capi). Rifai i due punti."; return null; }
        double sb = cands[0].s;
        // progressiva del taglio sulla guida dell'elemento (che va al contrario se l'elemento percorre la linea all'indietro)
        double sg = e.Reverse ? s1 - sb : sb - s0;
        _cutGuideStation = sg;
        var c = Twin(e);
        var own = e.Base.Kind == EdgeKind.Road && Project.FindEdge(e.Base.Id) is { } be && be.Owner == e.Id ? be : null;
        if (own != null)
        {
            // linea propria: si divide in due linee, una per pezzo
            var ne = Project.AddEdge("Linea di " + c.Name); ne.Owner = c.Id;
            SplitEdge(own, sb, ne);
            // il pezzo dove comincia la guida resta all'elemento originale (con le sue larghezze); l'altro va alla copia
            if (e.Reverse)
            {
                // la linea propria va scambiata: l'originale prende il tratto dopo il taglio
                (own.Points, ne.Points) = (ne.Points, own.Points);
                (own.Anchors, ne.Anchors) = (ne.Anchors, own.Anchors);
            }
            e.Start = 0; e.End = PL.Length(own.Points); e.ToEnd = true;
            c.Base = new EdgeRef(EdgeKind.Road, ne.Id); c.Start = 0; c.End = PL.Length(ne.Points); c.ToEnd = true;
        }
        else
        {
            // linea condivisa: due tratti della stessa linea
            if (!e.Reverse) { e.End = sb; e.Start = s0; e.ToEnd = false; c.Start = sb; c.End = s1; }
            else { c.Start = s0; c.End = sb; c.ToEnd = false; e.Start = sb; e.End = s1; }
        }
        // la copia comincia dal taglio: larghezze e variatori si spostano indietro (quelli già passati valgono per intero)
        foreach (var p in c.Profile) p.T -= sg;
        foreach (var v in c.Variators) { v.T1 -= sg; v.T2 -= sg; }
        foreach (var sw in c.SideSwitches) { sw.From -= sg; sw.To -= sg; }
        // i punti di altre linee agganciati oltre il taglio passano alla copia
        foreach (var ed in Project.Edges)
            foreach (var k in ed.Anchors ?? new())
                if (k.El == e.Id && k.S > sg) { k.El = c.Id; k.S -= sg; }
        return c;
    }

    // ───────────── elementi disegnati lungo un lato dell'elemento tagliato ─────────────

    /// <summary>Progressiva del taglio sulla guida dell'elemento tagliato (null = poligono: i lati cambiano del tutto).</summary>
    double? _cutGuideStation;

    sealed record Dep(Element D, EdgeKind Kind, List<V2> Line, double GA, double GB);

    /// <summary>Elementi che usano come linea un lato dell'elemento (prima del taglio): il tratto che usano e dove sta sulla sua guida.</summary>
    List<Dep> Dependents(Element e)
    {
        var res = new List<Dep>();
        foreach (var d in Project.Elements)
        {
            if (d == e || d.Base.Kind == EdgeKind.Road || d.Base.Id != e.Id || Project.GetEdge(d.Base) is not { } full) continue;
            double L = PL.Length(full);
            double s0 = Math.Clamp(Math.Min(d.Start, d.End), 0, L), s1 = d.ToEnd ? L : Math.Clamp(Math.Max(d.Start, d.End), 0, L);
            var line = PL.Dedup(PL.Sub(full, s0, s1));
            if (line.Count < 2) continue;
            double ga = e.Guide.Count >= 2 ? PL.Project(e.Guide, line[0]).Station : 0, gb = e.Guide.Count >= 2 ? PL.Project(e.Guide, line[^1]).Station : 0;
            res.Add(new Dep(d, d.Base.Kind, line, ga, gb));
        }
        return res;
    }

    /// <summary>
    /// Dopo il taglio: chi stava tutto oltre il taglio passa al nuovo pezzo; chi lo attraversa prende una linea sua,
    /// agganciata ai due pezzi (così continua a seguirli). Se l'elemento era un poligono, la linea resta com'era.
    /// </summary>
    void FixDependents(Element e, Element c, List<Dep> deps, double? sg)
    {
        foreach (var dp in deps)
        {
            var d = dp.D;
            int sd = dp.Kind == EdgeKind.Inner ? -1 : 1;
            double lo = Math.Min(dp.GA, dp.GB), hi = Math.Max(dp.GA, dp.GB);
            if (sg is { } g && hi <= g + 0.05) continue;   // tutto prima del taglio: resta così
            if (sg is { } g2 && lo >= g2 - 0.05 && Project.GetEdge(new EdgeRef(dp.Kind, c.Id)) is { } nl)
            {
                // tutto oltre il taglio: lo stesso lato del nuovo pezzo
                d.Base = new EdgeRef(dp.Kind, c.Id);
                double a = PL.Project(nl, dp.Line[0]).Station, b = PL.Project(nl, dp.Line[^1]).Station;
                bool toEnd = d.ToEnd && Math.Max(a, b) > PL.Length(nl) - 0.05;
                d.Start = Math.Min(a, b); d.End = Math.Max(a, b); d.ToEnd = toEnd;
                continue;
            }
            // linea propria al posto del lato
            var own = Project.AddEdge("Linea di " + d.Name); own.Owner = d.Id;
            own.Points = new List<V2>(dp.Line);
            if (sg is { } g3)
            {
                bool fwd = dp.GA <= dp.GB;
                // sul nuovo pezzo si parte mezzo metro dopo il taglio: i due capi al taglio quasi coincidono e,
                // presi nell'ordine sbagliato, farebbero tornare indietro la linea
                double k = Math.Min(0.5, Math.Abs((fwd ? dp.GB : dp.GA) - g3) / 2);
                var first = fwd ? (el: e, s0: dp.GA, s1: g3) : (el: c, s0: dp.GA - g3, s1: k);
                var second = fwd ? (el: c, s0: k, s1: dp.GB - g3) : (el: e, s0: g3, s1: dp.GB);
                own.Anchors = new List<EdgeAnchor>
                {
                    new() { X = dp.Line[0].X, Y = dp.Line[0].Y, El = first.el.Id, S = first.s0, Sd = sd, Follow = true },
                    new() { X = dp.Line[0].X, Y = dp.Line[0].Y, El = first.el.Id, S = first.s1, Sd = sd },
                    new() { X = dp.Line[^1].X, Y = dp.Line[^1].Y, El = second.el.Id, S = second.s0, Sd = sd, Follow = true },
                    new() { X = dp.Line[^1].X, Y = dp.Line[^1].Y, El = second.el.Id, S = second.s1, Sd = sd },
                };
            }
            else own.Anchors = null;
            d.Base = new EdgeRef(EdgeKind.Road, own.Id);
            d.Start = 0; d.End = PL.Length(dp.Line); d.ToEnd = true;
        }
        Project.Regenerate();
        foreach (var dp in deps) if (Project.FindEdge(dp.D.Base.Id) is { Owner: var o } oe && o == dp.D.Id && dp.D.Base.Kind == EdgeKind.Road) { dp.D.End = PL.Length(oe.Points); }
    }
}
