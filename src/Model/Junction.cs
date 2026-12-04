using CicloDraft.Geometry;

namespace CicloDraft.Model;

/// <summary>
/// Intersezione: un'area di carreggiata che unisce le testate di più corsie. Il contorno passa per le testate scelte
/// (ognuna da un capo all'altro) e le collega, girando attorno all'incrocio, con raccordi curvi tangenti ai bordi delle
/// corsie. Si ricalcola quando le corsie cambiano.
/// </summary>
public static class Junction
{
    /// <summary>Testata: i due capi (A, B) e, per ciascuno, la direzione del bordo della corsia verso l'incrocio.</summary>
    public readonly record struct Cap(V2 A, V2 B, V2 TA, V2 TB)
    {
        public V2 Mid => (A + B) * 0.5;
    }

    /// <summary>Elementi che possono avere una testata da collegare (le superfici della strada).</summary>
    public static bool CanJoin(Element e) => e.Error == null && e.Polygon.Count >= 3 && !e.IsTree && !e.IsJunction
        && e.Type is not (ElementType.Rotatoria or ElementType.Marciapiede or ElementType.Aiuola);

    static V2 Dir(V2 v) => v.Len < 1e-9 ? new V2(0, 0) : v * (1 / v.Len);

    /// <summary>Testata di un elemento a tracciato: il segmento tra il primo (o l'ultimo) punto dei due lati.</summary>
    static Cap? TrackCap(Element e, int end)
    {
        if (e.Mode == ElementMode.Polygon || e.Inner.Count < 2 || e.Outer.Count < 2) return null;
        V2 Tan(List<V2> l, bool atEnd)
        {
            double L = PL.Length(l), d = Math.Min(1.0, L * 0.5);
            return atEnd ? Dir(l[^1] - PL.PointAt(l, L - d)) : Dir(l[0] - PL.PointAt(l, d));
        }
        return end == 1
            ? new Cap(e.Inner[^1], e.Outer[^1], Tan(e.Inner, true), Tan(e.Outer, true))
            : new Cap(e.Inner[0], e.Outer[0], Tan(e.Inner, false), Tan(e.Outer, false));
    }

