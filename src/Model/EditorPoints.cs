using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Albero e rotatoria: si mettono con un clic sul centro (la rotatoria con un secondo clic sul raggio esterno).
/// Selezionati, si spostano trascinando il centro e si allargano trascinando il cerchio.
/// </summary>
public partial class Editor
{
    /// <summary>Tipo che si sta posando (Albero o Rotatoria).</summary>
    public ElementType PointType;
    /// <summary>Rotatoria: centro già cliccato (poi si sceglie il raggio).</summary>
    public V2? PointCenter;

    public void StartPlacePoint(ElementType t)
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.PlacePoint; PointType = t; PointCenter = null;
        Message = t == ElementType.Rotatoria
            ? "Rotatoria: clic sul centro, poi muovi il puntatore e clic per il raggio esterno. Esc annulla."
            : t == ElementType.Arbusto ? "Arbusto: clic sulla mappa per ogni arbusto (alto al massimo 1,2 m). Esc per finire."
            : "Albero: clic sulla mappa per ogni albero. Esc per finire.";
        NotifyAll();
    }

    /// <summary>Raggio della rotatoria in anteprima (distanza del puntatore dal centro).</summary>
    public double PointPreviewRadius(V2 mouse) => PointCenter is { } c ? Math.Max(4, V2.Dist(c, mouse)) : Element.DefaultWidth(PointType);

    public void PointClick(V2 w)
    {
        if (Mode != Mode.PlacePoint || PointType == ElementType.Intersezione) return;
        if (PointType is ElementType.Albero or ElementType.Arbusto)
        {
            var e = CreatePoint(PointType, w, Element.DefaultWidth(PointType));
            if (PointType == ElementType.Arbusto) e.TreeHeight = 1.0;
            LastCreated = e;
            Message = PointType == ElementType.Arbusto ? $"{e.Name} messo. Clic per un altro arbusto, Esc per finire." : $"{e.Name} messo. Clic per un altro albero, Esc per finire.";
            NotifyAll();
            return;
        }
        if (PointCenter is not { } c) { PointCenter = w; Message = "Rotatoria: muovi il puntatore e clic per il raggio esterno (Invio conferma il raggio sotto il puntatore)."; NotifyAll(); return; }
        double r = V2.Dist(c, w) < 1 ? Element.DefaultWidth(ElementType.Rotatoria) : Math.Max(4, V2.Dist(c, w));
        FinishRoundabout(r);
    }

    public void FinishRoundabout(double? r = null)
    {
        if (Mode != Mode.PlacePoint || PointType != ElementType.Rotatoria || PointCenter is not { } c) return;
        double R = Math.Round(r ?? Element.DefaultWidth(ElementType.Rotatoria), 1);
        var e = CreatePoint(ElementType.Rotatoria, c, R);
        e.InnerRadius = Math.Max(0, Math.Round(R - 7, 1));
        Project.Build(e);
        Mode = Mode.Idle; PointCenter = null;
        Selected = e; LastCreated = e;
        Message = $"{e.Name}: raggio esterno {R:0.0} m. Trascina il centro per spostarla e il cerchio per cambiare il raggio.";
        NotifyAll();
    }

    /// <summary>Ultimo elemento creato con la posa a punti (per «ripeti»).</summary>
    public Element? LastCreated;

    Element CreatePoint(ElementType t, V2 center, double width)
    {
        var e = new Element { Id = Project.NextId++, Type = t, Name = Project.NewName(t), Width = width };
        Adopt(e);
        Project.Elements.Add(e);
        var own = Project.AddEdge("Centro di " + e.Name); own.Owner = e.Id;
        own.Points = new List<V2> { center }; own.Anchors = null;
        e.Mode = ElementMode.Polygon; e.Base = new EdgeRef(EdgeKind.Road, own.Id);
        e.Start = 0; e.End = 0; e.ToEnd = true; e.Side = 1;
        Project.Build(e);
        return e;
    }

    /// <summary>Maniglie dell'albero o della rotatoria selezionati: 0 = centro, 1 = cerchio esterno, 2 = isola centrale; −1 = nessuna.</summary>
    public int HitPointHandle(V2 w, double tol)
    {
        if (Mode != Mode.Idle || Selected is not { IsPoint: true, Error: null } e) return -1;
        double d = V2.Dist(w, e.Center);
        if (d <= Math.Max(tol, Math.Min(1.5, e.Radius * 0.35))) return 0;
        if (Math.Abs(d - e.Radius) <= tol) return 1;
        if (e.Type == ElementType.Rotatoria && e.IslandRadius > 0.5 && Math.Abs(d - e.IslandRadius) <= tol) return 2;
        return -1;
    }

    public void MovePointHandle(int h, V2 w, bool final)
    {
        if (Selected is not { IsPoint: true } e || Project.FindEdge(e.Base.Id) is not { } own) return;
        double d = V2.Dist(w, e.Center);
        switch (h)
        {
            case 0: own.Points = new List<V2> { w }; break;
            case 1:
                e.Width = e.Type == ElementType.Rotatoria ? Math.Round(Math.Clamp(d, Math.Max(4, e.IslandRadius + 2.5), 200), 1) : Math.Round(Math.Clamp(2 * d, 1, 30), 1);
                break;
            case 2: e.InnerRadius = Math.Round(Math.Clamp(d, 0, Math.Max(0, e.Width - 2.5)), 1); break;
        }
        Project.Regenerate();
        if (final) NotifyAll(); else NotifyRedraw();
    }

    public void SetSelectedTree(double? height, double? spacing)
    {
        if (Selected is not { IsTree: true } e) return;
        if (height is { } h) e.TreeHeight = e.Type == ElementType.Arbusto ? Math.Round(Math.Clamp(h, 0.2, Element.ShrubMaxHeight), 2) : Math.Round(Math.Clamp(h, 2, 40), 1);
        if (spacing is { } s && e.Type == ElementType.FilareAlberi) e.TreeSpacing = Math.Round(Math.Clamp(s, 2, 50), 1);
        Project.Regenerate(); NotifyAll();
    }

    public void SetSelectedInnerRadius(double r)
    {
        if (Selected is not { Type: ElementType.Rotatoria } e) return;
        e.InnerRadius = Math.Round(Math.Clamp(r, 0, Math.Max(0, e.Width - 2.5)), 1);
        Project.Regenerate(); NotifyAll();
    }
}
