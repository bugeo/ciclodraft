using CicloDraft.Geometry;
using CicloDraft.IO;

namespace CicloDraft.Model;

/// <summary>
/// Oggetti dei livelli del GeoPackage nascosti a uno a uno (un albero, un edificio, un marciapiede esistente…):
/// con «Nascondi oggetti» un clic sulla mappa nasconde l'oggetto, un altro clic sullo stesso punto lo rimette.
/// Gli oggetti nascosti spariscono dalla mappa, dagli agganci, dal 3D, dai fotoinserimenti e dalle esportazioni.
/// </summary>
public partial class Editor
{
    public void StartHideFeatures()
    {
        if (Data == null) return;
        if (Mode != Mode.Idle) CancelDraft(false);
        Selected = null; SelectedSection = null; SelectedMarking = null; SelectedDriveway = null; SelectedManeuver = null; ClearPick();
        Mode = Mode.HideFeatures;
        Message = "Nascondi oggetti: clic su un albero, un edificio o un altro oggetto dei livelli per nasconderlo; clic su uno nascosto (in rosso) per rimetterlo. Esc per finire.";
        NotifyAll();
    }

    public void StopHideFeatures()
    {
        if (Mode != Mode.HideFeatures) return;
        Mode = Mode.Idle; Message = HiddenSummary(); NotifyAll();
    }

    public string HiddenSummary()
    {
        int n = Data?.Layers.Sum(l => l.HiddenCount) ?? 0;
        return n == 0 ? "Nessun oggetto dei livelli nascosto." : $"{n} oggett{(n == 1 ? "o" : "i")} dei livelli nascost{(n == 1 ? "o" : "i")}.";
    }

    public record FeatureHit(GpkgLayer Layer, string Key, string Label, V2? Point, NetTopologySuite.Geometries.Polygon? Poly, Ring? Ring, bool Hidden);

    /// <summary>Oggetto dei livelli (visibili e con un ruolo) sotto il punto: prima i punti (alberi), poi il poligono più piccolo, poi le linee.</summary>
    public FeatureHit? FeatureAt(V2 w, double tol)
    {
        if (Data is not { } d) return null;
        var layers = d.Layers.Where(l => l.Role != 0 && l.Visible).ToList();
        FeatureHit? best = null; double bd = Math.Max(tol, 1.2);
        foreach (var l in layers)
            foreach (var p in l.AllPoints)
            {
                double dd = V2.Dist(p, w);
                if (dd < bd) { bd = dd; var k = GpkgLayer.PointKey(p, d.Origin); best = new(l, k, l.IsTrees ? "albero" : "punto", p, null, null, l.HiddenKeys.Contains(k)); }
            }
        if (best != null) return best;
        var pt = new NetTopologySuite.Geometries.Point(w.X, w.Y);
        double ba = double.MaxValue;
        foreach (var l in layers)
            foreach (var lp in l.AllPolys)
            {
                var env = lp.Poly.EnvelopeInternal;
                if (w.X < env.MinX || w.X > env.MaxX || w.Y < env.MinY || w.Y > env.MaxY) continue;
                if (lp.Poly.Area >= ba || !lp.Poly.Contains(pt)) continue;
                ba = lp.Poly.Area;
                var k = GpkgLayer.PolyKey(lp, d.Origin);
                best = new(l, k, (LayerRole)l.Role == LayerRole.Muri || (LayerRole)l.Role == LayerRole.Edifici3D ? "edificio" : "poligono", null, lp.Poly, null, l.HiddenKeys.Contains(k));
            }
        if (best != null) return best;
        double bl = tol;
        foreach (var l in layers.Where(l => l.AllPolys.Count == 0))
            foreach (var r in l.AllRings)
            {
                if (w.X < r.Box.MinX - tol || w.X > r.Box.MaxX + tol || w.Y < r.Box.MinY - tol || w.Y > r.Box.MaxY + tol) continue;
                var pts = r.Closed ? new List<V2>(r.Pts) { r.Pts[0] } : r.Pts;
                double dd = PL.Project(pts, w).Distance;
                if (dd < bl) { bl = dd; var k = GpkgLayer.RingKey(r, d.Origin); best = new(l, k, "linea", null, null, r, l.HiddenKeys.Contains(k)); }
            }
        return best;
    }

    public void ToggleFeatureAt(V2 w, double tol)
    {
        if (Mode != Mode.HideFeatures || Data is not { } d) return;
        if (FeatureAt(w, tol) is not { } f) { Message = "Qui non c'è nessun oggetto dei livelli visibili."; NotifyAll(); return; }
        var set = new HashSet<string>(f.Layer.HiddenKeys);
        bool hide = !set.Remove(f.Key);
        if (hide) set.Add(f.Key);
        f.Layer.SetHidden(set, d.Origin);
        // un edificio sta spesso in due livelli (muri ed edifici 3D): si nasconde (o si rimette) in tutti e due
        if (f.Poly is { } fp && (LayerRole)f.Layer.Role is LayerRole.Muri or LayerRole.Edifici3D)
            foreach (var other in d.Layers.Where(l => l != f.Layer && (LayerRole)l.Role is LayerRole.Muri or LayerRole.Edifici3D))
            {
                var oset = new HashSet<string>(other.HiddenKeys); bool changed = false;
                foreach (var lp in other.AllPolys)
                {
                    if (!lp.Poly.EnvelopeInternal.Intersects(fp.EnvelopeInternal)) continue;
                    double inter;
                    try { inter = lp.Poly.Intersection(fp).Area; } catch { continue; }
                    if (inter < 0.5 * Math.Min(lp.Poly.Area, fp.Area)) continue;
                    var k = GpkgLayer.PolyKey(lp, d.Origin);
                    changed |= hide ? oset.Add(k) : oset.Remove(k);
                }
                if (changed) other.SetHidden(oset, d.Origin);
            }
        d.HiddenVersion++;
        Message = (hide ? $"Nascosto: {f.Label} del livello {f.Layer.Name}." : $"Rimesso: {f.Label} del livello {f.Layer.Name}.") + " " + HiddenSummary();
        NotifyAll();
    }

    /// <summary>Rimette tutti gli oggetti nascosti.</summary>
    public void ShowAllFeatures()
    {
        if (Data is not { } d) return;
        foreach (var l in d.Layers.Where(l => l.HiddenCount > 0)) l.SetHidden(Array.Empty<string>(), d.Origin);
        d.HiddenVersion++;
        Message = "Tutti gli oggetti dei livelli sono di nuovo visibili.";
        NotifyAll();
    }
}
