using CicloDraft.Geometry;
using CicloDraft.Model;
using SkiaSharp;

namespace CicloDraft.Controls;

/// <summary>
/// Utenti della strada nella vista 3D (fermi): auto, camion, corriere e moto sulle carreggiate e sulle corsie,
/// ciclisti sulle piste, pedoni sui marciapiedi, auto in sosta nei parcheggi. Figure semplici a blocchi,
/// sempre nello stesso posto per lo stesso progetto.
/// </summary>
public partial class View3D
{
    Mesh _users = new();
    bool _showUsers;
    /// <summary>Mostra pedoni, ciclisti e veicoli (pulsante in alto nella vista 3D).</summary>
    public bool ShowUsers { get => _showUsers; set { _showUsers = value; InvalidateVisual(); } }
    public int UserCount { get; private set; }

    sealed class Builder
    {
        public readonly List<float> P = new(), N = new(); public readonly List<SKColor> C = new();
        public int Count;

        void Tri(V3 a, V3 b, V3 c, V3 n, SKColor col)
        {
            P.AddRange(new[] { (float)a.X, (float)a.Y, (float)a.Z, (float)b.X, (float)b.Y, (float)b.Z, (float)c.X, (float)c.Y, (float)c.Z });
            N.AddRange(new[] { (float)n.X, (float)n.Y, (float)n.Z });
            C.Add(Shade(col, n.X, n.Y, n.Z));
        }

        /// <summary>Parallelepipedo: centro della base (o), direzione avanti (f, orizzontale), dimensioni, quota della base.</summary>
        public void Box(V2 o, V2 f, double len, double wid, double z0, double z1, SKColor col, double back = 0, bool top = true)
        {
            var r = new V2(f.Y, -f.X);
            V3 Pt(double a, double b, double z) { var p = o + f * a + r * b; return new V3(p.X, p.Y, z); }
            double a0 = -len / 2 + back, a1 = len / 2 + back, b0 = -wid / 2, b1 = wid / 2;
            var v = new[] { Pt(a0, b0, z0), Pt(a1, b0, z0), Pt(a1, b1, z0), Pt(a0, b1, z0), Pt(a0, b0, z1), Pt(a1, b0, z1), Pt(a1, b1, z1), Pt(a0, b1, z1) };
            V3 F = new(f.X, f.Y, 0), R = new(r.X, r.Y, 0);
            void Q(int i, int j, int k, int l, V3 n) { Tri(v[i], v[j], v[k], n, col); Tri(v[i], v[k], v[l], n, col); }
            if (top) Q(4, 5, 6, 7, new V3(0, 0, 1));   // (le fasce sotto altre fasce non hanno faccia superiore)
            Q(1, 2, 6, 5, F); Q(0, 4, 7, 3, new V3(-F.X, -F.Y, 0));
            Q(2, 3, 7, 6, R); Q(0, 1, 5, 4, new V3(-R.X, -R.Y, 0));
            Count++;
        }
    }
    readonly record struct V3(double X, double Y, double Z);

    static readonly SKColor[] CarColors =
    {
        new(0xE8, 0xE8, 0xE6), new(0x2B, 0x2F, 0x36), new(0x8D, 0x93, 0x9B), new(0xB0, 0x2A, 0x2A), new(0x1F, 0x4E, 0x8C),
        new(0xC9, 0xC2, 0xB0), new(0x3D, 0x6B, 0x4A), new(0xF0, 0xF0, 0xF0), new(0x5A, 0x5E, 0x66),
    };
    static readonly SKColor[] Shirts = { new(0x3B, 0x6E, 0xC4), new(0xD9, 0x4F, 0x3D), new(0x4C, 0x9A, 0x5B), new(0xE5, 0xB2, 0x3B), new(0x7A, 0x4F, 0xA3), new(0xF2, 0xF2, 0xF2), new(0x2E, 0x2E, 0x2E) };
    static readonly SKColor Skin = new(0xE0, 0xB0, 0x8C), Dark = new(0x24, 0x27, 0x2C), Glass = new(0x3A, 0x48, 0x58), Tyre = new(0x1A, 0x1A, 0x1A);

    static void Car(Builder b, V2 o, V2 f, double z, SKColor col)
    {
        b.Box(o, f, 4.3, 1.8, z + 0.25, z + 0.95, col);
        b.Box(o, f, 2.3, 1.62, z + 0.95, z + 1.40, Glass, -0.25, top: false);
        b.Box(o, f, 2.1, 1.66, z + 1.40, z + 1.48, col, -0.25);
        foreach (var (a, s) in new[] { (1.35, 1), (1.35, -1), (-1.35, 1), (-1.35, -1) })
            b.Box(o + f * a + new V2(f.Y, -f.X) * (0.78 * s), f, 0.64, 0.22, z, z + 0.62, Tyre);
    }

