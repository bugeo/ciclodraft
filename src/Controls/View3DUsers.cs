using CicloDraft.Geometry;
using CicloDraft.Model;
using SkiaSharp;

namespace CicloDraft.Controls;

/// <summary>
/// Utenti della strada nella vista 3D (fermi): auto, camion, corriere e moto sulle carreggiate e sulle corsie,
/// ciclisti sulle piste, pedoni sui marciapiedi, auto in sosta nei parcheggi. Figure a poche facce (carrozzeria, vetri,
/// ruote, fari; persone con gambe, braccia e testa),
/// sempre nello stesso posto per lo stesso progetto.
/// </summary>
public partial class View3D
{
    Mesh _users = new();
    List<(double x, double y, double z, double h)> _userPts = new();
    bool _showUsers;
    /// <summary>Mostra pedoni, ciclisti e veicoli (pulsante in alto nella vista 3D).</summary>
    public bool ShowUsers { get => _showUsers; set { _showUsers = value; InvalidateVisual(); } }
    public int UserCount { get; private set; }

    sealed class Builder
    {
        public readonly List<float> P = new(), N = new(); public readonly List<SKColor> C = new();
        public readonly List<int> Fig = new();
        public readonly List<(double x, double y, double z, double h)> Pts = new();
        public int Count;

        /// <summary>Fine di una figura: posizione (centro a terra) e altezza, per il test di visibilità.</summary>
        public void Done(V2 o, double z, double h) { Pts.Add((o.X, o.Y, z, h)); Count++; }

        public void Tri(V3 a, V3 b, V3 c, V3 n, SKColor col)
        {
            P.AddRange(new[] { (float)a.X, (float)a.Y, (float)a.Z, (float)b.X, (float)b.Y, (float)b.Z, (float)c.X, (float)c.Y, (float)c.Z });
            N.AddRange(new[] { (float)n.X, (float)n.Y, (float)n.Z });
            C.Add(Shade(col, n.X, n.Y, n.Z));
            Fig.Add(Count);
        }

        /// <summary>Faccia piana (poligono convesso) con la normale rivolta lontano dal punto «inside».</summary>
        public void Face(IReadOnlyList<V3> v, V3 inside, SKColor col)
        {
            if (v.Count < 3) return;
            var n = V3.Cross(v[1] - v[0], v[2] - v[0]);
            if (n.Len < 1e-12) n = V3.Cross(v[2] - v[0], v[^1] - v[0]);
            n = n.Unit;
            var cen = v.Aggregate(new V3(0, 0, 0), (acc, q) => acc + q) * (1.0 / v.Count);
            if (V3.Dot(n, cen - inside) < 0) n = n * -1;
            for (int i = 1; i + 1 < v.Count; i++) Tri(v[0], v[i], v[i + 1], n, col);
        }

        /// <summary>
        /// Solido a sei facce da 8 vertici (0-3 sotto, 4-7 sopra, nello stesso giro): scatole, tronchi di piramide,
        /// cabine con il parabrezza inclinato. Colori: sopra, fianchi (0-1 e 2-3) e testate (1-2 e 3-0).
        /// </summary>
        public void Hexa(V3[] v, SKColor top, SKColor sides, SKColor ends, bool bottom = false)
        {
            var c = v.Aggregate(new V3(0, 0, 0), (acc, q) => acc + q) * (1.0 / 8);
            Face(new[] { v[4], v[5], v[6], v[7] }, c, top);
            if (bottom) Face(new[] { v[0], v[1], v[2], v[3] }, c, top);
            Face(new[] { v[0], v[1], v[5], v[4] }, c, sides);
            Face(new[] { v[2], v[3], v[7], v[6] }, c, sides);
            Face(new[] { v[1], v[2], v[6], v[5] }, c, ends);
            Face(new[] { v[3], v[0], v[4], v[7] }, c, ends);
        }

        /// <summary>Asta a sezione quadrata tra due punti (telai, braccia, gambe).</summary>
        public void Bar(V3 p, V3 q, double th, SKColor col)
        {
            var d = (q - p).Unit;
            var u = Math.Abs(d.Z) < 0.9 ? V3.Cross(d, new V3(0, 0, 1)).Unit : V3.Cross(d, new V3(1, 0, 0)).Unit;
            var w = V3.Cross(d, u).Unit;
            double h = th / 2;
            V3 K(V3 o, double a, double b) => o + u * (a * h) + w * (b * h);
            var v = new[] { K(p, -1, -1), K(p, 1, -1), K(p, 1, 1), K(p, -1, 1), K(q, -1, -1), K(q, 1, -1), K(q, 1, 1), K(q, -1, 1) };
            var c = (p + q) * 0.5;
            for (int i = 0; i < 4; i++) { int j = (i + 1) % 4; Face(new[] { v[i], v[j], v[j + 4], v[i + 4] }, c, col); }
            Face(new[] { v[4], v[5], v[6], v[7] }, c, col); Face(new[] { v[0], v[1], v[2], v[3] }, c, col);
        }

