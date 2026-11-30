using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>Manovra di un mezzo: si disegna il tracciato (clic sui punti, doppio clic o Invio per finire), poi si modifica.</summary>
public partial class Editor
{
    public Maneuver? SelectedManeuver;
    public readonly List<V2> ManeuverPts = new();

    public void StartManeuver()
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft();
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.PlaceManeuver; ManeuverPts.Clear();
        Message = "Manovra mezzo: clic sui punti del percorso dell'asse anteriore (dove va il mezzo), doppio clic o Invio per finire. Backspace toglie l'ultimo punto, Esc annulla.";
        NotifyAll();
    }

    public void ManeuverClick(V2 w, bool finish)
    {
        if (Mode != Mode.PlaceManeuver) return;
        if (ManeuverPts.Count == 0 || V2.Dist(ManeuverPts[^1], w) > 0.3) ManeuverPts.Add(w);
        if (finish) FinishManeuver(); else NotifyRedraw();
    }

    public void ManeuverUndo()
    {
        if (Mode == Mode.PlaceManeuver && ManeuverPts.Count > 0) { ManeuverPts.RemoveAt(ManeuverPts.Count - 1); NotifyRedraw(); }
    }

    public void FinishManeuver()
    {
        if (Mode != Mode.PlaceManeuver) return;
        var pts = PL.Dedup(ManeuverPts);
        if (pts.Count < 2 || PL.Length(pts) < 1) { Message = "Manovra mezzo: servono almeno due punti, a più di un metro."; NotifyRedraw(); return; }
        var m = new Maneuver { Id = Project.Maneuvers.Count == 0 ? 1 : Project.Maneuvers.Max(x => x.Id) + 1, Path = pts };
        Project.Maneuvers.Add(m);
        ManeuverPts.Clear(); Mode = Mode.Idle; SelectedManeuver = m;
        ManeuverCalc.Ensure(m, Project, Data);
        Message = ManeuverMessage(m);
        NotifyAll();
    }

    public string ManeuverMessage(Maneuver m)
    {
        if (m.Problem != null) return "Manovra: " + m.Problem;
        var parts = new List<string>();
        if (m.Conflicts.Count > 0) parts.Add("attraversa " + string.Join(", ", m.Conflicts.Select(c => $"«{c.el.Name}» ({c.area:0.0} m²)")));
        if (m.BuildingArea > 0.05) parts.Add($"entra negli edifici ({m.BuildingArea:0.0} m²)");
        if (m.Tight.Count > 0) parts.Add($"{m.Tight.Count} curv{(m.Tight.Count == 1 ? "a troppo stretta" : "e troppo strette")} per il mezzo (i tratti vicini sono troppo corti)");
        return parts.Count == 0 ? $"Manovra di {m.Length:0.0} m: l'ingombro resta sulla strada." : "Manovra: " + string.Join("; ", parts) + ".";
    }

    public Maneuver? HitManeuver(V2 w, double tol) =>
        Project.Maneuvers.LastOrDefault(m => m.Path.Count >= 2 && (PL.Project(m.Path, w).Distance <= tol || m.Smooth.Count >= 2 && PL.Project(m.Smooth, w).Distance <= tol));

    public int HitManeuverVertex(V2 w, double tol)
    {
        if (Mode != Mode.Idle || SelectedManeuver is not { } m) return -1;
        for (int i = 0; i < m.Path.Count; i++) if (V2.Dist(m.Path[i], w) <= tol) return i;
        return -1;
    }

    /// <summary>Doppio clic sul tracciato della manovra selezionata: nuovo punto, restituisce il suo indice (−1 se fuori).</summary>
    public int InsertManeuverVertex(V2 w, double tol)
    {
        if (Mode != Mode.Idle || SelectedManeuver is not { } m) return -1;
        var pr = PL.Project(m.Path, w);
        if (pr.Distance > tol) return -1;
        int seg = Math.Clamp(pr.Segment, 0, m.Path.Count - 2);
        m.Path.Insert(seg + 1, pr.Point);
        NotifyRedraw();
        return seg + 1;
    }

    public void MoveManeuverVertex(int i, V2 w, bool final)
    {
        if (SelectedManeuver is not { } m || i < 0 || i >= m.Path.Count) return;
        m.Path[i] = w;
        if (final) { ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); NotifyAll(); } else NotifyRedraw();
    }

    public void RemoveManeuverVertex(int i)
    {
        if (SelectedManeuver is not { } m || m.Path.Count <= 2 || i < 0 || i >= m.Path.Count) return;
        m.Path.RemoveAt(i);
        ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); NotifyAll();
    }

    public void MoveManeuver(Maneuver m, V2 delta, bool final)
    {
        for (int i = 0; i < m.Path.Count; i++) m.Path[i] = m.Path[i] + delta;
        if (final) { ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); NotifyAll(); } else NotifyRedraw();
    }

    public void SelectManeuver(Maneuver? m)
    {
        SelectedManeuver = m;
        if (m != null) { Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; ClearPick(); ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); }
        NotifyAll();
    }

    public void SetManeuverVehicle(DrivewayVehicle v)
    {
        if (SelectedManeuver is not { } m) return;
        m.Vehicle = v; ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); NotifyAll();
    }

    /// <summary>Il mezzo percorre il tracciato nell'altro verso.</summary>
    public void ReverseManeuver()
    {
        if (SelectedManeuver is not { } m) return;
        m.Path.Reverse(); ManeuverCalc.Ensure(m, Project, Data); Message = ManeuverMessage(m); NotifyAll();
    }

    public void DeleteManeuver()
    {
        if (SelectedManeuver is not { } m) return;
        Project.Maneuvers.Remove(m); SelectedManeuver = null;
        Message = "Manovra eliminata."; NotifyAll();
    }
}
