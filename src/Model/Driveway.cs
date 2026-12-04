using CicloDraft.Geometry;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace CicloDraft.Model;

public enum DrivewayVehicle { Auto, Furgone }

/// <summary>Corsia da cui si entra e su cui si esce: la linea passa per J (sul gambo della T), il veicolo va nel verso Dir.</summary>
public class DrivewayLane
{
    public V2 J { get; set; }
    /// <summary>Verso di marcia (versore).</summary>
    public V2 Dir { get; set; }
    /// <summary>Tratto di corsia prima dell'incrocio (da dove arriva il veicolo) e dopo (dove va), in metri.</summary>
    public double Back { get; set; } = 12;
    public double Ahead { get; set; } = 12;
    public V2 Tail => J - Dir * Back;
    public V2 Head => J + Dir * Ahead;
}

/// <summary>
/// Passo carraio (ingresso carrabile) disegnato come una T: il gambo va dal cancello G alla corsia; sulla corsia un
/// segmento con la freccia del verso di marcia. Con il doppio senso il gambo prosegue fino alla seconda corsia,
/// con la sua freccia. Il programma calcola l'area di manovra che serve a un'auto (o a un furgone) per entrare dalle
/// corsie e uscire sulle corsie, girando con il raggio di sterzata minimo, e la confronta con i parcheggi disegnati.
/// </summary>
public class Driveway
{
    public int Id { get; set; }
    /// <summary>Cancello: punto dove il veicolo entra nella proprietà.</summary>
    public V2 G { get; set; }
    /// <summary>Una corsia (senso unico) o due (doppio senso, la prima è quella vicina al cancello).</summary>
    public List<DrivewayLane> Lanes { get; set; } = new();
    public DrivewayVehicle Vehicle { get; set; } = DrivewayVehicle.Auto;
    public bool In { get; set; } = true;
    public bool Out { get; set; } = true;

    public bool TwoWay => Lanes.Count >= 2;

    // ── calcolati ──
    public NtsGeometry? Area;
    public List<(Element el, double area, NtsGeometry part)> Conflicts = new();
    public string? Problem;
    internal object? Key;

    /// <summary>Direzione del gambo, dal cancello verso l'interno della proprietà.</summary>
    public V2 Inward => Lanes.Count == 0 ? new V2(0, 1) : (G - Lanes[0].J).Norm();
    /// <summary>Asse del gambo: dal cancello alla corsia più lontana.</summary>
    public V2 StemEnd => Lanes.Count == 0 ? G : Lanes[^1].J;
    /// <summary>Riporta la seconda corsia sul prolungamento del gambo (cancello → prima corsia).</summary>
    public void Align()
    {
        if (Lanes.Count < 2) return;
        var n = Inward; var l2 = Lanes[1];
        double s = V2.Dot(l2.J - G, n);
        l2.J = G + n * Math.Min(s, V2.Dot(Lanes[0].J - G, n) - 0.5);
    }

    public static string Label(DrivewayVehicle v) => v == DrivewayVehicle.Auto ? "Auto (4,5 × 1,8 m)" : "Furgone (5,5 × 2,0 m)";
}

/// <summary>
/// Area di manovra di un passo carraio: il veicolo (modello a bicicletta: l'asse posteriore segue la traiettoria)
/// arriva lungo la corsia dalla coda della freccia, gira con il raggio minimo ed entra lungo il gambo nel cancello;
/// per l'uscita fa il contrario e se ne va verso la punta della freccia. L'area è l'unione delle sagome del veicolo.
/// </summary>
public static class DrivewayCalc
{
    static readonly GeometryFactory Gf = new();

    /// <summary>Misure del veicolo: lunghezza, larghezza, passo, sbalzo posteriore, raggio minimo dell'asse posteriore.</summary>
    public static (double len, double wid, double wb, double rear, double r) Dims(DrivewayVehicle v) => v switch
    {
        DrivewayVehicle.Furgone => (5.5, 2.0, 3.4, 1.1, 3.6),
        _ => (4.5, 1.8, 2.7, 0.9, 3.3)   // diametro di sterzata tra muri circa 11 m
    };

    static bool IsRoad(Element e) => e.Type is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia
        && e.Error == null && e.Mode != ElementMode.Polygon && e.Guide.Count >= 2 && e.Polygon.Count >= 3;
    static bool IsRoadPoly(Element e) => e.Type is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia or ElementType.Rotatoria or ElementType.Intersezione
        && e.Error == null && e.Mode == ElementMode.Polygon && e.Polygon.Count >= 3;