        /// <summary>Cilindro (ruote): asse orizzontale «ax», raggio r, mezza larghezza hw; fianchi «cap», battistrada «band».</summary>
        public void Cyl(V3 c, V3 ax, double r, double hw, int n, SKColor band, SKColor cap, double hub = 0, SKColor hubCol = default)
        {
            var up = new V3(0, 0, 1); var side = V3.Cross(ax, up).Unit;
            V3 R(int i, double rr, double off) { double t = 2 * Math.PI * i / n; return c + side * (Math.Cos(t) * rr) + up * (Math.Sin(t) * rr) + ax * off; }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Face(new[] { R(i, r, -hw), R(j, r, -hw), R(j, r, hw), R(i, r, hw) }, c, band);
            }
            foreach (var sg in new[] { -1.0, 1.0 })
            {
                var cc = c + ax * (sg * hw);
                if (hub > 0)
                    for (int i = 0; i < n; i++)
                    {
                        int j = (i + 1) % n;
                        Face(new[] { R(i, r, sg * hw), R(j, r, sg * hw), R(j, hub, sg * hw), R(i, hub, sg * hw) }, c, cap);
                        Face(new[] { cc, R(i, hub, sg * hw * 1.02), R(j, hub, sg * hw * 1.02) }, c, hubCol);
                    }
                else Face(Enumerable.Range(0, n).Select(i => R(i, r, sg * hw)).ToList(), c, cap);
            }
        }

