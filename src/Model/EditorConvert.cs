using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Conversione di un tracciato da una modalità all'altra: un bordo ↔ due bordi, interasse → un bordo o due bordi.
/// L'elemento resta dov'è e con la stessa forma (a parte la larghezza, che con un bordo diventa costante: la media);
/// il bordo interno (Inner) e quello esterno (Outer) restano dalla stessa parte, così gli elementi agganciati non si spostano.
/// </summary>
public partial class Editor
{
    public enum TrackKind { None, OneBorder, TwoBorders, Axis, Fill }

    public static TrackKind KindOf(Element e) => e.Mode switch
    {
        ElementMode.Polygon => TrackKind.None,
        ElementMode.Fill => e.TwoLines ? TrackKind.TwoBorders : TrackKind.Fill,
        _ => e.Centered ? TrackKind.Axis : TrackKind.OneBorder
    };

    /// <summary>Nuova linea dell'elemento, con i punti dati (senza agganci).</summary>
    RoadEdge OwnLine(Element e, List<V2> pts, string name)
    {
        var ed = Project.AddEdge(name + " di " + e.Name);
        ed.Owner = e.Id; ed.Points = PL.Dedup(pts); ed.Anchors = null;
        return ed;
    }

    RoadEdge? OwnEdge(EdgeRef? r, Element e) => r is { Kind: EdgeKind.Road } rr && Project.FindEdge(rr.Id) is { } x && x.Owner == e.Id ? x : null;

    /// <summary>Toglie una linea dell'elemento se non la usa nessun altro.</summary>
    void DropOwnLine(RoadEdge? ed, Element e)
    {
        if (ed == null || ed.Owner != e.Id) return;
        if (Project.Elements.Any(x => x != e && Project.UsersOfEdge(ed.Id).Contains(x))) { ed.Owner = -1; return; }
        Project.Edges.Remove(ed);
    }

    /// <param name="keepRight">Da due bordi a uno: true = resta la linea di destra, false = quella di sinistra (null = la linea principale).</param>
    public void ConvertSelected(TrackKind to, bool? keepRight = null)
    {
        if (Selected is not { Error: null } e) return;
        var from = KindOf(e);
        if (to == TrackKind.Axis) { ConvertToAxis(e); return; }
        if (from == to || from == TrackKind.None || to is TrackKind.None or TrackKind.Fill) return;
        if (e.Inner.Count < 2 || e.Outer.Count < 2) return;
        var inner = new List<V2>(e.Inner); var outer = new List<V2>(e.Outer);
        double wMean = e.Metrics.WMean > 0.05 ? e.Metrics.WMean : e.Width;
        var baseOwn = OwnEdge(e.Base, e);
        var otherOwn = OwnEdge(e.Other, e);
        // da due bordi a uno, tenendo la linea dell'altro lato: le due linee si scambiano i ruoli
        if (to == TrackKind.OneBorder && from == TrackKind.TwoBorders && keepRight is { } kr && BaseIsRight(e) is { } br && kr != br && e.Other is { } oref)
        {
            (inner, outer) = (outer, inner);
            (baseOwn, otherOwn) = (otherOwn, baseOwn);
            e.Base = oref; e.Start = 0; e.End = Project.GetEdge(oref) is { } og ? PL.Length(og) : e.End; e.ToEnd = true; e.Reverse = false;
        }

        // la linea del bordo interno: si tiene quella che c'è (anche se è il bordo di un altro elemento, così resta agganciata);
        // l'interasse invece sta in mezzo all'elemento, e il bordo interno diventa una linea nuova
        if (from == TrackKind.Axis)
        {
            var nb = OwnLine(e, inner, "Linea");
            e.Base = new EdgeRef(EdgeKind.Road, nb.Id); e.Start = 0; e.End = PL.Length(nb.Points); e.ToEnd = true; e.Reverse = false;
            DropOwnLine(baseOwn, e);
            baseOwn = nb;
        }
        if (to == TrackKind.TwoBorders)
        {
            var no = OwnLine(e, outer, "Linea");
            DropOwnLine(otherOwn, e);
            e.Other = new EdgeRef(EdgeKind.Road, no.Id);
            e.Mode = ElementMode.Fill; e.TwoLines = true; e.Centered = false;
            e.LeftBounds = new(); e.RightBounds = new(); e.Profile = new(); e.Variators = new(); e.SideSwitches = new();
            Project.Regenerate();
            NameLines(e);
            Message = $"{e.Name} ora sta tra due bordi: modifica la linea a destra o quella a sinistra.";
        }
        else // un bordo
        {
            // il lato è quello verso il bordo esterno, rispetto al verso del bordo interno
            double L = PL.Length(inner);
            var mid = PL.PointAt(inner, L / 2); var n = PL.TangentAt(inner, L / 2).LeftNormal;
            e.Side = V2.Dot(PL.Project(outer, mid).Point - mid, n) >= 0 ? 1 : -1;
            // larghezza: distanza media del bordo esterno dalla linea (smussata come la userà l'elemento)
            var gs = PL.Simplify(inner, e.Smooth);
            double OL = PL.Length(outer), sum = 0; int cnt = 0;
            for (double s = OL * 0.02; s <= OL * 0.98; s += 0.5) { sum += PL.Project(gs, PL.PointAt(outer, s)).Distance; cnt++; }
            e.Width = Math.Round(cnt > 0 ? sum / cnt : wMean, 2);
            DropOwnLine(otherOwn, e);
            e.Other = null; e.Mode = ElementMode.Offset; e.Centered = false; e.TwoLines = false;
            e.LeftBounds = new(); e.RightBounds = new(); e.Profile = new(); e.Variators = new(); e.SideSwitches = new();
            if (baseOwn != null) baseOwn.Name = "Linea di " + e.Name;
            Message = $"{e.Name} ora ha un bordo solo, largo {e.Width:0.00} m: cambia la larghezza se serve.";
        }
        Project.Regenerate();
        NotifyAll();
    }