    /// <summary>
    /// Verso della strada nel punto q (entro 25 m), o null: per una strada a senso unico il suo verso di marcia, altrimenti
    /// la direzione della linea (o del lato più vicino di un poligono).
    /// </summary>
    public static (V2 t, bool oneWay)? RoadDir(Project p, V2 q)
    {
        var best = p.Shown.Where(IsRoad).Select(e => (e, pr: PL.Project(e.Guide, q))).Where(x => x.pr.Distance < 25)
                          .OrderBy(x => x.pr.Distance).FirstOrDefault();
        if (best.e != null) return (PL.TangentAt(best.e.Guide, best.pr.Station), best.e.IsOneWay);
        var pb = p.Shown.Where(IsRoadPoly).Select(e => (e, ring: e.Polygon.Append(e.Polygon[0]).ToList()))
                        .Select(x => (x.e, x.ring, pr: PL.Project(x.ring, q))).Where(x => x.pr.Distance < 25)
                        .OrderBy(x => x.pr.Distance).FirstOrDefault();
        if (pb.e == null) return null;
        return (PL.TangentAt(pb.ring, pb.pr.Station), false);
    }

    /// <summary>
    /// Nuova T: cancello g, prima corsia nel punto j1 e, per il doppio senso, seconda corsia in j2. La direzione delle corsie
    /// è quella della strada sotto (perpendicolare al gambo se non c'è); il verso: quello del senso unico della strada,
    /// altrimenti si tiene la destra (la corsia vicina al cancello ha il cancello sulla sua destra).
    /// </summary>
    public static Driveway Create(Project p, V2 g, V2 j1, V2? j2)
    {
        var d = new Driveway { G = g };
        var n = (g - j1).Norm();
        var rd = RoadDir(p, j1);
        var t = rd?.t ?? n.LeftNormal;
        if (Math.Abs(V2.Dot(t, n)) > 0.97) t = n.LeftNormal;   // strada parallela al gambo: non ha senso
        var right = n.LeftNormal;                                // verso con il cancello a destra
        if (!(rd?.oneWay ?? false) || j2 != null) { if (V2.Dot(t, right) < 0) t = t * -1; }
        d.Lanes.Add(new DrivewayLane { J = j1, Dir = t });
        if (j2 is { } q)
        {
            var rd2 = RoadDir(p, q);
            var t2 = rd2?.t ?? t;
            if (Math.Abs(V2.Dot(t2, n)) > 0.97) t2 = t;
            if (V2.Dot(t2, t) > 0) t2 = t2 * -1;                 // la seconda corsia va nell'altro verso
            d.Lanes.Add(new DrivewayLane { J = q, Dir = t2 });
            d.Align();
        }
        return d;
    }

    /// <summary>Ricalcola l'area se è cambiata la T, il veicolo o i parcheggi.</summary>
    public static void Ensure(Driveway d, Project p)
    {
        var h = new HashCode();
        h.Add(d.G); h.Add(d.Vehicle); h.Add(d.In); h.Add(d.Out);
        foreach (var l in d.Lanes) { h.Add(l.J); h.Add(l.Dir); h.Add(l.Back); h.Add(l.Ahead); }
        foreach (var e in p.Shown.Where(x => x.IsParking)) h.Add(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(e.Polygon));
        var key = h.ToHashCode();
        if (d.Key is int k && k == key) return;
        d.Key = key;
        Compute(d, p);
    }

