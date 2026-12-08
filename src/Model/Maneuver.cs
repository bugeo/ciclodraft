using CicloDraft.Geometry;
using CicloDraft.IO;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Manovra di un mezzo lungo un tracciato disegnato: la linea è il percorso del centro dell'asse anteriore (dove guida
/// il conducente); l'asse posteriore la insegue (modello a bicicletta) e taglia le curve all'interno. L'ingombro è
/// l'insieme delle sagome della carrozzeria lungo tutto il percorso.
/// </summary>
public class Maneuver
{
    public int Id { get; set; }
    public List<V2> Path { get; set; } = new();
    public DrivewayVehicle Vehicle { get; set; } = DrivewayVehicle.Auto;

    // ── calcolati ──
    public NtsGeometry? Area;
    /// <summary>Elementi del progetto (non strada) attraversati, con la superficie.</summary>
    public List<(Element el, double area, NtsGeometry part)> Conflicts = new();
    /// <summary>Parti dell'ingombro dentro gli edifici.</summary>
    public NtsGeometry? BuildingHit;
    public double BuildingArea;
    /// <summary>Punti dove la curva è più stretta di quanto il mezzo possa sterzare.</summary>
    public List<V2> Tight = new();
    /// <summary>Percorso arrotondato: negli angoli dei punti cliccati una curva con il raggio di sterzata del mezzo.</summary>
    public List<V2> Smooth = new();
    /// <summary>Sagoma del mezzo all'inizio e alla fine.</summary>
    public List<V2> StartBody = new(), EndBody = new();
    public string? Problem;
    internal object? Key;

    public double Length => PL.Length(Smooth.Count >= 2 ? Smooth : Path);
}

public static class ManeuverCalc
{
    static readonly GeometryFactory Gf = new();

    /// <summary>Elementi che il mezzo non dovrebbe attraversare: tutto tranne carreggiate, corsie e corsie ciclabili.</summary>
    static bool Obstacle(Element e) => e.Type is not (ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia
        or ElementType.CorsiaCiclabile or ElementType.Separatore or ElementType.SostaBus or ElementType.Rotatoria or ElementType.Intersezione or ElementType.Indefinito
        or ElementType.Albero or ElementType.FilareAlberi);   // le chiome stanno in alto: il mezzo ci passa sotto