    /// <summary>
    /// Da un bordo (o da due bordi) a interasse: la nuova linea passa a metà dell'elemento, che resta dov'è. Se la larghezza
    /// non è costante, ogni vertebra (punto della nuova linea) prende la larghezza che l'elemento ha lì. Gli elementi
    /// agganciati ai suoi lati restano sullo stesso contorno.
    /// </summary>
    void ConvertToAxis(Element e)
    {
        var from = KindOf(e);
        if (from is not (TrackKind.OneBorder or TrackKind.TwoBorders) || e.Inner.Count < 2 || e.Outer.Count < 2) return;
        var inner = new List<V2>(e.Inner); var outer = new List<V2>(e.Outer);
        var mid = e.MidLine();
        if (mid.Count < 2) { Message = "Non riesco a trovare la linea a metà dell'elemento."; NotifyAll(); return; }
        // verso: lo stesso della linea dell'elemento; vertici essenziali (le curve restano curve)
        mid = PL.Simplify(PL.Dedup(mid), 0.03);
        // dove la larghezza cambia (variatori, punti di larghezza) serve un punto: lì nasce una vertebra con la sua larghezza
        if (e.Guide.Count >= 2)
            foreach (var bt in e.WidthBreaks.Distinct().OrderBy(t => t))
            {
                double sm = PL.Project(mid, PL.PointAt(e.Guide, bt)).Station;
                if (mid.Count < 2 || sm <= 0.05 || sm >= PL.Length(mid) - 0.05) continue;
                double acc0 = 0; int ins = -1;
                for (int i = 1; i < mid.Count; i++)
                {
                    double l = V2.Dist(mid[i - 1], mid[i]);
                    if (sm < acc0 + l) { if (sm - acc0 > 0.05 && acc0 + l - sm > 0.05) ins = i; break; }
                    acc0 += l;
                }
                if (ins > 0) mid.Insert(ins, PL.PointAt(mid, sm));
            }
        // larghezza in un punto della linea di mezzo: il doppio della distanza dal lato più vicino (sugli spigoli il lato
        // all'interno della curva sta più lontano, lungo la bisettrice)
        double W(V2 p) => 2 * Math.Min(PL.Project(inner, p).Distance, PL.Project(outer, p).Distance);
        var widths = mid.Select(W).ToList();
        bool constant = widths.Max() - widths.Min() < 0.03;
        double Lm = PL.Length(mid);
        var mm = PL.PointAt(mid, Lm / 2); var nn = PL.TangentAt(mid, Lm / 2).LeftNormal;
        bool innerLeft = V2.Dot(PL.Project(inner, mm).Point - mm, nn) >= 0;   // con l'interasse «Inner» è il lato sinistro

        // punti agganciati a questo elemento (anche i nodi di bordo delle vertebre di altri elementi): dove stanno ora
        var linked = new List<(EdgeAnchor a, V2 q)>();
        foreach (var ed0 in Project.Edges)
            foreach (var k0 in ed0.Anchors ?? new())
                if (k0.El == e.Id) linked.Add((k0, Project.AnchorPoint(e, k0.S, k0.Sd) ?? new V2(k0.X, k0.Y)));
        // da un bordo: quel bordo resta il riferimento; ogni vertebra è agganciata col nodo che sta su di lui
        int refSide = from == TrackKind.OneBorder ? -e.Side : 0;
        var refLine = from == TrackKind.OneBorder ? new List<V2>(e.Guide) : null;

        var baseOwn = OwnEdge(e.Base, e); var otherOwn = OwnEdge(e.Other, e);
        var origAnchors = from == TrackKind.OneBorder ? baseOwn?.Anchors?.Select(k => (p: new V2(k.X, k.Y), k.El, k.Sd, k.Follow, k.Auto)).ToList() : null;
        var nb = OwnLine(e, mid, "Interasse");
        DropOwnLine(baseOwn, e); DropOwnLine(otherOwn, e);
        e.Base = new EdgeRef(EdgeKind.Road, nb.Id); e.Start = 0; e.End = Lm; e.ToEnd = true; e.Reverse = false;
        e.Other = null; e.Mode = ElementMode.Offset; e.Centered = true; e.TwoLines = false; e.Side = 1; e.RefSide = refSide;
        e.LeftBounds = new(); e.RightBounds = new(); e.Variators = new(); e.SideSwitches = new(); e.Smooth = 0;
        e.Profile = new();
        if (constant) e.Width = Math.Round(widths.Average(), 2);
        else
        {
            double acc = 0;
            for (int i = 0; i < mid.Count; i++)
            {
                if (i > 0) acc += V2.Dist(mid[i - 1], mid[i]);
                e.Profile.Add(new WidthPoint { T = Math.Round(acc, 4), W = Math.Round(widths[i], 3) });
            }
            e.Width = Math.Round(widths.Average(), 2);
        }
        // chi è agganciato ai suoi lati: se il lato interno è finito a destra, i due lati si scambiano i nomi
        if (!innerLeft)
        {
            EdgeRef Swap(EdgeRef r) => r.Id == e.Id && r.Kind is EdgeKind.Inner or EdgeKind.Outer ? new EdgeRef(r.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, r.Id) : r;
            foreach (var o in Project.Elements.Where(x => x != e))
            {
                o.Base = Swap(o.Base);
                if (o.Other is { } oo) o.Other = Swap(oo);
                o.LeftBounds = o.LeftBounds.Select(Swap).ToList(); o.RightBounds = o.RightBounds.Select(Swap).ToList();
            }
            foreach (var ed in Project.Edges)
                foreach (var k in ed.Anchors ?? new())
                    if (k.El == e.Id) k.Sd = -k.Sd;
        }
        if (refLine is { Count: >= 2 })
        {
            nb.Anchors = VertebraAnchors(e, nb, mid, widths, refLine, refSide);
            // dove la linea disegnata seguiva il bordo di un altro elemento («segui il contorno», «Aggiungi a sinistra/destra»):
            // restano solo le vertebre dei punti disegnati, e il tratto tra loro segue quel bordo (calamita attiva)
            if (origAnchors != null) FollowRuns(nb.Anchors, origAnchors);
            for (int k = 0; k < nb.Anchors.Count; k++) AutoFollow(nb.Anchors, k);   // di regola i tratti agganciati allo stesso bordo lo seguono
        }
        Project.Regenerate();
        // i punti agganciati: progressiva ricalcolata sulla nuova linea (restano dove sono)
        foreach (var (k, q) in linked)
            if (e.Guide.Count >= 2) k.S = PL.Project(e.Guide, q).Station;
        Project.Regenerate();
        Message = constant
            ? $"{e.Name} ora è disegnato sull'interasse, largo {e.Width:0.00} m."
            : $"{e.Name} ora è disegnato sull'interasse; ogni punto della linea tiene la larghezza che aveva l'elemento (vertebre in «Modifica la linea»).";
        NotifyAll();
    }