    static void Truck(Builder b, V2 o, V2 f, double z, SKColor col)
    {
        b.Box(o + f * 3.0, f, 2.0, 2.4, z + 0.5, z + 1.7, col, top: false);   // cabina
        b.Box(o + f * 3.0, f, 2.0, 2.4, z + 1.7, z + 2.6, Glass, top: false); // vetri
        b.Box(o + f * 3.0, f, 2.0, 2.4, z + 2.6, z + 2.9, col);
        b.Box(o - f * 1.1, f, 6.0, 2.5, z + 0.9, z + 3.6, new SKColor(0xEE, 0xEE, 0xEA)); // cassone
        foreach (var a in new[] { 3.0, -0.5, -3.0 })
            foreach (var s in new[] { 1, -1 })
                b.Box(o + f * a + new V2(f.Y, -f.X) * (1.05 * s), f, 1.0, 0.3, z, z + 1.0, Tyre);
    }

    static void Bus(Builder b, V2 o, V2 f, double z, SKColor col)
    {
        // a fasce sovrapposte (senza compenetrazioni, che con il disegno «dal fondo» darebbero strisce oblique)
        b.Box(o, f, 12.0, 2.5, z + 0.35, z + 1.4, col, top: false);
        b.Box(o, f, 12.0, 2.5, z + 1.4, z + 2.5, Glass, top: false);      // finestrini e parabrezza
        b.Box(o, f, 12.0, 2.5, z + 2.5, z + 3.1, col);
        foreach (var a in new[] { 3.6, -3.4 })
            foreach (var s in new[] { 1, -1 })
                b.Box(o + f * a + new V2(f.Y, -f.X) * (1.08 * s), f, 1.0, 0.32, z, z + 1.0, Tyre);
    }

    static void Person(Builder b, V2 o, V2 f, double z, SKColor shirt, SKColor legs)
    {
        b.Box(o, f, 0.26, 0.36, z, z + 0.85, legs);
        b.Box(o, f, 0.28, 0.44, z + 0.85, z + 1.45, shirt);
        b.Box(o, f, 0.22, 0.2, z + 1.47, z + 1.72, Skin);
    }

    static void Rider(Builder b, V2 o, V2 f, double z, SKColor shirt, bool moto, SKColor body)
    {
        if (moto)
        {
            b.Box(o, f, 2.0, 0.42, z + 0.3, z + 0.85, body);
            foreach (var a in new[] { 0.7, -0.7 }) b.Box(o + f * a, f, 0.62, 0.16, z, z + 0.62, Tyre);
            b.Box(o - f * 0.15, f, 0.32, 0.42, z + 0.85, z + 1.45, shirt);
            b.Box(o - f * 0.05, f, 0.28, 0.28, z + 1.45, z + 1.75, Dark);   // casco
        }
        else
        {
            foreach (var a in new[] { 0.55, -0.55 }) b.Box(o + f * a, f, 0.66, 0.06, z, z + 0.68, Tyre);
            b.Box(o, f, 1.1, 0.06, z + 0.55, z + 0.75, body);               // telaio
            b.Box(o - f * 0.15, f, 0.3, 0.38, z + 0.95, z + 1.5, shirt);
            b.Box(o - f * 0.1, f, 0.22, 0.2, z + 1.52, z + 1.76, Skin);
        }
    }

    /// <summary>
    /// Zona utile di un elemento: il suo poligono meno gli elementi più piccoli disegnati sopra (es. la corsia ciclabile
    /// o i parcheggi dentro la carreggiata), così auto e persone non finiscono sulle corsie degli altri.
    /// </summary>
    sealed class Zone
    {
        public readonly NetTopologySuite.Geometries.Geometry Area;
        readonly NetTopologySuite.Geometries.Prepared.IPreparedGeometry _prep;
        public readonly List<V2> Line;
        public readonly double Length;
        static readonly NetTopologySuite.Geometries.GeometryFactory Gf = new();

