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
        if (from == to || from == TrackKind.None || to is TrackKind.None or TrackKind.Fill || to == TrackKind.Axis) return;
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
