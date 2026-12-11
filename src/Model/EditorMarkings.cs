using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>Segnaletica orizzontale (stop e frecce), senso unico e inversione di inizio e fine dei tracciati.</summary>
public partial class Editor
{
    public RoadMarking? SelectedMarking;
    public MarkingKind PlacingKind;
    /// <summary>Punti già cliccati del tracciato delle strisce pedonali.</summary>
    public readonly List<V2> CrossPts = new();

    // ───────────── segnaletica ─────────────

    public void StartMarking(MarkingKind k)
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft();
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        PlacingKind = k; Mode = Mode.PlaceMarking; CrossPts.Clear();
        Message = k == MarkingKind.Pedonale
            ? "Strisce pedonali: clic sui punti del tracciato, da un lato all'altro della strada; doppio clic o Invio per finire, Backspace toglie l'ultimo punto. Un solo punto e Invio: attraversamento dritto per tutta la strada. Esc annulla."
            : $"{RoadMarking.Label(k)}: clic sulla corsia dove va dipinto. Il verso segue la marcia (senso unico, o la corsia di destra); Esc annulla.";
        NotifyAll();
    }

    /// <summary>
    /// Posizione e verso del segnale per un punto: sulla carreggiata, corsia o pista sotto il punto, al centro della
    /// corsia e nel verso di marcia (senso unico: dall'inizio alla fine della linea; doppio senso: si tiene la destra).
    /// </summary>
    public (V2 pos, double angle, double lane) MarkingFrame(V2 w, MarkingKind k)
    {
        var e = Project.Shown.Where(x => x.Error == null && x.Polygon.Count >= 3 && x.Mode != ElementMode.Polygon && x.Guide.Count >= 2
                    && x.Type is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia or ElementType.Ciclabile or ElementType.CiclabileMono or ElementType.CorsiaCiclabile
                    && PL.PointInRing(x.Polygon, w)).OrderBy(x => x.Type == ElementType.Carreggiata ? 1 : 0).ThenBy(x => x.Metrics.Area).FirstOrDefault();
        if (e == null) return (w, Math.PI / 2 - Project.ViewRotation * Math.PI / 180, 3.0);
        var pr = PL.Project(e.Guide, w);
        double s = pr.Station;
        var t = PL.TangentAt(e.Guide, s); var n = t.LeftNormal;
        var gp = PL.PointAt(e.Guide, s);
        // larghezza e lato reali (anche per gli elementi riempiti tra due bordi): dove sta il bordo esterno rispetto alla guida
        double width, off0;
        if (e.Centered) { width = e.WidthAt(s); off0 = width / 2; }
        else
        {
            double d = e.Outer.Count >= 2 ? V2.Dot(PL.Project(e.Outer, gp).Point - gp, n) : e.Side * e.WidthAt(s);
            width = Math.Max(0.5, Math.Abs(d)); off0 = Math.Max(0, d);    // distanza del lato sinistro dalla guida
        }
        double lat = V2.Dot(w - pr.Point, n);                             // + a sinistra
        double fromLeft = Math.Clamp(off0 - lat, 0, width);
        int lanes = Math.Max(1, e.EffectiveDividers + 1);
        double lw = width / lanes;
        int li = Math.Clamp((int)(fromLeft / lw), 0, lanes - 1);
        double center = (li + 0.5) * lw;
        bool forward = e.IsOneWay || lanes == 1 || center > width / 2;   // doppio senso: a destra si va avanti
        if (!e.IsOneWay && lanes == 1) forward = fromLeft >= width / 2 || e.Type is ElementType.Corsia or ElementType.CorsiaCiclabile;
        if (k == MarkingKind.Pedonale)
        {
            // attraversamento: al centro della strada, largo quanto la strada (meno 20 cm per lato)
            var c = gp + n * (off0 - width / 2);
            return (c, Math.Atan2(t.Y, t.X), Math.Max(1, width - 0.4));
        }
        var pos = gp + n * (off0 - center);
        var dir = forward ? t : t * -1;
        double ang = Math.Atan2(dir.Y, dir.X);
        // le frecce: la base dello stelo un po' prima del punto, così la freccia sta attorno al clic
        if (k != MarkingKind.Stop) pos = pos - dir * 2.2;
        else pos = pos + dir * 0.25;
        return (pos, ang, Math.Max(1, lw - 0.3));
    }

    /// <summary>Clic durante la posa: le strisce pedonali raccolgono i punti del tracciato, gli altri segnali si posano subito.</summary>
    public void MarkingClick(V2 w, bool doubleClick)
    {
        if (Mode != Mode.PlaceMarking) return;
        if (PlacingKind != MarkingKind.Pedonale) { PlaceMarkingAt(w); return; }
        if (!doubleClick || CrossPts.Count == 0 || V2.Dist(CrossPts[^1], w) > 0.05) CrossPts.Add(w);
        if (doubleClick) FinishCrossing();
        else
        {
            Message = CrossPts.Count == 1 ? "Strisce pedonali: clic sul punto successivo (doppio clic o Invio per finire)."
                : $"Strisce pedonali: tracciato di {PL.Length(CrossPts):0.0} m. Doppio clic o Invio per finire, Backspace toglie l'ultimo punto.";
            NotifyRedraw();
        }
    }

    public void CrossUndo() { if (CrossPts.Count > 0) { CrossPts.RemoveAt(CrossPts.Count - 1); NotifyRedraw(); } }

    /// <summary>Fine del tracciato: con due o più punti strisce lungo la linea, con uno solo attraversamento dritto lì.</summary>
    public void FinishCrossing()
    {
        if (Mode != Mode.PlaceMarking || PlacingKind != MarkingKind.Pedonale) return;
        var pts = PL.Dedup(CrossPts.ToList());
        CrossPts.Clear();
        if (pts.Count == 1) { PlaceMarkingAt(pts[0]); return; }
        if (pts.Count < 2 || PL.Length(pts) < 0.5) { Mode = Mode.Idle; Message = "Strisce pedonali annullate: il tracciato è troppo corto."; NotifyAll(); return; }
        var m = RoadMarking.CrossingAlong(pts);
        m.Id = Project.Markings.Count == 0 ? 1 : Project.Markings.Max(x => x.Id) + 1;
        Project.Markings.Add(m);
        Mode = Mode.Idle; SelectedMarking = m;
        Message = $"Strisce pedonali lungo il tracciato ({PL.Length(pts):0.0} m, {m.Shapes().Count} strisce). Trascinale per spostarle; nel riquadro a destra si girano o si eliminano.";
        NotifyAll();
    }

    public void PlaceMarkingAt(V2 w)
    {
        if (Mode != Mode.PlaceMarking) return;
        var (pos, ang, lane) = MarkingFrame(w, PlacingKind);
        int id = Project.Markings.Count == 0 ? 1 : Project.Markings.Max(m => m.Id) + 1;
        var m = new RoadMarking { Id = id, Kind = PlacingKind, Pos = pos, Angle = ang, Width = lane };
        Project.Markings.Add(m);
        Mode = Mode.Idle; SelectedMarking = m;
        Message = $"{RoadMarking.Label(m.Kind)}: fatto. Trascinalo per spostarlo; nel riquadro a destra si gira o si elimina.";
        NotifyAll();
    }

    // ───────────── tracciato delle strisce pedonali già posate ─────────────

    public bool EditsCrossing => Mode == Mode.Idle && SelectedMarking is { Kind: MarkingKind.Pedonale };

    /// <summary>Indice del punto del tracciato sotto il puntatore (−1 = nessuno).</summary>
    public int HitCrossVertex(V2 w, double tol)
    {
        if (!EditsCrossing) return -1;
        var pts = SelectedMarking!.WorldPath();
        int best = -1; double bd = tol;
        for (int i = 0; i < pts.Count; i++) { double d = V2.Dist(pts[i], w); if (d <= bd) { bd = d; best = i; } }
        return best;
    }

    public void MoveCrossVertex(int i, V2 w, bool final)
    {
        if (!EditsCrossing) return;
        var m = SelectedMarking!; var pts = m.WorldPath();
        if (i < 0 || i >= pts.Count) return;
        pts[i] = w;
        if (PL.Length(pts) >= 0.5 && V2.Dist(pts[0], pts[^1]) > 0.3) m.SetWorldPath(pts);
        if (final) { Message = $"Strisce pedonali: tracciato di {PL.Length(m.WorldPath()):0.0} m, {m.Shapes().Count} strisce."; NotifyAll(); }
        else NotifyRedraw();
    }

    /// <summary>Doppio clic sulla linea delle strisce: nuovo punto in quel tratto (restituisce il suo indice, o −1).</summary>
    public int InsertCrossVertex(V2 w, double tol)
    {
        if (!EditsCrossing) return -1;
        var m = SelectedMarking!; var pts = m.WorldPath();
        int seg = -1; double bd = Math.Max(tol, (SelectedMarking?.Depth ?? RoadMarking.CrossDepth) / 2);
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double d = PL.Project(new List<V2> { pts[i], pts[i + 1] }, w).Distance;
            if (d < bd) { bd = d; seg = i; }
        }
        if (seg < 0) return -1;
        pts.Insert(seg + 1, PL.Project(new List<V2> { pts[seg], pts[seg + 1] }, w).Point);
        m.SetWorldPath(pts);
        NotifyAll();
        return seg + 1;
    }

    public void RemoveCrossVertex(int i)
    {
        if (!EditsCrossing) return;
        var m = SelectedMarking!; var pts = m.WorldPath();
        if (pts.Count <= 2 || i < 0 || i >= pts.Count) { Message = "Il tracciato delle strisce ha bisogno di almeno due punti."; NotifyAll(); return; }
        pts.RemoveAt(i);
        m.SetWorldPath(pts);
        NotifyAll();
    }

    public RoadMarking? HitMarking(V2 w, double tol) => Project.Markings.LastOrDefault(m => m.Hit(w, tol));

    public void SelectMarking(RoadMarking? m)
    {
        SelectedMarking = m;
        if (m != null) { Selected = null; SelectedSection = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick(); }
        NotifyAll();
    }

    /// <summary>Trascinamento: il segnale segue il puntatore (spostato di quanto si è mosso il puntatore).</summary>
    public void MoveMarking(RoadMarking m, V2 delta, bool final)
    {
        m.Pos = m.Pos + delta;
        if (final) NotifyAll(); else NotifyRedraw();
    }

    public void RotateMarking(double deg)
    {
        if (SelectedMarking is not { } m) return;
        // le frecce girano attorno al loro centro, lo stop attorno al centro della linea
        var c = Center(m);
        double a = deg * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a);
        var d = m.Pos - c;
        m.Pos = c + new V2(d.X * ca - d.Y * sa, d.X * sa + d.Y * ca);
        m.Angle += a;
        NotifyAll();
    }

    static V2 Center(RoadMarking m) =>
        m.Kind is MarkingKind.Stop or MarkingKind.Pedonale ? m.Pos : m.Pos + new V2(Math.Cos(m.Angle), Math.Sin(m.Angle)) * 2.25;

    /// <summary>Riallinea il segnale alla corsia sotto il suo centro (verso di marcia e centro della corsia).</summary>
    public void RealignMarking()
    {
        if (SelectedMarking is not { } m) return;
        m.Path = null;   // le strisce disegnate come tracciato tornano un attraversamento dritto
        var (pos, ang, lane) = MarkingFrame(Center(m), m.Kind);
        m.Pos = pos; m.Angle = ang; m.Width = lane;
        NotifyAll();
    }

    public void SetMarkingKind(MarkingKind k)
    {
        if (SelectedMarking is not { } m || m.Kind == k) return;
        var c = Center(m);
        bool cross = k == MarkingKind.Pedonale || m.Kind == MarkingKind.Pedonale;
        m.Kind = k; m.Path = null;
        var dir = new V2(Math.Cos(m.Angle), Math.Sin(m.Angle));
        m.Pos = k is MarkingKind.Stop or MarkingKind.Pedonale ? c : c - dir * 2.25;
        if (cross) { var (pos, ang, lane) = MarkingFrame(c, k); m.Pos = pos; m.Angle = ang; m.Width = lane; }   // da corsia a strada intera e viceversa
        NotifyAll();
    }

    public void SetMarkingWidth(double w)
    {
        if (SelectedMarking is not { } m) return;
        m.Width = Math.Clamp(w, 1, 40);
        NotifyAll();
    }

    public void SetMarkingDepth(double d)
    {
        if (SelectedMarking is not { } m) return;
        m.Depth = Math.Clamp(d, 1, 10);
        NotifyAll();
    }

    public void DeleteMarking()
    {
        if (SelectedMarking is not { } m) return;
        Project.Markings.Remove(m);
        SelectedMarking = null;
        Message = $"{RoadMarking.Label(m.Kind)} eliminato.";
        NotifyAll();
    }

    // ───────────── senso unico ─────────────

    public void SetSelectedOneWay(bool on)
    {
        if (Selected is not { } e || e.OneWay == on) return;
        e.OneWay = on;
        Message = on ? $"{e.Name}: senso unico, dall'inizio alla fine della linea (con «Inverti inizio e fine» si cambia verso)." : $"{e.Name}: doppio senso.";
        NotifyAll();
    }

    // ───────────── inverti inizio e fine ─────────────

    /// <summary>Si può invertire: elemento tracciato (bordo, interasse o riempimento) senza errori.</summary>
    public bool CanReverseSelected => Mode == Mode.Idle && Selected is { Error: null, Guide.Count: >= 2 } e && e.Mode != ElementMode.Polygon;

    /// <summary>
    /// Inverte il verso dell'elemento: «inizio» e «fine» si scambiano, l'elemento resta dove è (il lato si inverte con
    /// la linea), larghezze, variatori e agganci degli altri elementi si rimappano sulle nuove progressive.
    /// Se la linea è dell'elemento (disegnata per lui) si inverte la linea stessa; se è condivisa o è un riempimento
    /// tra due bordi, l'elemento la percorre al contrario.
    /// </summary>
    public void ReverseSelected()
    {
        if (!CanReverseSelected || Selected is not { } e) return;
        double Lg = PL.Length(e.Guide);
        var oldInner = e.Inner; var oldOuter = e.Outer;
        var own = e.Mode == ElementMode.Offset && e.Base.Kind == EdgeKind.Road && Project.FindEdge(e.Base.Id) is { Points.Count: >= 2 } ed0 && ed0.Owner == e.Id ? ed0 : null;
        // riempimento dall'interasse: invertendo la linea destra e sinistra si scambiano
        if (e.IsBounded) (e.LeftBounds, e.RightBounds) = (e.RightBounds, e.LeftBounds);

        if (own != null)
        {
            double Lb = PL.Length(own.Points);
            // linea: punti e agganci in ordine inverso
            own.Points = Enumerable.Reverse(own.Points).ToList();
            if (own.Anchors is { Count: > 0 } an)
            {
                int n = an.Count;
                var rev = new List<EdgeAnchor>(n);
                for (int k = 0; k < n; k++)
                {
                    var a = an[n - 1 - k];
                    rev.Add(new EdgeAnchor
                    {
                        X = a.X, Y = a.Y, El = a.El, S = a.S, Sd = a.Sd, Auto = a.Auto, Curve = a.Curve, Hx = -a.Hx, Hy = -a.Hy,
                        // «segue il contorno fino al punto successivo» passa al punto che ora viene prima
                        Follow = k < n - 1 && an[n - 2 - k].Follow,
                        SmoothNext = k < n - 1 && an[n - 2 - k].SmoothNext, Vs = -a.Vs, Fx = a.Fx, Fy = a.Fy,
                        Bg = k < n - 1 && an[n - 2 - k].Bg is { } rb ? Enumerable.Range(0, rb.Count / 2).Reverse().SelectMany(j => new[] { rb[2 * j], rb[2 * j + 1] }).ToList() : null
                    });
                }
                own.Anchors = rev;
            }
            // tratto usato sulla linea
            double s0 = Math.Min(e.Start, e.End), s1 = e.ToEnd ? Lb : Math.Max(e.Start, e.End);
            e.Start = Math.Max(0, Lb - s1); e.End = Math.Min(Lb, Lb - s0);
            e.ToEnd = e.End >= Lb - 0.01;
        }
        else e.Reverse = !e.Reverse;   // linea condivisa o riempimento: la si percorre al contrario

        if (e.Mode == ElementMode.Offset)
        {
            // l'elemento resta dallo stesso lato
            // con un numero dispari di cambi di lato l'elemento alla nuova partenza sta già dall'altra parte
            if (!e.Centered && (!e.HasSideSwitches || e.SideSwitches.Count % 2 == 0)) e.Side = -e.Side;
            if (e.Centered) e.RefSide = -e.RefSide;   // il bordo di riferimento resta lo stesso, ma ora sta dall'altra parte della linea
            foreach (var sw in e.SideSwitches) (sw.From, sw.To) = (Lg - sw.To, Lg - sw.From);
            // larghezze lungo la linea
            foreach (var w in e.Profile) w.T = Lg - w.T;
            e.Profile.Reverse();
            foreach (var v in e.Variators) { v.T1 = Lg - v.T1; v.T2 = Lg - v.T2; }
            // punti agganciati a questo elemento: progressive dalla nuova fine; con l'interasse destra e sinistra si scambiano
            foreach (var edg in Project.Edges)
                if (edg.Anchors != null && edg != own)
                    foreach (var a in edg.Anchors.Where(a => a.El == e.Id))
                    {
                        a.S = Math.Clamp(Lg - a.S, 0, Lg);
                        if (e.Centered) a.Sd = -a.Sd;
                    }
        }
        // elementi riempiti a partire dai bordi di questo: il tratto si misura dall'altro capo
        bool swapSides = e.Mode == ElementMode.Offset && e.Centered;
        foreach (var o in Project.Elements.Where(o => o != e))
        {
            if (o.Base.Kind != EdgeKind.Road && o.Base.Id == e.Id)
            {
                double L = PL.Length(o.Base.Kind == EdgeKind.Inner ? oldInner : oldOuter);
                double a0 = Math.Min(o.Start, o.End), a1 = o.ToEnd ? L : Math.Max(o.Start, o.End);
                o.Start = Math.Max(0, L - a1); o.End = Math.Min(L, L - a0); o.ToEnd = o.End >= L - 0.01;
                if (swapSides) o.Base = new EdgeRef(o.Base.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, e.Id);
            }
            if (swapSides && o.Other is { } ot && ot.Kind != EdgeKind.Road && ot.Id == e.Id)
                o.Other = new EdgeRef(ot.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, e.Id);
            if (swapSides)
            {
                EdgeRef Sw(EdgeRef r) => r.Kind != EdgeKind.Road && r.Id == e.Id ? new EdgeRef(r.Kind == EdgeKind.Inner ? EdgeKind.Outer : EdgeKind.Inner, e.Id) : r;
                o.LeftBounds = o.LeftBounds.Select(Sw).ToList(); o.RightBounds = o.RightBounds.Select(Sw).ToList();
            }
        }
        // intersezioni agganciate alle sue testate: l'inizio ora è la fine e viceversa
        foreach (var j in Project.Elements.Where(x => x.IsJunction))
            foreach (var l in j.Legs.Where(l => l.El == e.Id && l.End >= 0)) l.End = 1 - l.End;
        Project.Regenerate();
        Message = $"{e.Name}: inizio e fine invertiti" + (e.IsOneWay ? " (il senso unico ora va nell'altro verso)." : ".");
        NotifyAll();
    }
}