        public Zone(Element e, Project p)
        {
            NetTopologySuite.Geometries.Geometry g = Project.ToNts(e.Polygon)!;
            if (!g.IsValid) g = g.Buffer(0);
            double a = e.Metrics.Area;
            var over = p.Shown.Where(o => o != e && o.Error == null && o.Polygon.Count >= 3 && o.Metrics.Area < a)
                              .Select(o => Project.ToNts(o.Polygon)).Where(x => x != null && x.EnvelopeInternal.Intersects(g.EnvelopeInternal))
                              .Select(x => x!.IsValid ? (NetTopologySuite.Geometries.Geometry)x : x.Buffer(0)).Where(x => x.Intersects(g)).ToList();
            if (over.Count > 0)
                try { g = g.Difference(NetTopologySuite.Operation.Union.UnaryUnionOp.Union(over)); } catch { }
            Area = g;
            _prep = NetTopologySuite.Geometries.Prepared.PreparedGeometryFactory.Prepare(g);
            Line = e.Guide.Count >= 2 ? e.Guide : e.Inner.Count >= 2 && e.Mode != ElementMode.Polygon ? e.Inner : CenterLine(Project.ToNts(e.Polygon)!);
            Length = Line.Count >= 2 ? PL.Length(Line) : 0;
        }

        /// <summary>
        /// Elementi disegnati come poligono (senza linea): asse ricavato dalla forma. Lungo il lato lungo del rettangolo
        /// minimo che li contiene si prendono le sezioni ogni 2 m e se ne uniscono i punti medi (anche per strade in curva).
        /// </summary>
        static List<V2> CenterLine(NetTopologySuite.Geometries.Geometry poly)
        {
            var res = new List<V2>();
            if (!poly.IsValid) poly = poly.Buffer(0);
            var rect = NetTopologySuite.Algorithm.MinimumDiameter.GetMinimumRectangle(poly).Coordinates;
            if (rect.Length < 4) return res;
            V2 r0 = new(rect[0].X, rect[0].Y), r1 = new(rect[1].X, rect[1].Y), r2 = new(rect[2].X, rect[2].Y);
            var ax = V2.Dist(r0, r1) >= V2.Dist(r1, r2) ? r1 - r0 : r2 - r1;
            double al = Math.Sqrt(ax.X * ax.X + ax.Y * ax.Y); if (al < 1e-6) return res;
            ax = ax * (1 / al); var nx = new V2(-ax.Y, ax.X);
            var cs = poly.Coordinates;
            double t0 = cs.Min(c => c.X * ax.X + c.Y * ax.Y), t1 = cs.Max(c => c.X * ax.X + c.Y * ax.Y);
            double m0 = cs.Min(c => c.X * nx.X + c.Y * nx.Y), m1 = cs.Max(c => c.X * nx.X + c.Y * nx.Y);
            for (double t = t0 + 0.5; t <= t1 - 0.5; t += 2)
            {
                var a = ax * t + nx * (m0 - 1); var b = ax * t + nx * (m1 + 1);
                var cut = poly.Intersection(Gf.CreateLineString(new[] { new NetTopologySuite.Geometries.Coordinate(a.X, a.Y), new NetTopologySuite.Geometries.Coordinate(b.X, b.Y) }));
                NetTopologySuite.Geometries.Geometry? best = null;
                for (int i = 0; i < cut.NumGeometries; i++) if (cut.GetGeometryN(i) is { Length: > 0.5 } g && (best == null || g.Length > best.Length)) best = g;
                if (best == null) continue;
                var c0 = best.Coordinates[0]; var c1 = best.Coordinates[^1];
                res.Add(new V2((c0.X + c1.X) / 2, (c0.Y + c1.Y) / 2));
            }
            // punti medi un po' levigati, così la direzione non segue ogni gradino del contorno
            if (res.Count >= 3)
            {
                var sm = new List<V2> { res[0] };
                for (int i = 1; i < res.Count - 1; i++) sm.Add((res[i - 1] + res[i] * 2 + res[i + 1]) * 0.25);
                sm.Add(res[^1]);
                res = sm;
            }
            return res;
        }

        public bool Inside(V2 q) => _prep.Contains(Gf.CreatePoint(new NetTopologySuite.Geometries.Coordinate(q.X, q.Y)));