    public static void Ensure(Maneuver m, Project p, GpkgData? data)
    {
        var h = new HashCode();
        h.Add(m.Vehicle); foreach (var q in m.Path) h.Add(q);
        foreach (var e in p.Shown) h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e.Polygon));
        h.Add(data?.GetHashCode() ?? 0);
        var key = h.ToHashCode();
        if (m.Key is int k && k == key) return;
        m.Key = key;
        Compute(m, p, data);
    }

    /// <summary>
    /// Arrotonda gli angoli della spezzata con archi di raggio r (tangenti ai due tratti). Se i tratti sono troppo corti per
    /// l'arco, il raggio si riduce a quello che ci sta e il vertice va in «tight»: lì il mezzo non riesce a girare.
    /// </summary>
    public static List<V2> Fillet(List<V2> p, double r, List<V2> tight)
    {
        int n = p.Count;
        if (n < 3) return new List<V2>(p);
        var seg = new double[n - 1];
        for (int i = 0; i + 1 < n; i++) seg[i] = V2.Dist(p[i], p[i + 1]);
        // tratto disponibile per la curva su ogni lato del vertice: metà del tratto se è condiviso con un'altra curva
        var res = new List<V2> { p[0] };
        for (int i = 1; i + 1 < n; i++)
        {
            var a = (p[i] - p[i - 1]).Norm(); var b = (p[i + 1] - p[i]).Norm();
            double cross = a.X * b.Y - a.Y * b.X, dot = Math.Clamp(V2.Dot(a, b), -1, 1);
            double th = Math.Atan2(Math.Abs(cross), dot);          // angolo di svolta
            if (th < 0.01) { res.Add(p[i]); continue; }
            double availPrev = i - 1 == 0 ? seg[i - 1] : seg[i - 1] / 2, availNext = i + 1 == n - 1 ? seg[i] : seg[i] / 2;
            double tn = Math.Tan(Math.Min(th, Math.PI - 0.02) / 2);
            double k = r * tn, rr = r;
            double avail = Math.Min(availPrev, availNext);
            if (k > avail) { k = avail; rr = k / tn; if (rr < r * 0.97) tight.Add(p[i]); }
            var t1 = p[i] - a * k; var t2 = p[i] + b * k;
            double side = Math.Sign(cross);
            var c = t1 + a.LeftNormal * (side * rr);
            double a0 = Math.Atan2(t1.Y - c.Y, t1.X - c.X), a1 = Math.Atan2(t2.Y - c.Y, t2.X - c.X), da = a1 - a0;
            while (da > Math.PI) da -= 2 * Math.PI;
            while (da < -Math.PI) da += 2 * Math.PI;
            int m = Math.Max(3, (int)Math.Ceiling(Math.Abs(da) * rr / 0.25));
            for (int j = 0; j <= m; j++) { double ang = a0 + da * j / m; res.Add(new V2(c.X + rr * Math.Cos(ang), c.Y + rr * Math.Sin(ang))); }
        }
        res.Add(p[^1]);
        return PL.Dedup(res);
    }

    static List<V2> Body(V2 rear, V2 hd, double len, double wid, double ro)
    {
        var l = hd.LeftNormal * (wid / 2); var b = rear - hd * ro; var a = b + hd * len;
        return new List<V2> { b + l, a + l, a - l, b - l };
    }

    static Polygon Poly(List<V2> q) => Gf.CreatePolygon(q.Append(q[0]).Select(v => new Coordinate(v.X, v.Y)).ToArray());

    static void Compute(Maneuver m, Project p, GpkgData? data)
    {
        m.Area = null; m.Conflicts = new(); m.BuildingHit = null; m.BuildingArea = 0; m.Tight = new(); m.Problem = null;
        m.StartBody = new(); m.EndBody = new(); m.Smooth = new();
        var ctrl = PL.Dedup(m.Path);
        if (ctrl.Count < 2 || PL.Length(ctrl) < 1) { m.Problem = "Il tracciato è troppo corto."; return; }
        var (len, wid, wb, ro, R) = DrivewayCalc.Dims(m.Vehicle);
        // raggio minimo dell'asse anteriore (quello del tracciato): R è il raggio dell'asse posteriore
        double rf = Math.Sqrt(R * R + wb * wb);
        var path = Fillet(ctrl, rf, m.Tight);
        m.Smooth = path;
        double L = PL.Length(path);
        // il mezzo parte allineato al primo tratto
        var f0 = path[0]; var d0 = PL.TangentAt(path, 0);
        var rear = f0 - d0 * wb;
        var pieces = new List<NtsGeometry>();
        const double step = 0.2;
        for (double s = 0; ; s += step)
        {
            bool last = s >= L;
            if (last) s = L;
            var f = PL.PointAt(path, s);
            var v = f - rear;
            if (v.Len > 1e-6) rear = f - v.Norm() * wb;   // l'asse posteriore insegue l'anteriore
            var hd = (f - rear).Norm();
            var body = Body(rear, hd, len, wid, ro);
            if (s == 0) m.StartBody = body;
            pieces.Add(Poly(body));
            if (last) { m.EndBody = body; break; }
        }
        NtsGeometry area;
        try { area = NetTopologySuite.Operation.Union.CascadedPolygonUnion.Union(pieces); }
        catch { area = Gf.BuildGeometry(pieces).Buffer(0); }
        try { var sm = area.Buffer(0.1).Buffer(-0.1); if (!sm.IsEmpty) area = sm; } catch { }
        m.Area = area;
        var env = area.EnvelopeInternal;
        foreach (var e in p.Shown.Where(x => Obstacle(x) && x.Error == null && x.Polygon.Count >= 3))
        {
            var pg = Project.ToNts(e.Polygon); if (pg == null) continue;
            NtsGeometry pv = pg.IsValid ? pg : pg.Buffer(0);
            if (!pv.EnvelopeInternal.Intersects(env)) continue;
            try { var x = pv.Intersection(area); if (x.Area > 0.05) m.Conflicts.Add((e, x.Area, x)); } catch { }
        }
        // edifici (livelli con ruolo «muri»)
        if (data != null)
        {
            var bb = new BBox(env.MinX, env.MinY, env.MaxX, env.MaxY);
            var hits = new List<NtsGeometry>();
            foreach (var (_, _, r) in data.RingsWithRole(LayerRole.Muri, LayerRole.Recinzioni))
            {
                if (!r.Closed || r.Pts.Count < 3 || !r.Box.Intersects(bb)) continue;
                try
                {
                    NtsGeometry b = Poly(r.Pts); if (!b.IsValid) b = b.Buffer(0);
                    var x = b.Intersection(area); if (x.Area > 0.05) hits.Add(x);
                }
                catch { }
            }
            if (hits.Count > 0)
            {
                try { m.BuildingHit = NetTopologySuite.Operation.Union.CascadedPolygonUnion.Union(hits); } catch { m.BuildingHit = Gf.BuildGeometry(hits); }
                m.BuildingArea = m.BuildingHit.Area;
            }
        }
    }
}