    /// <summary>
    /// Vertebre dell'interasse nato da un bordo: per ogni punto della linea di mezzo il nodo sul bordo di riferimento è quello
    /// di aggancio. Se quel punto sta sul contorno di un altro elemento resta agganciato a lui (e lo segue), altrimenti resta
    /// fermo dov'è (sulla mappa): cambiando la larghezza il bordo disegnato non si sposta.
    /// </summary>
    List<EdgeAnchor> VertebraAnchors(Element e, RoadEdge nb, List<V2> mid, List<double> widths, List<V2> refLine, int refSide)
    {
        var res = new List<EdgeAnchor>();
        double L = PL.Length(mid);
        double acc = 0;
        for (int j = 0; j < mid.Count; j++)
        {
            if (j > 0) acc += V2.Dist(mid[j - 1], mid[j]);
            var n1 = PL.TangentAt(mid, Math.Max(0, acc - 0.02)).LeftNormal;
            var n2 = PL.TangentAt(mid, Math.Min(L, acc + 0.02)).LeftNormal;
            var m = n1 + n2; m = m.Len < 1e-6 ? n1 : m * (1 / m.Len);
            double c = V2.Dot(m, n1), k = c < 0.34 ? 3 : 1 / c;
            var pred = mid[j] + m * (refSide * widths[j] / 2 * k);
            // il punto del bordo disegnato: il suo vertice più vicino, se c'è, altrimenti il punto più vicino della linea
            var q = refLine.OrderBy(v => V2.Dist(v, pred)).First();
            if (V2.Dist(q, pred) > 0.1) q = PL.Project(refLine, pred).Point;
            var a = new EdgeAnchor { X = mid[j].X, Y = mid[j].Y, Vs = refSide };
            a.Fx = q.X; a.Fy = q.Y;   // dove sta il nodo di bordo (con un elemento sotto conta l'aggancio)
            if (OuterHost(q, nb.Id) is { } h && h.e.Id != e.Id) { a.El = h.e.Id; a.Sd = h.sd; a.S = PL.Project(h.e.Guide, q).Station; }
            else a.El = -1;
            res.Add(a);
        }
        return res;
    }