    static void Compute(Driveway d, Project p)
    {
        d.Area = null; d.Conflicts = new(); d.Problem = null;
        if (d.Lanes.Count == 0 || V2.Dist(d.G, d.Lanes[0].J) < 0.5) { d.Problem = "Il gambo della T è troppo corto: allontana il cancello dalla corsia."; return; }
        var n = d.Inward; var c = d.G;
        var (len, wid, wb, rear, R) = Dims(d.Vehicle);
        var pieces = new List<NtsGeometry>();
        foreach (var l in d.Lanes)
        {
            var t = l.Dir.Norm();
            if (Math.Abs(V2.Dot(t, n)) > 0.985) { d.Problem = "Una corsia è quasi parallela al gambo: girane la freccia."; continue; }
            // entrata: dalla coda della freccia lungo la corsia, curva, dentro il cancello
            if (d.In) pieces.AddRange(Sweep(TurnPath(l.J, t, c, n, R, l.Back), len, wid, rear));
            // uscita: dal cancello lungo il gambo, curva, via verso la punta della freccia
            if (d.Out) pieces.AddRange(Sweep(TurnPath(l.J, t * -1, c, n, R, l.Ahead).AsEnumerable().Reverse().ToList(), len, wid, rear));
        }
        if (pieces.Count == 0) { d.Problem ??= "Nessuna manovra: attiva Entrata o Uscita."; return; }
        NtsGeometry area;
        try { area = NetTopologySuite.Operation.Union.CascadedPolygonUnion.Union(pieces); }
        catch { area = Gf.BuildGeometry(pieces).Buffer(0); }
        try { var sm = area.Buffer(0.25).Buffer(-0.25); if (!sm.IsEmpty) area = sm; } catch { }   // chiude le fessure tra le sagome
        d.Area = area;
        foreach (var pk in p.Shown.Where(x => x.IsParking && x.Error == null && x.Polygon.Count >= 3))
        {
            var pg = Project.ToNts(pk.Polygon); if (pg == null) continue;
            NtsGeometry pv = pg.IsValid ? pg : pg.Buffer(0);
            if (!pv.EnvelopeInternal.Intersects(area.EnvelopeInternal)) continue;
            try { var x = pv.Intersection(area); if (x.Area > 0.05) d.Conflicts.Add((pk, x.Area, x)); } catch { }
        }
    }

    /// <summary>
    /// Traiettoria per entrare: dalla corsia (punto p, verso dir) alla curva di raggio R tangente alla corsia e all'asse
    /// dell'apertura (che va verso l'interno, n), poi dentro per «inside» metri. Prima della curva «before» metri di corsia.
    /// </summary>
    static List<V2> TurnPath(V2 p, V2 dir, V2 c, V2 n, double R, double reach, double inside = 5.5)
    {
        var res = new List<V2>();
        // incrocio tra la linea della corsia e l'asse dell'apertura
        double den = dir.X * n.Y - dir.Y * n.X;
        if (Math.Abs(den) < 1e-6) return res;
        var w = c - p;
        double tl = (w.X * n.Y - w.Y * n.X) / den;
        var X = p + dir * tl;
        double ang = Math.Acos(Math.Clamp(V2.Dot(dir, n), -1, 1));
        if (ang < 0.05) return res;
        double k = R * Math.Tan(ang / 2);
        var t1 = X - dir * k; var t2 = X + n * k;
        // centro della curva: dalla parte verso cui si gira
        double side = Math.Sign(dir.X * n.Y - dir.Y * n.X);   // +1 = a sinistra
        var cc = t1 + dir.LeftNormal * (side * R);
        // la corsia comincia «reach» metri prima dell'incrocio con il gambo
        double before = Math.Max(0, reach - k);
        res.Add(t1 - dir * before);
        for (double s = before - 0.5; s > 0; s -= 0.5) res.Add(t1 - dir * s);
        double a0 = Math.Atan2(t1.Y - cc.Y, t1.X - cc.X), a1 = Math.Atan2(t2.Y - cc.Y, t2.X - cc.X);
        double da = a1 - a0;
        while (da > Math.PI) da -= 2 * Math.PI;
        while (da < -Math.PI) da += 2 * Math.PI;
        int m = Math.Max(4, (int)Math.Ceiling(Math.Abs(da) * R / 0.3));
        for (int i = 0; i <= m; i++) { double a = a0 + da * i / m; res.Add(new V2(cc.X + R * Math.Cos(a), cc.Y + R * Math.Sin(a))); }
        // dritto fino a «inside» metri oltre l'apertura
        double toGate = V2.Dot(c - t2, n);
        for (double s = 0.5; s <= Math.Max(0, toGate) + inside; s += 0.5) res.Add(t2 + n * s);
        return res;
    }

    /// <summary>Sagome del veicolo lungo la traiettoria dell'asse posteriore (il muso avanti nel verso del percorso).</summary>
    static IEnumerable<NtsGeometry> Sweep(List<V2> path, double len, double wid, double rear)
    {
        for (int i = 0; i + 1 < path.Count; i++)
        {
            var p = path[i]; var f = (path[i + 1] - p).Norm();
            if (f.Len < 0.5) continue;
            var l = f.LeftNormal * (wid / 2);
            var b = p - f * rear; var a = b + f * len;
            var cs = new[] { b + l, a + l, a - l, b - l, b + l }.Select(q => new Coordinate(q.X, q.Y)).ToArray();
            yield return Gf.CreatePolygon(cs);
        }
    }
}