        /// <summary>Sezione della zona alla progressiva s: il tratto trasversale (da A a B) più vicino alla linea, e la direzione.</summary>
        public (V2 a, V2 b, V2 f)? Cross(double s)
        {
            if (Length <= 0) return null;
            var p = PL.PointAt(Line, s); var f = PL.TangentAt(Line, s); var n = f.LeftNormal;
            const double R = 60;
            var ls = Gf.CreateLineString(new[] { new NetTopologySuite.Geometries.Coordinate(p.X - n.X * R, p.Y - n.Y * R), new NetTopologySuite.Geometries.Coordinate(p.X + n.X * R, p.Y + n.Y * R) });
            NetTopologySuite.Geometries.Geometry cut;
            try { cut = Area.Intersection(ls); } catch { return null; }
            var pt = Gf.CreatePoint(new NetTopologySuite.Geometries.Coordinate(p.X, p.Y));
            NetTopologySuite.Geometries.Geometry? best = null; double bd = double.MaxValue;
            for (int i = 0; i < cut.NumGeometries; i++)
            {
                var g = cut.GetGeometryN(i);
                if (g is not NetTopologySuite.Geometries.LineString l || l.Length < 0.3) continue;
                // il tratto più largo vicino alla linea (la linea di un poligono può cadere su una parte coperta da altri elementi)
                double d = l.Distance(pt);
                if (d > 12) continue;
                if (best == null || l.Length > best.Length + 0.01 || (Math.Abs(l.Length - best.Length) <= 0.01 && d < bd)) { bd = d; best = l; }
            }
            if (best is not NetTopologySuite.Geometries.LineString bl) return null;
            var c0 = bl.GetCoordinateN(0); var c1 = bl.GetCoordinateN(bl.NumPoints - 1);
            V2 A = new(c0.X, c0.Y), B = new(c1.X, c1.Y);
            // A dalla parte sinistra della linea, B dalla destra (sempre lo stesso verso)
            if ((B - A).X * n.X + (B - A).Y * n.Y > 0) (A, B) = (B, A);
            return (A, B, f);
        }

        /// <summary>Un ingombro rettangolare (lungo f) sta tutto dentro la zona.</summary>
        public bool Fits(V2 c, V2 f, double len, double wid)
        {
            var r = new V2(f.Y, -f.X);
            foreach (var (a, b) in new[] { (0.5, 0.5), (0.5, -0.5), (-0.5, 0.5), (-0.5, -0.5), (0.0, 0.0) })
                if (!Inside(c + f * (a * len) + r * (b * wid))) return false;
            return true;
        }
    }

