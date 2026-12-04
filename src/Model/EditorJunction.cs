using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Intersezione: si sceglie il tipo, poi un clic sulla testata di ogni corsia da unire (un altro clic la toglie);
/// Invio, doppio clic o «Crea intersezione» la creano. Selezionata, «Cambia le testate» riapre la scelta.
/// </summary>
public partial class Editor
{
    /// <summary>Testate scelte finora.</summary>
    public List<JunctionLeg> JunctionLegs = new();
    /// <summary>Intersezione di cui si stanno cambiando le testate (null = nuova).</summary>
    public Element? JunctionTarget;
    /// <summary>Testata sotto il puntatore (anteprima).</summary>
    public JunctionLeg? JunctionHover;

    public bool PickingJunction => Mode == Mode.PlacePoint && PointType == ElementType.Intersezione;

    public void StartJunction(Element? existing = null)
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.PlacePoint; PointType = ElementType.Intersezione; PointCenter = null;
        JunctionTarget = existing;
        JunctionLegs = existing?.Legs.Select(l => new JunctionLeg { El = l.El, End = l.End, X = l.X, Y = l.Y }).ToList() ?? new();
        JunctionHover = null;
        JunctionMessage();
        NotifyAll();
    }

    void JunctionMessage()
    {
        int n = JunctionLegs.Count;
        Message = n == 0 ? "Intersezione: clic sulla testata di ogni corsia da unire (un altro clic la toglie). Esc annulla."
            : n == 1 ? "Intersezione: 1 testata scelta. Clic sulle testate delle altre corsie."
            : Junction.Ring(Project, JunctionLegs, out var err) == null ? $"Intersezione: {n} testate scelte. {err}."
            : $"Intersezione: {n} testate scelte. Invio, doppio clic o «Crea intersezione» per crearla; clic su altre testate per aggiungerle.";
    }

    /// <summary>
    /// Testata sotto il punto: tra tutti gli elementi vicini quella più vicina al clic (così una carreggiata che passa
    /// sotto alle corsie non nasconde le loro testate); a pari distanza l'elemento più piccolo.
    /// </summary>
    public JunctionLeg? JunctionLegAt(V2 w, double tol)
    {
        JunctionLeg? best = null; double bd = double.MaxValue, ba = double.MaxValue;
        foreach (var e in Project.Shown.Where(Junction.CanJoin).Where(e => !ReferenceEquals(e, JunctionTarget)))
        {
            if (Junction.PickLeg(e, w, tol) is not { } l || Junction.CapOf(Project, l) is not { } c) continue;
            double d = PL.Project(new List<V2> { c.A, c.B }, w).Distance;
            if (d < bd - 0.05 || Math.Abs(d - bd) <= 0.05 && e.Metrics.Area < ba) { best = l; bd = d; ba = e.Metrics.Area; }
        }
        return best;
    }

    static bool SameLeg(JunctionLeg a, JunctionLeg b) =>
        a.El == b.El && (a.End >= 0 ? a.End == b.End : V2.Dist(new V2(a.X, a.Y), new V2(b.X, b.Y)) < 0.3);

    public void JunctionClick(V2 w, double tol, bool dbl)
    {
        if (!PickingJunction) return;
        if (dbl) { FinishJunction(); return; }
        if (JunctionLegAt(w, tol) is not { } l) { Message = "Lì non c'è una testata: porta il puntatore sul bordo dove finisce una corsia (si illumina), poi clic."; NotifyAll(); return; }
        int i = JunctionLegs.FindIndex(x => SameLeg(x, l));
        if (i >= 0) JunctionLegs.RemoveAt(i); else JunctionLegs.Add(l);
        JunctionMessage();
        NotifyAll();
    }

    public void JunctionHoverAt(V2 w, double tol)
    {
        var h = JunctionLegAt(w, tol);
        if (h == null && JunctionHover == null) return;
        if (h != null && JunctionHover != null && SameLeg(h, JunctionHover)) return;
        JunctionHover = h;
        NotifyRedraw();
    }

    public void FinishJunction()
    {
        if (!PickingJunction) return;
        if (JunctionLegs.Count < 2) { Message = "Intersezione: servono almeno due testate."; NotifyAll(); return; }
        if (Junction.Ring(Project, JunctionLegs, out var err) == null) { Message = "Intersezione: " + err + "."; NotifyAll(); return; }
        var e = JunctionTarget;
        if (e != null && Project.Elements.Contains(e)) e.Legs = JunctionLegs;
        else
        {
            e = new Element { Id = Project.NextId++, Type = ElementType.Intersezione, Name = Project.NewName(ElementType.Intersezione), Width = 0 };
            Adopt(e);
            e.Mode = ElementMode.Polygon; e.Base = new EdgeRef(EdgeKind.Road, -1);
            e.Start = 0; e.End = 0; e.ToEnd = true; e.Side = 1;
            e.Legs = JunctionLegs;
            Project.Elements.Add(e);
        }
        Project.Regenerate();
        Mode = Mode.Idle; JunctionLegs = new(); JunctionTarget = null; JunctionHover = null;
        Selected = e; LastCreated = e;
        Message = e.Error == null ? $"{e.Name}: unisce {e.Legs.Count} corsie, {e.Metrics.Area:0.0} m². Se le corsie cambiano, l'intersezione le segue." : $"{e.Name}: {e.Error}";
        NotifyAll();
    }

    /// <summary>Testate collegate (per l'anteprima e l'elemento selezionato): i due capi di ognuna.</summary>
    public List<(V2 a, V2 b)> JunctionCaps(IEnumerable<JunctionLeg> legs) =>
        legs.Select(l => Junction.CapOf(Project, l)).Where(c => c != null).Select(c => (c!.Value.A, c.Value.B)).ToList();
}