        /// <summary>Anello sottile (ruota di bicicletta): corona tra r0 e r1 su entrambi i lati, più il battistrada.</summary>
        public void Ring(V3 c, V3 ax, double r1, double r0, double hw, int n, SKColor col)
        {
            var up = new V3(0, 0, 1); var side = V3.Cross(ax, up).Unit;
            V3 R(int i, double rr, double off) { double t = 2 * Math.PI * i / n; return c + side * (Math.Cos(t) * rr) + up * (Math.Sin(t) * rr) + ax * off; }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                foreach (var sg in new[] { -1.0, 1.0 })
                    Face(new[] { R(i, r1, sg * hw), R(j, r1, sg * hw), R(j, r0, sg * hw), R(i, r0, sg * hw) }, c, col);
                Face(new[] { R(i, r1, -hw), R(j, r1, -hw), R(j, r1, hw), R(i, r1, hw) }, c, col);
            }
        }

        /// <summary>Ellissoide a poche facce (teste, caschi): la parte sopra «capFrom» (0-1) ha il colore «cap» (capelli).</summary>
        public void Blob(V3 c, double rx, double ry, double rz, V2 f, SKColor col, SKColor cap, double capFrom = 2)
        {
            const int n = 8; double[] lat = { -90, -45, 0, 40, 90 };
            var r = new V2(f.Y, -f.X);
            V3 Pt(double la, int i)
            {
                double phi = la * Math.PI / 180, t = 2 * Math.PI * i / n;
                double x = Math.Cos(phi) * Math.Cos(t), y = Math.Cos(phi) * Math.Sin(t);
                return new V3(c.X + f.X * x * rx + r.X * y * ry, c.Y + f.Y * x * rx + r.Y * y * ry, c.Z + Math.Sin(phi) * rz);
            }
            for (int k = 0; k + 1 < lat.Length; k++)
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n;
                    double mid = Math.Sin((lat[k] + lat[k + 1]) / 2 * Math.PI / 180);
                    var colk = mid >= capFrom ? cap : col;
                    var pts = new List<V3> { Pt(lat[k], i), Pt(lat[k], j), Pt(lat[k + 1], j), Pt(lat[k + 1], i) };
                    if (lat[k] == -90) pts.RemoveAt(1); else if (lat[k + 1] == 90) pts.RemoveAt(3);
                    Face(pts, c, colk);
                }
        }

        /// <summary>Solido estruso: profilo laterale (avanti, quota) ripetuto tra b0 e b1 (verso destra).</summary>
        public void Prism(Func<double, double, double, V3> at, IReadOnlyList<(double a, double z)> prof, double b0, double b1, SKColor side, Func<int, SKColor> edge)
        {
            var L = prof.Select(q => at(q.a, b0, q.z)).ToList(); var Rr = prof.Select(q => at(q.a, b1, q.z)).ToList();
            double ca = prof.Average(q => q.a), cz = prof.Average(q => q.z);
            var c = at(ca, (b0 + b1) / 2, cz);
            Face(L, c, side); Face(Rr, c, side);
            for (int i = 0; i < prof.Count; i++)
            {
                int j = (i + 1) % prof.Count;
                Face(new[] { L[i], L[j], Rr[j], Rr[i] }, c, edge(i));
            }
        }

        /// <summary>Parallelepipedo: centro della base (o), direzione avanti (f, orizzontale), dimensioni, quota della base.</summary>
        public void Box(V2 o, V2 f, double len, double wid, double z0, double z1, SKColor col, double back = 0, bool top = true)
        {
            var r = new V2(f.Y, -f.X);
            V3 Pt(double a, double b, double z) { var p = o + f * a + r * b; return new V3(p.X, p.Y, z); }
            double a0 = -len / 2 + back, a1 = len / 2 + back, b0 = -wid / 2, b1 = wid / 2;
            Hexa(new[] { Pt(a0, b0, z0), Pt(a1, b0, z0), Pt(a1, b1, z0), Pt(a0, b1, z0), Pt(a0, b0, z1), Pt(a1, b0, z1), Pt(a1, b1, z1), Pt(a0, b1, z1) }, col, col, col);
        }
    }

    readonly record struct V3(double X, double Y, double Z)
    {
        public static V3 operator +(V3 a, V3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V3 operator -(V3 a, V3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V3 operator *(V3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public static double Dot(V3 a, V3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static V3 Cross(V3 a, V3 b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public double Len => Math.Sqrt(X * X + Y * Y + Z * Z);
        public V3 Unit => Len < 1e-12 ? this : this * (1 / Len);
    }

    /// <summary>Sistema locale di una figura: avanti (a), destra (b), quota (z) → coordinate del mondo.</summary>
    static Func<double, double, double, V3> Frame(V2 o, V2 f)
    {
        var r = new V2(f.Y, -f.X);
        return (a, b, z) => new V3(o.X + f.X * a + r.X * b, o.Y + f.Y * a + r.Y * b, z);
    }

    static V3[] Corners(Func<double, double, double, V3> at, double a0, double a1, double b, double z0, double z1, double ta0, double ta1, double tb)
        => new[] { at(a0, -b, z0), at(a1, -b, z0), at(a1, b, z0), at(a0, b, z0), at(ta0, -tb, z1), at(ta1, -tb, z1), at(ta1, tb, z1), at(ta0, tb, z1) };

    static readonly SKColor[] CarColors =
    {
        new(0xE8, 0xE8, 0xE6), new(0x2B, 0x2F, 0x36), new(0x8D, 0x93, 0x9B), new(0xB0, 0x2A, 0x2A), new(0x1F, 0x4E, 0x8C),
        new(0xC9, 0xC2, 0xB0), new(0x3D, 0x6B, 0x4A), new(0xF0, 0xF0, 0xF0), new(0x5A, 0x5E, 0x66),
    };
    static readonly SKColor[] Shirts = { new(0x3B, 0x6E, 0xC4), new(0xD9, 0x4F, 0x3D), new(0x4C, 0x9A, 0x5B), new(0xE5, 0xB2, 0x3B), new(0x7A, 0x4F, 0xA3), new(0xF2, 0xF2, 0xF2), new(0x2E, 0x2E, 0x2E), new(0x8A, 0x6E, 0x4B) };
    static readonly SKColor[] Skins = { new(0xF1, 0xC8, 0xA6), new(0xE0, 0xB0, 0x8C), new(0xC6, 0x8E, 0x66), new(0x8D, 0x5A, 0x3B), new(0x5E, 0x3A, 0x26) };
    static readonly SKColor[] Hairs = { new(0x2A, 0x1E, 0x16), new(0x4A, 0x32, 0x20), new(0x9A, 0x6B, 0x3C), new(0xD8, 0xC0, 0x8A), new(0xB8, 0xB8, 0xB8), new(0x15, 0x15, 0x15) };
    static readonly SKColor Skin = new(0xE0, 0xB0, 0x8C), Dark = new(0x24, 0x27, 0x2C), Glass = new(0x2C, 0x3A, 0x4A), Tyre = new(0x1A, 0x1A, 0x1A),
        Rim = new(0xA8, 0xAD, 0xB4), HeadLight = new(0xF4, 0xF1, 0xE0), TailLight = new(0xB8, 0x1E, 0x1E), Bumper = new(0x30, 0x33, 0x38);

    static SKColor Darker(SKColor c, double k) => new((byte)(c.Red * k), (byte)(c.Green * k), (byte)(c.Blue * k));

    static void Wheel(Builder b, Func<double, double, double, V3> at, V2 f, double a, double bb, double r, double hw)
    {
        var r2 = new V2(f.Y, -f.X);
        b.Cyl(at(a, bb, r), new V3(r2.X, r2.Y, 0), r, hw, 10, Tyre, Tyre, r * 0.6, Rim);
    }

    /// <summary>Automobile: carrozzeria con cofano e bagagliaio, abitacolo con i vetri inclinati, ruote, fari e luci posteriori.</summary>
    static void Car(Builder b, V2 o, V2 f, double z, SKColor col, int shape = 0)
    {
        var at = Frame(o, f);
        V3 A(double a, double bb, double h) => at(a, bb, z + h);
        bool suv = shape == 1, hatch = shape == 2;
        double L = suv ? 4.5 : hatch ? 3.9 : 4.3, W = 1.8, h0 = 0.26, belt = suv ? 1.02 : 0.9, roof = suv ? 1.66 : 1.44, wr = suv ? 0.36 : 0.31;
        double fa = L / 2, ra = -L / 2;
        // fianco della carrozzeria (profilo laterale)
        var prof = new List<(double, double)>
        {
            (ra + 0.05, z + h0), (fa - 0.08, z + h0), (fa, z + h0 + 0.18), (fa - 0.02, z + belt - 0.22), (fa - 0.35, z + belt - 0.05),
            (fa - 1.15, z + belt), (ra + (hatch ? 0.2 : 0.55), z + belt + 0.02), (ra + 0.02, z + belt - 0.1), (ra, z + h0 + 0.2)
        };
        b.Prism((a, bb, h) => at(a, bb, h), prof, -W / 2, W / 2, col, i => i == 0 ? Bumper : col);
        // abitacolo: parabrezza e lunotto inclinati, tetto del colore dell'auto
        double c0 = hatch ? ra + 0.25 : ra + 0.75, c1 = fa - 1.2, t0 = hatch ? ra + 0.35 : ra + 1.15, t1 = fa - 1.95 + (suv ? 0.25 : 0);
        b.Hexa(Corners((a, bb, h) => at(a, bb, z + h), c0, c1, W / 2 - 0.06, belt, roof, t0, t1, W / 2 - 0.16), col, Glass, Glass);
        // montanti tra i vetri
        foreach (var s in new[] { -1, 1 })
            b.Bar(A((t0 + t1) / 2 + 0.05, s * (W / 2 - 0.105), belt), A((t0 + t1) / 2 - 0.05, s * (W / 2 - 0.15), roof - 0.01), 0.07, col);
        // fari e luci posteriori
        foreach (var s in new[] { -1, 1 })
        {
            b.Box(o + f * (fa - 0.03) + new V2(f.Y, -f.X) * (s * (W / 2 - 0.3)), f, 0.08, 0.36, z + belt - 0.36, z + belt - 0.24, HeadLight);
            b.Box(o + f * (ra + 0.01) + new V2(f.Y, -f.X) * (s * (W / 2 - 0.25)), f, 0.04, 0.32, z + belt - 0.3, z + belt - 0.18, TailLight);
        }
        foreach (var (a, s) in new[] { (fa - 0.85, 1), (fa - 0.85, -1), (ra + 0.8, 1), (ra + 0.8, -1) })
            Wheel(b, (aa, bb, h) => at(aa, bb, z + h), f, a, s * (W / 2 - 0.1), wr, 0.11);
        b.Done(o, z, roof);
    }

    static void Truck(Builder b, V2 o, V2 f, double z, SKColor col)
    {
        var at = Frame(o, f);
        Func<double, double, double, V3> Z = (a, bb, h) => at(a, bb, z + h);
        const double fa = 4.25, W = 2.4;
        b.Hexa(Corners(Z, 2.35, fa, W / 2, 0.55, 1.7, 2.35, fa - 0.02, W / 2), col, col, col);               // cabina, parte bassa
        b.Hexa(Corners(Z, 2.4, fa - 0.02, W / 2 - 0.02, 1.7, 2.75, 2.45, fa - 0.35, W / 2 - 0.08), col, Glass, Glass); // vetri
        b.Box(o + f * (fa + 0.03), f, 0.08, W - 0.1, z + 0.45, z + 0.75, Bumper);
        foreach (var s in new[] { -1, 1 }) b.Box(o + f * (fa + 0.01) + new V2(f.Y, -f.X) * (s * 0.85), f, 0.04, 0.35, z + 0.85, z + 1.0, HeadLight);
        b.Box(o - f * 1.95, f, 4.6, 0.9, z + 0.55, z + 0.95, Bumper);                                         // telaio
        b.Box(o - f * 1.0, f, 6.4, 2.5, z + 0.95, z + 3.6, new SKColor(0xEE, 0xEE, 0xEA));                    // cassone
        foreach (var s in new[] { -1, 1 }) b.Box(o + f * (-4.23) + new V2(f.Y, -f.X) * (s * 0.95), f, 0.04, 0.3, z + 0.65, z + 0.85, TailLight);
        foreach (var a in new[] { 3.3, -1.9, -3.1 })
            foreach (var s in new[] { 1, -1 })
                Wheel(b, Z, f, a, s * 1.02, 0.5, 0.15);
        b.Done(o, z, 3.6);
    }

    static void Bus(Builder b, V2 o, V2 f, double z, SKColor col)
    {
        var at = Frame(o, f);
        Func<double, double, double, V3> Z = (a, bb, h) => at(a, bb, z + h);
        const double fa = 6.0, W = 2.5;
        // a fasce sovrapposte (senza compenetrazioni, che con il disegno «dal fondo» darebbero strisce oblique)
        b.Hexa(Corners(Z, -fa, fa, W / 2, 0.35, 1.25, -fa, fa, W / 2), col, col, col);
        b.Hexa(Corners(Z, -fa, fa, W / 2, 1.25, 2.55, -fa + 0.05, fa - 0.12, W / 2), col, Glass, Glass);
        b.Hexa(Corners(Z, -fa + 0.05, fa - 0.12, W / 2, 2.55, 3.05, -fa + 0.25, fa - 0.4, W / 2 - 0.12), new SKColor(0xE6, 0xE8, 0xEA), col, col);
        // montanti dei finestrini
        var r = new V2(f.Y, -f.X);
        for (double a = -fa + 0.6; a < fa - 1.5; a += 1.45)
            foreach (var s in new[] { -1, 1 })
                b.Box(o + f * a + r * (s * (W / 2 + 0.005)), f, 0.12, 0.01, z + 1.25, z + 2.55, col);
        b.Box(o + f * (fa + 0.02), f, 0.06, W - 0.1, z + 0.3, z + 0.55, Bumper);
        b.Box(o + f * (fa + 0.005), f, 0.02, W - 0.5, z + 2.3, z + 2.5, new SKColor(0x10, 0x10, 0x10));   // indicatore di linea
        foreach (var s in new[] { -1, 1 })
        {
            b.Box(o + f * (fa + 0.01) + r * (s * 0.95), f, 0.03, 0.35, z + 0.6, z + 0.78, HeadLight);
            b.Box(o + f * (-fa - 0.01) + r * (s * 0.95), f, 0.03, 0.3, z + 0.6, z + 0.9, TailLight);
        }
        foreach (var a in new[] { 3.7, -3.3 })
            foreach (var s in new[] { 1, -1 })
                Wheel(b, Z, f, a, s * 1.08, 0.5, 0.16);
        b.Done(o, z, 3.05);
    }

    /// <summary>Pedone: gambe e braccia in un passo, busto più largo alle spalle, testa con i capelli.</summary>
    static void Person(Builder b, V2 o, V2 f, double z, SKColor shirt, SKColor legs, int seed = 0)
    {
        var rnd = new Random(seed);
        double h = 1.62 + rnd.NextDouble() * 0.24;
        var skin = Skins[rnd.Next(Skins.Length)]; var hair = Hairs[rnd.Next(Hairs.Length)];
        var at = Frame(o, f);
        V3 A(double a, double bb, double hh) => at(a, bb, z + hh);
        double step = 0.10 + rnd.NextDouble() * 0.12, hip = 0.5 * h, sh = 0.82 * h;
        // gambe (una avanti e una indietro)
        b.Bar(A(0, -0.09, hip), A(step, -0.09, 0.05), 0.13, legs);
        b.Bar(A(0, 0.09, hip), A(-step, 0.09, 0.05), 0.13, legs);
        b.Box(o + f * (step + 0.04) + new V2(f.Y, -f.X) * -0.09, f, 0.24, 0.1, z, z + 0.07, Dark);
        b.Box(o + f * (-step + 0.04) + new V2(f.Y, -f.X) * 0.09, f, 0.24, 0.1, z, z + 0.07, Dark);
        // busto
        b.Hexa(Corners((a, bb, hh) => at(a, bb, z + hh), -0.1, 0.1, 0.16, hip - 0.04, sh, -0.11, 0.11, 0.21), shirt, shirt, shirt);
        // braccia (contrarie alle gambe)
        foreach (var s in new[] { -1.0, 1.0 })
        {
            double sw = -s * step * 0.8;
            var sho = A(0, s * 0.25, sh - 0.04); var elb = A(sw * 0.5, s * 0.27, sh - 0.3 * h * 0.62); var hand = A(sw, s * 0.27, hip - 0.02);
            b.Bar(sho, elb, 0.09, shirt); b.Bar(elb, hand, 0.075, skin);
        }
        b.Bar(A(0, 0, sh - 0.02), A(0, 0, sh + 0.06), 0.09, skin);                       // collo
        b.Blob(A(0.01, 0, sh + 0.14), 0.1, 0.085, 0.12, f, skin, hair, 0.2);              // testa
        b.Done(o, z, h);
    }

    static void Rider(Builder b, V2 o, V2 f, double z, SKColor shirt, bool moto, SKColor body, int seed = 0)
    {
        var rnd = new Random(seed);
        var at = Frame(o, f);
        V3 A(double a, double bb, double hh) => at(a, bb, z + hh);
        var r2 = new V2(f.Y, -f.X); var ax = new V3(r2.X, r2.Y, 0);
        var skin = Skins[rnd.Next(Skins.Length)]; var legs = rnd.NextDouble() < 0.6 ? Dark : new SKColor(0x3C, 0x4E, 0x72);
        if (moto)
        {
            Wheel(b, (a, bb, hh) => at(a, bb, z + hh), f, 0.72, 0, 0.32, 0.07);
            Wheel(b, (a, bb, hh) => at(a, bb, z + hh), f, -0.72, 0, 0.32, 0.07);
            var prof = new List<(double, double)> { (-0.75, z + 0.42), (0.55, z + 0.38), (0.75, z + 0.7), (0.45, z + 0.95), (0.05, z + 0.98), (-0.25, z + 0.85), (-0.85, z + 0.82) };
            b.Prism((a, bb, hh) => at(a, bb, hh), prof, -0.17, 0.17, body, _ => body);
            b.Bar(A(0.72, 0, 0.32), A(0.5, 0, 1.05), 0.06, Rim);                              // forcella
            b.Bar(A(0.5, -0.35, 1.08), A(0.5, 0.35, 1.08), 0.04, Dark);                       // manubrio
            b.Box(o + f * 0.78, f, 0.06, 0.14, z + 0.82, z + 0.92, HeadLight);
            // pilota
            var hipP = A(-0.25, 0, 1.0); var shP = A(0.05, 0, 1.55);
            b.Bar(hipP, shP, 0.34, shirt);
            foreach (var s in new[] { -1.0, 1.0 })
            {
                b.Bar(A(-0.2, s * 0.14, 0.98), A(0.2, s * 0.2, 0.78), 0.14, legs);
                b.Bar(A(0.2, s * 0.2, 0.78), A(0.05, s * 0.2, 0.42), 0.12, legs);
                b.Bar(A(0.05, s * 0.2, 1.5), A(0.45, s * 0.3, 1.1), 0.09, shirt);
            }
            b.Blob(A(0.08, 0, 1.78), 0.15, 0.14, 0.15, f, Dark, Dark);                        // casco
            b.Done(o, z, 1.9);
            return;
        }
        // bicicletta
        foreach (var a in new[] { 0.52, -0.52 }) b.Ring(A(a, 0, 0.34), ax, 0.34, 0.3, 0.018, 16, Tyre);
        V3 rh = A(-0.52, 0, 0.34), fh = A(0.52, 0, 0.34), bb = A(-0.08, 0, 0.3), seat = A(-0.2, 0, 0.9), head = A(0.38, 0, 0.88);
        b.Bar(rh, bb, 0.035, body); b.Bar(bb, seat, 0.04, body); b.Bar(seat, rh, 0.03, body);
        b.Bar(bb, head, 0.045, body); b.Bar(seat, head, 0.04, body); b.Bar(head, fh, 0.035, body);
        b.Bar(A(0.36, -0.28, 1.02), A(0.36, 0.28, 1.02), 0.03, Dark); b.Bar(head, A(0.36, 0, 1.02), 0.035, body);   // manubrio
        b.Box(o + f * -0.22, f, 0.26, 0.12, z + 0.9, z + 0.96, Dark);                                          // sella
        // ciclista: busto inclinato in avanti, braccia al manubrio, una gamba su e una giù
        var hip = A(-0.2, 0, 0.98); var sh = A(0.12, 0, 1.5);
        b.Bar(hip, sh, 0.3, shirt);
        foreach (var s in new[] { -1.0, 1.0 })
        {
            double up = s > 0 ? 0.62 : 0.38;
            var knee = A(0.12, s * 0.13, up + 0.18); var foot = A(-0.04 + (s > 0 ? 0.08 : -0.08), s * 0.13, up - 0.22);
            b.Bar(A(-0.18, s * 0.1, 0.95), knee, 0.13, legs); b.Bar(knee, foot, 0.1, legs);
            b.Bar(A(0.12, s * 0.2, 1.45), A(0.34, s * 0.26, 1.04), 0.08, rnd.NextDouble() < 0.5 ? shirt : skin);
        }
        bool helmet = rnd.NextDouble() < 0.5;
        b.Bar(A(0.13, 0, 1.5), A(0.16, 0, 1.58), 0.08, skin);
        b.Blob(A(0.19, 0, 1.7), 0.1, 0.085, 0.115, f, skin, helmet ? Shirts[rnd.Next(Shirts.Length)] : Hairs[rnd.Next(Hairs.Length)], helmet ? -0.1 : 0.2);
        b.Done(o, z, 1.8);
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
            // si tolgono gli elementi che stanno sopra: quelli più piccoli e, per la carreggiata (che sta sempre sotto), tutti gli altri
            bool bottom = e.Type == ElementType.Carreggiata;
            var over = p.Shown.Where(o => o != e && o.Error == null && o.Polygon.Count >= 3
                                          && (bottom ? o.Type != ElementType.Carreggiata || o.Metrics.Area < a : o.Type != ElementType.Carreggiata && o.Metrics.Area < a))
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

    /// <summary>Persone e veicoli per il visore: triangoli (x, y, quota) e colore già ombreggiato (RGBA in un uint, little-endian).</summary>
    public static (float[] P, uint[] C) UsersForVr(Project p)
    {
        var m = BuildUsers(p, out _, out _);
        var c = new uint[m.C.Length];
        for (int i = 0; i < c.Length; i++) { var k = m.C[i]; c[i] = k.Red | (uint)k.Green << 8 | (uint)k.Blue << 16 | 0xFF000000u; }
        return (m.P, c);
    }

    static Mesh BuildUsers(Project p, out int count, out List<(double x, double y, double z, double h)> pts)
    {
        var b = new Builder();
        var laneAreas = p.Shown.Where(x => x.Type is ElementType.Corsia or ElementType.CorsiaDoppia && x.Error == null && x.Polygon.Count >= 3)
                               .Select(x => Project.ToNts(x.Polygon)).Where(g => g != null).Select(g => g!.IsValid ? (NetTopologySuite.Geometries.Geometry)g : g.Buffer(0)).ToList();
        static double SafeOverlap(NetTopologySuite.Geometries.Geometry a, NetTopologySuite.Geometries.Geometry c) { try { return a.Intersection(c).Area; } catch { return 0; } }
        foreach (var e in p.Shown)
        {
            if (e.Error != null || e.Polygon.Count < 3) continue;
            if (e.Type is not (ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia or ElementType.Ciclabile or ElementType.CiclabileMono
                or ElementType.CorsiaCiclabile or ElementType.Ciclopedonale or ElementType.Marciapiede or ElementType.Parcheggio or ElementType.ParcheggioPettine or ElementType.ParcheggioLisca or ElementType.SostaBus)) continue;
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
                    // i veicoli stanno sulle corsie: una carreggiata con delle corsie disegnate sopra resta libera
                    if (e.Type == ElementType.Carreggiata && Project.ToNts(e.Polygon) is { } cg)
                    {
                        var cgv = cg.IsValid ? (NetTopologySuite.Geometries.Geometry)cg : cg.Buffer(0);
                        if (laneAreas.Any(la => la.EnvelopeInternal.Intersects(cgv.EnvelopeInternal) && SafeOverlap(la, cgv) > 1.0)) break;
                    }
                    int lanes = Math.Max(1, e.EffectiveDividers + 1);
                    for (int i = 0; i < lanes; i++)
                    {
                        double t = (i + 0.5) / lanes;
                        // si tiene la destra: le corsie a sinistra della linea vanno nell'altro verso (non con il senso unico)
                        // la corsia si percorre dall'inizio alla fine della sua linea; la carreggiata pure se è a senso unico
                        bool back = e.Type == ElementType.Carreggiata && !e.IsOneWay && lanes > 1 && t < 0.5;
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
                                        case "auto": Car(b, c, f, z, col, rnd.Next(5) switch { 0 => 1, 1 => 2, _ => 0 }); break;
                                        case "moto": Rider(b, c, f, z, Shirts[rnd.Next(Shirts.Length)], true, col, rnd.Next()); break;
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
                case ElementType.Ciclabile or ElementType.CiclabileMono or ElementType.CorsiaCiclabile or ElementType.Ciclopedonale:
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
                        // corsia ciclabile: verso della linea (dall'inizio alla fine); pista a più corsie: si tiene la destra
                        bool back = e.Type == ElementType.CorsiaCiclabile ? false : lanes > 1 ? lane == 0 : rnd.NextDouble() < 0.3;
                        var f = back ? cs.f * -1 : cs.f;
                        bool walker = mixed && rnd.NextDouble() < 0.5;
                        if (!zone.Fits(c, f, walker ? 0.4 : 1.8, 0.5)) continue;
                        var shirt = Shirts[rnd.Next(Shirts.Length)];
                        if (walker) Person(b, c, f, z, shirt, Dark, rnd.Next());
                        else Rider(b, c, f, z, shirt, false, CarColors[rnd.Next(CarColors.Length)], rnd.Next());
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
                        Person(b, c, f, z, Shirts[rnd.Next(Shirts.Length)], rnd.NextDouble() < 0.6 ? Dark : new SKColor(0x3C, 0x4E, 0x72), rnd.Next());
                        if (w >= 2.2 && rnd.NextDouble() < 0.25)   // a volte in due, affiancati
                        {
                            var d = (cs.b - cs.a) * (0.6 / w);
                            var c2 = t < 0.5 ? c + d : c - d;
                            if (zone.Fits(c2, f, 0.5, 0.6)) Person(b, c2, f, z, Shirts[rnd.Next(Shirts.Length)], Dark, rnd.Next());
                        }
                    }
                    break;
                }
                case ElementType.SostaBus when e.Mode == ElementMode.Offset && e.RefLine.Count >= 2:
                {
                    // un autobus fermo a metà della sosta, nel verso della linea
                    double G = PL.Length(e.RefLine), sc = G / 2;
                    var P = PL.PointAt(e.RefLine, sc); var tg = PL.TangentAt(e.RefLine, sc); var n = tg.LeftNormal; double w = e.RefWidthAt(sc);
                    var c = e.CenteredPlain ? P : P + n * (e.RefSign * w / 2);
                    if (G >= 12.5 && w >= 2.6 && zone.Fits(c, tg, 12, 2.5))
                        Bus(b, c, tg, z, rnd.NextDouble() < 0.5 ? new SKColor(0xD8, 0x8A, 0x2B) : new SKColor(0x2F, 0x7D, 0xC2));
                    break;
                }
                case ElementType.ParcheggioPettine or ElementType.ParcheggioLisca when e.Mode == ElementMode.Offset && e.RefLine.Count >= 2 && !e.CenteredPlain:
                {
                    // auto in sosta di muso verso il marciapiede, una per stallo (circa due su tre)
                    double G = PL.Length(e.RefLine), step = e.StallStep;
                    double ang = e.Type == ElementType.ParcheggioLisca ? Math.Clamp(e.StallAngle, 20, 90) * Math.PI / 180 : Math.PI / 2;
                    for (double s = 0; s + step <= G + 0.01; s += step)
                    {
                        double w = e.RefWidthAt(s + step / 2), sk = w / Math.Tan(ang);
                        if (s + step + sk > G + 0.01) break;
                        if (rnd.NextDouble() > 0.65) continue;
                        double sc = s + step / 2 + sk / 2;
                        var P = PL.PointAt(e.RefLine, sc); var tg = PL.TangentAt(e.RefLine, sc); var n = tg.LeftNormal * e.RefSign;
                        var c = P + n * (w / 2);
                        var f = (tg * Math.Cos(ang) - n * Math.Sin(ang)).Norm();   // dalla strada verso il marciapiede
                        if (w < 4.3 || !zone.Fits(c, f, 4.2, 1.7)) continue;
                        Car(b, c, f, z, CarColors[rnd.Next(CarColors.Length)], rnd.Next(5) switch { 0 => 1, 1 => 2, _ => 0 });
                    }
                    break;
                }
                case ElementType.Parcheggio when e.Mode == ElementMode.Offset && e.RefLine.Count >= 2:
                {
                    double G = PL.Length(e.RefLine), step = Math.Max(4.5, e.StallLength);
                    for (double s = 0; s + step <= G + 0.01; s += step)
                    {
                        if (rnd.NextDouble() > 0.65) continue;   // stallo libero
                        double sc = s + step / 2;
                        var P = PL.PointAt(e.RefLine, sc); var tg = PL.TangentAt(e.RefLine, sc); var n = tg.LeftNormal; double w = e.RefWidthAt(sc);
                        var c = e.CenteredPlain ? P : P + n * (e.RefSign * w / 2);
                        var f = tg;   // auto in sosta nel verso della linea del parcheggio (dall'inizio alla fine)
                        if (w < 1.9 || !zone.Fits(c, f, 4.2, 1.7)) continue;
                        Car(b, c, f, z, CarColors[rnd.Next(CarColors.Length)], rnd.Next(5) switch { 0 => 1, 1 => 2, _ => 0 });
                    }
                    break;
                }
            }
        }
        count = b.Count; pts = b.Pts;
        int nt = b.C.Count;
        var zs = new float[nt];
        for (int i = 0; i < nt; i++) zs[i] = Math.Max(b.P[9 * i + 2], Math.Max(b.P[9 * i + 5], b.P[9 * i + 8]));
        return new Mesh
        {
            P = b.P.ToArray(), C = b.C.ToArray(), N = b.N.ToArray(), Tall = Enumerable.Repeat(true, nt).ToArray(),
            B = Enumerable.Repeat(-1, nt).ToArray(), Z = zs, A = new float[nt], G = b.Fig.ToArray()
        };
    }
}