    /// <summary>
    /// Testata di un poligono: il lato più vicino al punto, allungato sui lati vicini quasi allineati; la direzione ai due
    /// capi è quella dei lati adiacenti (presa ad almeno un metro, per non risentire dei vertici fitti).
    /// </summary>
    static Cap? PolygonCap(List<V2> ring, V2 p)
    {
        int n = ring.Count;
        if (n < 3) return null;
        int best = -1; double bd = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            double d = PL.Project(new List<V2> { ring[i], ring[(i + 1) % n] }, p).Distance;
            if (d < bd) { bd = d; best = i; }
        }
        if (best < 0) return null;
        var dir = Dir(ring[(best + 1) % n] - ring[best]);
        int i0 = best, i1 = (best + 1) % n;
        bool Aligned(V2 a, V2 b) => V2.Dist(a, b) > 1e-6 && V2.Dot(Dir(b - a), dir) > Math.Cos(10 * Math.PI / 180);
        for (int k = 0; k < n - 2 && Aligned(ring[(i0 - 1 + n) % n], ring[i0]); k++) i0 = (i0 - 1 + n) % n;
        for (int k = 0; k < n - 2 && Aligned(ring[i1], ring[(i1 + 1) % n]); k++) i1 = (i1 + 1) % n;
        V2 a0 = ring[i0], b0 = ring[i1];
        V2 Back(int i, int step)
        {
            var v = ring[i];
            for (int k = 1; k < n; k++)
            {
                var q = ring[((i + step * k) % n + n) % n];
                if (V2.Dist(q, v) >= 1.0 || k == n - 1) return Dir(v - q);
            }
            return new V2(0, 0);
        }
        return new Cap(a0, b0, Back(i0, -1), Back(i1, 1));
    }

    /// <summary>Testata attuale di un collegamento (null se l'elemento non c'è più).</summary>
    public static Cap? CapOf(Project p, JunctionLeg leg)
    {
        if (p.Find(leg.El) is not { Error: null } e || e.Polygon.Count < 3) return null;
        if (leg.End >= 0 && TrackCap(e, leg.End) is { } tc) return tc;
        var pc = PolygonCap(e.Polygon, new V2(leg.X, leg.Y));
        if (pc is { } c) { leg.X = c.Mid.X; leg.Y = c.Mid.Y; }   // segue la testata se il poligono cambia
        return pc;
    }

    /// <summary>Distanza massima dal puntatore alla testata perché la si possa scegliere (m).</summary>
    public static double PickRadius(double tol) => Math.Max(tol * 1.5, 0.75);

    /// <summary>
    /// Testata dell'elemento vicina al punto, o null: solo le testate, mai i lati lunghi. Per un tracciato le due testate
    /// sono i capi della sua linea; per un poligono sono i lati corti (lunghi al più circa una larghezza della striscia,
    /// stimata come 2 × superficie / perimetro).
    /// </summary>
    public static JunctionLeg? PickLeg(Element e, V2 w, double tol)
    {
        if (!CanJoin(e)) return null;
        double R = PickRadius(tol);
        double D(Cap c) => PL.Project(new List<V2> { c.A, c.B }, w).Distance;
        if (e.Mode != ElementMode.Polygon)
        {
            if (TrackCap(e, 0) is not { } c0 || TrackCap(e, 1) is not { } c1) return null;
            double d0 = D(c0), d1 = D(c1);
            var (c, end, d) = d1 < d0 ? (c1, 1, d1) : (c0, 0, d0);
            return d <= R ? new JunctionLeg { El = e.Id, End = end, X = c.Mid.X, Y = c.Mid.Y } : null;
        }
        if (PolygonCap(e.Polygon, w) is not { } pc || D(pc) > R) return null;
        var ring = new List<V2>(e.Polygon) { e.Polygon[0] };
        double per = PL.Length(ring), width = per > 0 ? 2 * Math.Abs(PL.RingArea(e.Polygon)) / per : 0;
        if (V2.Dist(pc.A, pc.B) > 1.6 * width + 1) return null;   // lato lungo: non è una testata
        return new JunctionLeg { El = e.Id, End = -1, X = pc.Mid.X, Y = pc.Mid.Y };
    }

    /// <summary>Contorno dell'intersezione (senza ripetere il primo punto), o null con il motivo.</summary>
    public static List<V2>? Ring(Project p, Element e, out string? error) => Ring(p, e.Legs, out error);

    public static List<V2>? Ring(Project p, IReadOnlyList<JunctionLeg> legs, out string? error)
    {
        error = null;
        var caps = new List<Cap>();
        foreach (var l in legs)
        {
            if (CapOf(p, l) is not { } c) { error = "Una delle corsie collegate non esiste più"; return null; }
            caps.Add(c);
        }
        if (caps.Count < 2) { error = "Servono almeno due testate"; return null; }
        return RingOf(caps, out error);
    }

    /// <summary>
    /// Le testate in giro attorno al loro baricentro (in senso antiorario); ognuna percorsa da un capo all'altro, poi un
    /// raccordo curvo (Bézier) dal suo secondo capo al primo capo della successiva, tangente ai bordi delle due corsie.
    /// Se i raccordi si incrociano si accorciano le maniglie, fino a lati dritti.
    /// </summary>
    public static List<V2>? RingOf(List<Cap> caps, out string? error)
    {
        error = null;
        var C = new V2(caps.Average(c => c.Mid.X), caps.Average(c => c.Mid.Y));
        var ord = caps.Select(c =>
        {
            // ogni testata da destra a sinistra vista dal baricentro (verso antiorario)
            var a = c.A - C; var b = c.B - C;
            return a.X * b.Y - a.Y * b.X >= 0 ? c : new Cap(c.B, c.A, c.TB, c.TA);
        }).OrderBy(c => Math.Atan2(c.Mid.Y - C.Y, c.Mid.X - C.X)).ToList();
        foreach (var k in new[] { 0.42, 0.25, 0.1, 0.0 })
        {
            var ring = new List<V2>();
            for (int i = 0; i < ord.Count; i++)
            {
                var c = ord[i]; var nx = ord[(i + 1) % ord.Count];
                ring.Add(c.A); ring.Add(c.B);
                var p0 = c.B; var p3 = nx.A;
                double d = V2.Dist(p0, p3);
                if (d < 0.05 || k == 0) continue;
                var p1 = p0 + c.TB * (d * k); var p2 = p3 + nx.TA * (d * k);
                const int K = 20;
                for (int j = 1; j < K; j++)
                {
                    double t = j / (double)K, u = 1 - t;
                    ring.Add(p0 * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + p3 * (t * t * t));
                }
            }
            ring = PL.Dedup(ring);
            if (ring.Count >= 2 && V2.Dist(ring[0], ring[^1]) < 1e-6) ring.RemoveAt(ring.Count - 1);
            if (ring.Count < 3) continue;
            var poly = Project.ToNts(ring);
            if (poly is { IsValid: true } && poly.Area > 0.5) return ring;
        }
        error = "Le testate scelte non formano un'area: scegline altre o in un altro ordine";
        return null;
    }
}
