using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Passi carrai disegnati come una T: clic sul cancello, poi sulla corsia (e, con il doppio senso, sulla seconda corsia).
/// Selezione, maniglie (cancello, incroci, code e punte delle frecce), verso di marcia, area di manovra.
/// </summary>
public partial class Editor
{
    public Driveway? SelectedDriveway;
    /// <summary>Punti già cliccati durante la posa (cancello, prima corsia).</summary>
    public readonly List<V2> DrivewayPts = new();
    /// <summary>Posa di un passo carraio su strada a doppio senso (tre clic) o a senso unico (due).</summary>
    public bool DrivewayTwoWay;

    public void StartDriveway(bool twoWay)
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft();
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.PlaceDriveway; DrivewayPts.Clear(); DrivewayTwoWay = twoWay;
        Message = "Passo carraio: clic sul cancello (dove il veicolo entra nella proprietà). Esc annulla.";
        NotifyAll();
    }

    public void DrivewayClick(V2 w)
    {
        if (Mode != Mode.PlaceDriveway) return;
        if (DrivewayPts.Count > 0 && V2.Dist(DrivewayPts[^1], w) < 0.5) return;
        DrivewayPts.Add(w);
        int need = DrivewayTwoWay ? 3 : 2;
        if (DrivewayPts.Count < need)
        {
            Message = DrivewayPts.Count == 1
                ? (DrivewayTwoWay ? "Passo carraio: clic sulla corsia vicina al cancello." : "Passo carraio: clic sulla corsia, nel punto davanti al cancello.")
                : "Passo carraio: clic sulla corsia dell'altro senso di marcia.";
            NotifyRedraw(); return;
        }
        var d = DrivewayCalc.Create(Project, DrivewayPts[0], DrivewayPts[1], DrivewayTwoWay ? DrivewayPts[2] : null);
        d.Id = Project.Driveways.Count == 0 ? 1 : Project.Driveways.Max(x => x.Id) + 1;
        Project.Driveways.Add(d);
        DrivewayPts.Clear(); Mode = Mode.Idle; SelectedDriveway = d;
        DrivewayCalc.Ensure(d, Project);
        Message = DrivewayMessage(d);
        NotifyAll();
    }

    /// <summary>Anteprima della T mentre si posa (punti cliccati più il puntatore).</summary>
    public Driveway? DrivewayPreview(V2 mouse)
    {
        if (Mode != Mode.PlaceDriveway || DrivewayPts.Count == 0) return null;
        var pts = new List<V2>(DrivewayPts) { mouse };
        if (V2.Dist(pts[0], pts[1]) < 0.5) return null;
        return DrivewayCalc.Create(Project, pts[0], pts[1], pts.Count >= 3 ? pts[2] : null);
    }

    public string DrivewayMessage(Driveway d)
    {
        if (d.Problem != null) return "Passo carraio: " + d.Problem;
        if (d.Conflicts.Count == 0) return "Passo carraio: nessun parcheggio nell'area di manovra.";
        return "Passo carraio: l'area di manovra tocca " +
               string.Join(", ", d.Conflicts.Select(c => $"«{c.el.Name}» ({c.area:0.0} m²)")) + ".";
    }

    /// <summary>Segmenti della T (gambo e corsie), per il clic sulla mappa.</summary>
    static IEnumerable<List<V2>> DrivewaySegs(Driveway d)
    {
        yield return new List<V2> { d.G, d.StemEnd };
        foreach (var l in d.Lanes) yield return new List<V2> { l.Tail, l.Head };
    }

    public Driveway? HitDriveway(V2 w, double tol) =>
        Project.Driveways.LastOrDefault(d => DrivewaySegs(d).Any(s => PL.Project(s, w).Distance <= tol));

    /// <summary>Maniglia sotto il puntatore del passo selezionato: 0 = cancello; 1 + 3i = incrocio, 2 + 3i = coda, 3 + 3i = punta della corsia i.</summary>
    public int HitDrivewayHandle(V2 w, double tol)
    {
        if (Mode != Mode.Idle || SelectedDriveway is not { } d) return -1;
        if (V2.Dist(d.G, w) <= tol) return 0;
        for (int i = 0; i < d.Lanes.Count; i++)
        {
            var l = d.Lanes[i];
            if (V2.Dist(l.J, w) <= tol) return 1 + 3 * i;
            if (V2.Dist(l.Tail, w) <= tol) return 2 + 3 * i;
            if (V2.Dist(l.Head, w) <= tol) return 3 + 3 * i;
        }
        return -1;
    }

    public void MoveDrivewayHandle(int h, V2 w, bool final)
    {
        if (SelectedDriveway is not { } d || h < 0) return;
        if (h == 0) { if (V2.Dist(w, d.Lanes[0].J) >= 0.5) d.G = w; }
        else
        {
            int i = (h - 1) / 3, kind = (h - 1) % 3;
            if (i >= d.Lanes.Count) return;
            var l = d.Lanes[i];
            if (kind == 0)
            {
                if (i == 0) { if (V2.Dist(w, d.G) >= 0.5) l.J = w; }
                else l.J = d.G + d.Inward * V2.Dot(w - d.G, d.Inward);   // la seconda corsia resta sul gambo
            }
            else
            {
                // coda o punta: cambia la direzione della corsia e la lunghezza del tratto
                var v = w - l.J; double len = v.Len;
                if (len >= 1)
                {
                    var dir = kind == 1 ? v.Norm() * -1 : v.Norm();
                    if (Math.Abs(V2.Dot(dir, d.Inward)) < 0.97)
                    {
                        l.Dir = dir;
                        if (kind == 1) l.Back = len; else l.Ahead = len;
                    }
                }
            }
        }
        d.Align();
        if (final) { DrivewayCalc.Ensure(d, Project); Message = DrivewayMessage(d); NotifyAll(); } else NotifyRedraw();
    }

    public void MoveDriveway(Driveway d, V2 delta, bool final)
    {
        d.G = d.G + delta;
        foreach (var l in d.Lanes) l.J = l.J + delta;
        if (final) { DrivewayCalc.Ensure(d, Project); Message = DrivewayMessage(d); NotifyAll(); } else NotifyRedraw();
    }

    public void SelectDriveway(Driveway? d)
    {
        SelectedDriveway = d;
        if (d != null) { Selected = null; SelectedSection = null; SelectedMarking = null; SelectedManeuver = null; ClearPick(); DrivewayCalc.Ensure(d, Project); Message = DrivewayMessage(d); }
        NotifyAll();
    }

    public void SetDriveway(DrivewayVehicle? v = null, bool? inn = null, bool? outt = null)
    {
        if (SelectedDriveway is not { } d) return;
        if (v is { } vv) d.Vehicle = vv;
        if (inn is { } i) d.In = i;
        if (outt is { } o) d.Out = o;
        DrivewayCalc.Ensure(d, Project);
        Message = DrivewayMessage(d);
        NotifyAll();
    }

    /// <summary>Inverte il verso di marcia (con il doppio senso, di tutte e due le corsie).</summary>
    public void ReverseDriveway()
    {
        if (SelectedDriveway is not { } d) return;
        foreach (var l in d.Lanes) { l.Dir = l.Dir * -1; (l.Back, l.Ahead) = (l.Ahead, l.Back); }
        DrivewayCalc.Ensure(d, Project); Message = DrivewayMessage(d); NotifyAll();
    }

    /// <summary>Passa da senso unico a doppio senso (aggiunge la seconda corsia 3 m oltre la prima) e viceversa.</summary>
    public void SetDrivewayTwoWay(bool two)
    {
        if (SelectedDriveway is not { } d || d.TwoWay == two || d.Lanes.Count == 0) return;
        if (two)
        {
            var l0 = d.Lanes[0];
            var right = d.Inward.LeftNormal;
            if (V2.Dot(l0.Dir, right) < 0) { l0.Dir = l0.Dir * -1; (l0.Back, l0.Ahead) = (l0.Ahead, l0.Back); }   // si tiene la destra
            d.Lanes.Add(new DrivewayLane { J = l0.J - d.Inward * 3, Dir = l0.Dir * -1, Back = l0.Ahead, Ahead = l0.Back });
        }
        else d.Lanes.RemoveRange(1, d.Lanes.Count - 1);
        DrivewayCalc.Ensure(d, Project); Message = DrivewayMessage(d); NotifyAll();
    }

    public void DeleteDriveway()
    {
        if (SelectedDriveway is not { } d) return;
        Project.Driveways.Remove(d);
        SelectedDriveway = null;
        Message = "Passo carraio eliminato.";
        NotifyAll();
    }
}