    static void FollowRuns(List<EdgeAnchor> vs, List<(V2 p, int El, int Sd, bool Follow, bool Auto)> orig)
    {
        var keys = orig.Where(o => !o.Auto).ToList();
        for (int k = 0; k + 1 < keys.Count; k++)
        {
            var a = keys[k]; var b = keys[k + 1];
            if (!a.Follow || a.El < 0 || b.El != a.El || b.Sd != a.Sd) continue;
            int ia = Nearest(vs, a.p), ib = Nearest(vs, b.p);
            if (ia < 0 || ib <= ia) continue;
            if (vs[ia].El != a.El || vs[ib].El != a.El) continue;
            if (ib - ia > 1) vs.RemoveRange(ia + 1, ib - ia - 1);
            vs[ia].Follow = true;
        }
        static int Nearest(List<EdgeAnchor> vs, V2 p)
        {
            int best = -1; double bd = 0.3;
            for (int i = 0; i < vs.Count; i++) { double d = V2.Dist(new V2(vs[i].Fx, vs[i].Fy), p); if (d < bd) { bd = d; best = i; } }
            return best;
        }
    }

    /// <summary>All'apertura di un progetto: tutti i tracciati a un bordo diventano tracciati su interasse.</summary>
    public int ConvertLegacyTracks()
    {
        int n = 0;
        var sel = Selected;
        foreach (var e in Project.Elements.ToList())
        {
            if (KindOf(e) != TrackKind.OneBorder || e.Error != null || e.IsTree || e.IsPoint) continue;
            if (e.HasSideSwitches) e.SideSwitches = new();   // i vecchi cambi di lato non servono più
            Selected = e;
            ConvertToAxis(e);
            if (e.Centered) n++;
        }
        Selected = sel != null && Project.Elements.Contains(sel) ? sel : null;
        return n;
    }

    /// <summary>Nomi delle due linee secondo la loro posizione: «destra» quella con l'altra alla sua sinistra.</summary>
    void NameLines(Element e)
    {
        var a = OwnEdge(e.Base, e); var b = OwnEdge(e.Other, e);
        if (a == null || b == null) return;
        bool baseRight = BaseIsRight(e) ?? true;
        a.Name = (baseRight ? "Linea destra di " : "Linea sinistra di ") + e.Name;
        b.Name = (baseRight ? "Linea sinistra di " : "Linea destra di ") + e.Name;
    }

    /// <summary>Per un elemento a due bordi: la linea Base sta a destra (l'altra alla sua sinistra)?</summary>
    public bool? BaseIsRight(Element e)
    {
        if (!e.TwoLines || Project.GetEdge(e.Base) is not { Count: >= 2 } g || e.Other is not { } o || Project.GetEdge(o) is not { Count: >= 2 } og) return null;
        double L = PL.Length(g); var mid = PL.PointAt(g, L / 2); var n = PL.TangentAt(g, L / 2).LeftNormal;
        return V2.Dot(PL.Project(og, mid).Point - mid, n) >= 0;
    }
}