    static Mesh BuildUsers(Project p, out int count)
    {
        var b = new Builder();
        foreach (var e in p.Shown)
        {
            if (e.Error != null || e.Polygon.Count < 3) continue;
            if (e.Type is not (ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia or ElementType.Ciclabile
                or ElementType.CorsiaCiclabile or ElementType.Ciclopedonale or ElementType.Marciapiede or ElementType.Parcheggio)) continue;
            Zone zone;
            try { zone = new Zone(e, p); } catch { continue; }
            var rnd = new Random(e.Id * 7919 + 13);
            double z = e.HasHeight ? e.Height : 0.005;
            double L = zone.Length;
            int before = b.Count;
            if (Environment.GetEnvironmentVariable("CICLODRAFT_DEBUG_UTENTI") == "1")
                Console.WriteLine($"{e.Name}: linea {zone.Line.Count} punti, {L:0.0} m, zona {zone.Area.Area:0} m², sezione a metà {(zone.Cross(L / 2) is { } cx ? V2.Dist(cx.a, cx.b).ToString("0.00") : "-")}");
            switch (e.Type)
            {
                case ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia:
                {
                    if (L < 6) break;
                    int lanes = Math.Max(1, e.EffectiveDividers + 1);
                    for (int i = 0; i < lanes; i++)
                    {
                        double t = (i + 0.5) / lanes;
                        bool back = lanes > 1 && t > 0.5;   // con più corsie, metà nell'altro verso
                        for (double s = 3 + rnd.NextDouble() * 10; s < L - 3; )
                        {
                            double r = rnd.NextDouble();
                            string kind = r < 0.68 ? "auto" : r < 0.8 ? "moto" : r < 0.9 ? "camion" : "corriera";
                            double len = kind switch { "camion" => 8.5, "corriera" => 12, "moto" => 2.1, _ => 4.3 };
                            double wid = kind switch { "camion" => 2.5, "corriera" => 2.55, "moto" => 0.8, _ => 1.85 };
                            double sc = s + len / 2;
                            if (sc > L - len / 2) break;
                            bool placed = false;
                            if (zone.Cross(sc) is { } cs && V2.Dist(cs.a, cs.b) / lanes >= wid + 0.2)
                            {
                                var c = cs.a + (cs.b - cs.a) * t;
                                var f = back ? cs.f * -1 : cs.f;
                                if (zone.Fits(c, f, len, wid))
                                {
                                    var col = CarColors[rnd.Next(CarColors.Length)];
                                    switch (kind)
                                    {
                                        case "auto": Car(b, c, f, z, col); break;
                                        case "moto": Rider(b, c, f, z, Shirts[rnd.Next(Shirts.Length)], true, col); break;
                                        case "camion": Truck(b, c, f, z, col); break;
                                        default: Bus(b, c, f, z, rnd.NextDouble() < 0.5 ? new SKColor(0xD8, 0x8A, 0x2B) : new SKColor(0x2F, 0x7D, 0xC2)); break;
                                    }
                                    placed = true;
                                }
                            }
                            s += placed ? len + 6 + rnd.NextDouble() * 22 : 2;
                        }
                    }
                    break;
                }
                case ElementType.Ciclabile or ElementType.CorsiaCiclabile or ElementType.Ciclopedonale:
                {
                    if (L < 3) break;
                    bool mixed = e.Type == ElementType.Ciclopedonale;
                    int lanes = Math.Max(1, e.EffectiveDividers + 1);
                    for (double s = 2 + rnd.NextDouble() * 8; s < L - 2; s += 6 + rnd.NextDouble() * 18)
                    {
                        if (zone.Cross(s) is not { } cs || V2.Dist(cs.a, cs.b) < 0.8) continue;
                        int lane = rnd.Next(lanes);
                        double t = (lane + 0.35 + rnd.NextDouble() * 0.3) / lanes;
                        var c = cs.a + (cs.b - cs.a) * t;
                        bool back = lanes > 1 ? lane == lanes - 1 : rnd.NextDouble() < 0.3;
                        var f = back ? cs.f * -1 : cs.f;
                        bool walker = mixed && rnd.NextDouble() < 0.5;
                        if (!zone.Fits(c, f, walker ? 0.4 : 1.8, 0.5)) continue;
                        var shirt = Shirts[rnd.Next(Shirts.Length)];
                        if (walker) Person(b, c, f, z, shirt, Dark);
                        else Rider(b, c, f, z, shirt, false, CarColors[rnd.Next(CarColors.Length)]);
                    }
                    break;
                }
                case ElementType.Marciapiede:
                {
                    if (L < 2) break;
                    for (double s = 1.5 + rnd.NextDouble() * 6; s < L - 1; s += 4 + rnd.NextDouble() * 16)
                    {
                        if (zone.Cross(s) is not { } cs) continue;
                        double w = V2.Dist(cs.a, cs.b);
                        if (w < 1.0) continue;
                        // lontano dai bordi: almeno 40 cm dal muro e dal cordolo
                        double t = (0.4 + rnd.NextDouble() * Math.Max(0, w - 0.8)) / w;
                        var c = cs.a + (cs.b - cs.a) * t;
                        var f = rnd.NextDouble() < 0.5 ? cs.f : cs.f * -1;
                        if (!zone.Fits(c, f, 0.5, 0.6)) continue;
                        Person(b, c, f, z, Shirts[rnd.Next(Shirts.Length)], rnd.NextDouble() < 0.6 ? Dark : new SKColor(0x3C, 0x4E, 0x72));
                        if (w >= 2.2 && rnd.NextDouble() < 0.25)   // a volte in due, affiancati
                        {
                            var d = (cs.b - cs.a) * (0.6 / w);
                            var c2 = t < 0.5 ? c + d : c - d;
                            if (zone.Fits(c2, f, 0.5, 0.6)) Person(b, c2, f, z, Shirts[rnd.Next(Shirts.Length)], Dark);
                        }
                    }
                    break;
                }
                case ElementType.Parcheggio when e.Mode == ElementMode.Offset && e.Guide.Count >= 2:
                {
                    double G = PL.Length(e.Guide), step = Math.Max(4.5, e.StallLength);
                    for (double s = 0; s + step <= G + 0.01; s += step)
                    {
                        if (rnd.NextDouble() > 0.65) continue;   // stallo libero
                        double sc = s + step / 2;
                        var P = PL.PointAt(e.Guide, sc); var tg = PL.TangentAt(e.Guide, sc); var n = tg.LeftNormal; double w = e.WidthAt(sc);
                        var c = e.Centered ? P : P + n * (e.Side * w / 2);
                        var f = rnd.NextDouble() < 0.5 ? tg : tg * -1;
                        if (w < 1.9 || !zone.Fits(c, f, 4.2, 1.7)) continue;
                        Car(b, c, f, z, CarColors[rnd.Next(CarColors.Length)]);
                    }
                    break;
                }
            }
        }
        count = b.Count;
        int nt = b.C.Count;
        var zs = new float[nt];
        for (int i = 0; i < nt; i++) zs[i] = Math.Max(b.P[9 * i + 2], Math.Max(b.P[9 * i + 5], b.P[9 * i + 8]));
        return new Mesh
        {
            P = b.P.ToArray(), C = b.C.ToArray(), N = b.N.ToArray(), Tall = Enumerable.Repeat(true, nt).ToArray(),
            B = Enumerable.Repeat(-1, nt).ToArray(), Z = zs, A = new float[nt]
        };
    }
}
