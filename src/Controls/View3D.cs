using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using CicloDraft.Geometry;
using CicloDraft.IO;
using CicloDraft.Model;
using SkiaSharp;

namespace CicloDraft.Controls;

/// <summary>
/// Vista 3D della mappa (solo da guardare): la stessa scena dell'esportazione 3D, disegnata con l'algoritmo del pittore;
/// le facciate degli edifici hanno le texture dell'esportazione (finestre, persiane, vetrine), il resto colori uniformi. Gli edifici che coprono gli elementi disegnati si nascondono da soli (resta l'impronta a terra).
/// Trascina = ruota attorno al centro, tasto destro o centrale = sposta, rotella = avvicina/allontana.
/// </summary>
public partial class View3D : Control
{
    // ── scena: triangoli in coordinate locali (X = Est, Y = Nord, Z = quota) ──
    sealed class Mesh
    {
        public float[] P = Array.Empty<float>();      // 9 valori per triangolo
        public SKColor[] C = Array.Empty<SKColor>();  // colore già ombreggiato
        public float[] N = Array.Empty<float>();      // normale (3 per triangolo)
        public bool[] Tall = Array.Empty<bool>();     // sporge da terra (si ordina dopo le superfici basse)
        public int[] B = Array.Empty<int>();          // edificio di appartenenza (−1 = nessuno)
        public float[] Z = Array.Empty<float>();      // quota più alta del triangolo
        public float[] A = Array.Empty<float>();      // superficie in pianta dell'oggetto a cui appartiene
        public int[] G = Array.Empty<int>();          // figura di appartenenza (persone e veicoli)
        public float[] T = Array.Empty<float>();      // coordinate nell'atlante delle facciate (6 per triangolo; vuoto = senza texture)
        public SKColor[] CT = Array.Empty<SKColor>(); // colore da usare con la texture (luce e sfumatura dell'edificio su bianco)
        public int Count => C.Length;
    }

    sealed class Bld { public V2[] Ring = Array.Empty<V2>(); public double H; public BBox Box; }

    Mesh _proj = new(), _bldMesh = new(), _foot = new();
    List<Bld> _blds = new();
    List<(double x, double y, double z)> _samples = new();
    bool[] _hidden = Array.Empty<bool>();
    GpkgData? _sceneData;
    string _projSig = "";
    int _sceneHidden;
    bool _building;

    Editor? _ed;
    public Editor? Editor
    {
        get => _ed;
        set
        {
            if (_ed != null) _ed.StructureChanged -= OnChanged;
            _ed = value;
            if (_ed != null) _ed.StructureChanged += OnChanged;
        }
    }

    // ── camera: punto guardato (a terra), distanza, direzione (gradi da nord, orario), inclinazione ──
    public double Tx, Ty, Dist = 120, Yaw, Pitch = 40;
    const double Fov = 50;
    public int HiddenCount => _hidden.Count(h => h);
    bool _autoHide = false;
    /// <summary>Nasconde da solo gli edifici che coprono gli elementi disegnati (pulsante in alto nella vista 3D).</summary>
    public bool AutoHide { get => _autoHide; set { _autoHide = value; InvalidateVisual(); } }
    bool _texOn = true;
    /// <summary>Facciate con finestre, persiane, vetrine e portoni (le texture dell'esportazione 3D).</summary>
    public bool Facades { get => _texOn; set { _texOn = value; InvalidateVisual(); } }
    public int TriangleCount => _proj.Count + _bldMesh.Count;

    public View3D() { ClipToBounds = true; Focusable = true; }

    void OnChanged() { if (IsVisible) _ = Rebuild(); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible) _ = Rebuild();
    }

    /// <summary>Inquadra il progetto (o i dati) partendo dalla vista 2D: stesso centro e stessa direzione dell'alto.</summary>
    /// <summary>Entrando in 3D: stessa direzione dell'alto della mappa 2D, inquadrando il progetto (o il centro della vista).</summary>
    public void StartFrom(double cx, double cy, double rotDeg, double widthM)
    {
        Tx = cx; Ty = cy; Yaw = rotDeg; Pitch = 40;
        Dist = Math.Clamp(widthM * 0.75, 15, 3000);
        Fit();
    }

    public void Fit()
    {
        if (_ed == null) return;
        var pts = _ed.Project.Shown.Where(e => e.Polygon.Count >= 3).SelectMany(e => e.Polygon).ToList();
        if (pts.Count == 0 && _ed.Data != null) pts = new() { new V2(_ed.Data.Box.MinX, _ed.Data.Box.MinY), new V2(_ed.Data.Box.MaxX, _ed.Data.Box.MaxY) };
        if (pts.Count == 0) return;
        var b = BBox.Of(pts);
        Tx = (b.MinX + b.MaxX) / 2; Ty = (b.MinY + b.MaxY) / 2;
        Dist = Math.Clamp(Math.Max(b.MaxX - b.MinX, b.MaxY - b.MinY) * 0.75, 15, 3000);
        InvalidateVisual();
    }

    public void RotateBy(double deg) { Yaw = (Yaw + deg) % 360; InvalidateVisual(); }

    // ───────────── costruzione della scena ─────────────

    static string Signature(Project p)
    {
        var h = new HashCode();
        foreach (var e in p.Shown)
        {
            h.Add(e.Id); h.Add((int)e.Type); h.Add(e.Polygon.Count); h.Add(e.Height); h.Add(e.Separated); h.Add(e.Dividers); h.Add((int)e.DividerStyle); h.Add(e.OneWay);
            h.Add(e.StallLines); h.Add((int)e.StallColor); h.Add(e.StallLength); h.Add(e.StallWidth); h.Add(e.StallAngle); h.Add(e.TreeHeight); h.Add(e.TreeSpacing); h.Add(e.InnerRadius); h.Add(e.KeepTrees); h.Add(e.Width);
            foreach (var q in e.Polygon) { h.Add(Math.Round(q.X, 2)); h.Add(Math.Round(q.Y, 2)); }
        }
        foreach (var m in p.Markings) { h.Add((int)m.Kind); h.Add(Math.Round(m.Pos.X, 2)); h.Add(Math.Round(m.Pos.Y, 2)); h.Add(Math.Round(m.Angle, 3)); h.Add(Math.Round(m.Width, 2)); if (m.Path != null) foreach (var q in m.Path) { h.Add(Math.Round(q.X, 2)); h.Add(Math.Round(q.Y, 2)); } }
        return h.ToHashCode().ToString();
    }

    public async Task Rebuild()
    {
        if (_ed == null || _building) return;
        var data = _ed.Data; var proj = _ed.Project;
        var sig = Signature(proj);
        bool needB = data != _sceneData || (data != null && data.HiddenVersion != _sceneHidden), needP = sig != _projSig || needB;
        if (!needB && !needP) return;
        _building = true;
        try
        {
            var o = new Export3DOptions { Textures = false, Ground = false, BikeSymbols = false, Sun = false, Trees = true, StreetLights = false, Buildings = false };
            // il progetto si legge qui (thread dell'interfaccia): la scena si calcola su una copia
            var copy = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("vista3d.ciclo", proj, data)), data?.Origin ?? new V2(0, 0));
            copy.Regenerate();
            var pm = await Task.Run(() => ToMesh(Export3D.BuildScene(copy, data, o, out _, out _, out _), -1));
            var samples = SamplesOf(copy);
            if (needB)
            {
                var (bm, foot, blds) = await Task.Run(() =>
                {
                    var list = data != null ? Export3D.BuildingNodes(data, new Export3DOptions { Textures = true, DefaultBuildingHeight = o.DefaultBuildingHeight }) : new();
                    var meshes = new List<Mesh>(); var fl = new List<Mesh>(); var bl = new List<Bld>();
                    for (int i = 0; i < list.Count; i++)
                    {
                        meshes.Add(ToMesh(list[i].Node, i));
                        bl.Add(new Bld { Ring = list[i].Ring, H = list[i].H, Box = BBox.Of(list[i].Ring) });
                        fl.Add(Footprint(list[i].Ring, i));
                    }
                    return (Concat(meshes), Concat(fl), bl);
                });
                _bldMesh = bm; _foot = foot; _blds = blds; _hidden = new bool[blds.Count]; _sceneData = data; _sceneHidden = data?.HiddenVersion ?? 0;
                BuildGrid();
            }
            _users = BuildUsers(copy, out var uc, out var up); UserCount = uc; _userPts = up;
            _proj = pm; _samples = samples; _projSig = sig;
        }
        finally { _building = false; }
        InvalidateVisual();
        if (Signature(_ed.Project) != _projSig) _ = Rebuild();
    }

    static readonly (double x, double y, double z) Sun = Norm(-0.45, -0.55, 0.75);
    static (double, double, double) Norm(double x, double y, double z) { var l = Math.Sqrt(x * x + y * y + z * z); return (x / l, y / l, z / l); }

    static SKColor Shade(SKColor c, double nx, double ny, double nz)
    {
        double d = Math.Max(0, nx * Sun.x + ny * Sun.y + nz * Sun.z);
        double k = 0.58 + 0.42 * d;
        return new SKColor((byte)Math.Min(255, c.Red * k), (byte)Math.Min(255, c.Green * k), (byte)Math.Min(255, c.Blue * k));
    }

    /// <summary>
    /// Ogni edificio ha una sfumatura sua: luminosità ±9 % e una leggera dominante calda o fredda, sempre la stessa
    /// per lo stesso edificio, così edifici vicini dello stesso colore si distinguono.
    /// </summary>
    static SKColor Tint(SKColor c, int building)
    {
        if (building < 0) return c;
        uint h = (uint)building * 2654435761u; h ^= h >> 15; h *= 2246822519u; h ^= h >> 13;
        double r1 = (h & 0xFF) / 255.0, r2 = ((h >> 8) & 0xFF) / 255.0;
        double k = 0.91 + 0.18 * r1;          // più chiaro o più scuro
        double w = (r2 - 0.5) * 0.10;         // più caldo (+) o più freddo (−)
        byte B(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
        return new SKColor(B(c.Red * k * (1 + w)), B(c.Green * k), B(c.Blue * k * (1 - w)));
    }

    /// <summary>Dalla scena glTF (Y in alto, −Z = Nord) ai triangoli della vista.</summary>
    static Mesh ToMesh(Export3D.Node root, int building)
    {
        var P = new List<float>(); var C = new List<SKColor>(); var N = new List<float>(); var T = new List<bool>(); var B = new List<int>();
        var Z = new List<float>(); var A = new List<float>(); var Tx = new List<float>(); var CT = new List<SKColor>();
        void Walk(Export3D.Node n, float inherited)
        {
            // superficie in pianta dell'oggetto (un elemento del progetto): gli oggetti più piccoli si disegnano sopra i più grandi
            double area = 0;
            foreach (var part in n.Parts.Values)
                for (int t = 0; t + 2 < part.Idx.Count; t += 3)
                {
                    int i0 = 3 * (int)part.Idx[t], i1 = 3 * (int)part.Idx[t + 1], i2 = 3 * (int)part.Idx[t + 2];
                    double ax = part.Pos[i1] - part.Pos[i0], az = part.Pos[i1 + 2] - part.Pos[i0 + 2];
                    double bx = part.Pos[i2] - part.Pos[i0], bz = part.Pos[i2 + 2] - part.Pos[i0 + 2];
                    area += Math.Abs(ax * bz - az * bx) / 2;
                }
            float own = area > 0.01 ? (float)area : inherited;
            foreach (var (mat, part) in n.Parts)
            {
                if (mat.AlphaMask) continue;
                if (mat.TexKey != null && Atlas.Tile(mat.TexKey) is { } tile)
                {
                    FacadeTris(part, tile, SKColor.Parse(mat.Hex), building, P, C, N, T, B, Z, A, Tx, CT, own);
                    continue;
                }
                var col = Tint(SKColor.Parse(mat.Hex), building);
                var pos = part.Pos; var nrm = part.Nrm; var idx = part.Idx;
                for (int t = 0; t + 2 < idx.Count; t += 3)
                {
                    double nx = 0, ny = 0, nz = 0, zmax = double.MinValue;
                    for (int k = 0; k < 3; k++)
                    {
                        int v = (int)idx[t + k];
                        float x = pos[3 * v], z = pos[3 * v + 1], y = -pos[3 * v + 2];
                        P.Add(x); P.Add(y); P.Add(z);
                        nx += nrm[3 * v]; nz += nrm[3 * v + 1]; ny -= nrm[3 * v + 2];
                        zmax = Math.Max(zmax, z);
                    }
                    var (ux, uy, uz) = Norm(nx, ny, nz + 1e-12);
                    N.Add((float)ux); N.Add((float)uy); N.Add((float)uz);
                    C.Add(Shade(col, ux, uy, uz));
                    T.Add(zmax > 0.4);
                    B.Add(building);
                    Z.Add((float)zmax); A.Add(own);
                    Tx.AddRange(WhiteT(1));
                    CT.Add(C[^1]);
                }
            }
            foreach (var c in n.Children) Walk(c, own);
        }
        Walk(root, 1e9f);
        return new Mesh { P = P.ToArray(), C = C.ToArray(), N = N.ToArray(), Tall = T.ToArray(), B = B.ToArray(), Z = Z.ToArray(), A = A.ToArray(),
                          T = Tx.ToArray(), CT = CT.ToArray() };
    }

    static IEnumerable<float> WhiteT(int tris)
    {
        for (int i = 0; i < tris; i++) { yield return Atlas.W0.X; yield return Atlas.W0.Y; yield return Atlas.W1.X; yield return Atlas.W1.Y; yield return Atlas.W2.X; yield return Atlas.W2.Y; }
    }

    /// <summary>
    /// Pareti con la texture della facciata: ogni triangolo viene tagliato sulle righe intere delle coordinate UV
    /// (un piano per una campata), così ogni pezzo usa una sola casella dell'atlante, senza ripetizioni.
    /// </summary>
    static void FacadeTris(Export3D.MeshPart part, SKRect tile, SKColor plaster, int building, List<float> P, List<SKColor> C, List<float> N, List<bool> T,
        List<int> B, List<float> Z, List<float> A, List<float> Tx, List<SKColor> CT, float own)
    {
        var plainCol = Tint(plaster, building);
        var white = Tint(SKColors.White, building);
        var pos = part.Pos; var nrm = part.Nrm; var uv = part.Tex; var idx = part.Idx;
        for (int t = 0; t + 2 < idx.Count; t += 3)
        {
            var v = new (double x, double y, double z, double u, double w)[3];
            double nx = 0, ny = 0, nz = 0;
            for (int k = 0; k < 3; k++)
            {
                int q = (int)idx[t + k];
                v[k] = (pos[3 * q], -pos[3 * q + 2], pos[3 * q + 1], uv[2 * q], uv[2 * q + 1]);
                nx += nrm[3 * q]; nz += nrm[3 * q + 1]; ny -= nrm[3 * q + 2];
            }
            var (ux, uy, uz) = Norm(nx, ny, nz + 1e-12);
            var col = Shade(plainCol, ux, uy, uz); var colT = Shade(white, ux, uy, uz);
            double u0 = v.Min(a => a.u), u1 = v.Max(a => a.u), w0 = v.Min(a => a.w), w1 = v.Max(a => a.w);
            for (int i = (int)Math.Floor(u0 + 1e-6); i < u1 - 1e-6; i++)
                for (int j = (int)Math.Floor(w0 + 1e-6); j < w1 - 1e-6; j++)
                {
                    var poly = v.ToList();
                    // taglio sulla casella [i, i+1] × [j, j+1]
                    poly = Clip(poly, a => a.u - i); poly = Clip(poly, a => i + 1 - a.u);
                    poly = Clip(poly, a => a.w - j); poly = Clip(poly, a => j + 1 - a.w);
                    if (poly.Count < 3) continue;
                    SKPoint Map((double x, double y, double z, double u, double w) a) => new(
                        (float)(tile.Left + Math.Clamp(a.u - i, 0, 1) * tile.Width), (float)(tile.Top + Math.Clamp(a.w - j, 0, 1) * tile.Height));
                    for (int k = 1; k + 1 < poly.Count; k++)
                    {
                        var tri = new[] { poly[0], poly[k], poly[k + 1] };
                        double zmax = tri.Max(a => a.z);
                        foreach (var a in tri) { P.Add((float)a.x); P.Add((float)a.y); P.Add((float)a.z); var m = Map(a); Tx.Add(m.X); Tx.Add(m.Y); }
                        N.Add((float)ux); N.Add((float)uy); N.Add((float)uz);
                        C.Add(col); CT.Add(colT);
                        T.Add(zmax > 0.4); B.Add(building); Z.Add((float)zmax); A.Add(own);
                    }
                }
        }
    }

    /// <summary>Sutherland–Hodgman su un semipiano: tiene i punti con f ≥ 0.</summary>
    static List<(double x, double y, double z, double u, double w)> Clip(List<(double x, double y, double z, double u, double w)> poly, Func<(double x, double y, double z, double u, double w), double> f)
    {
        var res = new List<(double x, double y, double z, double u, double w)>(poly.Count + 2);
        for (int k = 0; k < poly.Count; k++)
        {
            var a = poly[k]; var b = poly[(k + 1) % poly.Count];
            double fa = f(a), fb = f(b);
            if (fa >= 0) res.Add(a);
            if ((fa >= 0) != (fb >= 0))
            {
                double s = fa / (fa - fb);
                res.Add((a.x + (b.x - a.x) * s, a.y + (b.y - a.y) * s, a.z + (b.z - a.z) * s, a.u + (b.u - a.u) * s, a.w + (b.w - a.w) * s));
            }
        }
        return res;
    }

    /// <summary>
    /// Atlante delle facciate: le texture dei piani (una campata per un piano) e dei piani terra (due campate) generate
    /// dal programma, ridotte e messe in un'unica immagine, più un quadratino bianco per i triangoli senza texture.
    /// </summary>
    static class Atlas
    {
        const int Pw = 128, Gw = 256, Th = 128, Pad = 2, Nv = Export3D.FacadeVariants;
        public static readonly SKPoint White = new(Nv * (Pw + Pad) + 8, 8);
        // tre punti distinti nel quadratino bianco: con coordinate tutte uguali Skia scarterebbe il triangolo
        public static readonly SKPoint W0 = new(Nv * (Pw + Pad) + 3, 3), W1 = new(Nv * (Pw + Pad) + 13, 3), W2 = new(Nv * (Pw + Pad) + 8, 13);
        static readonly Dictionary<string, SKRect> Tiles = new();
        static SKImage? _img;
        static readonly object Lock = new();

        public static SKImage? Image { get { Ensure(); return _img; } }

        public static SKRect? Tile(string key)
        {
            if (!key.StartsWith("piano_") && !key.StartsWith("terra_")) return null;
            Ensure();
            return Tiles.TryGetValue(key, out var r) ? r : null;
        }

        static void Ensure()
        {
            if (_img != null) return;
            lock (Lock)
            {
                if (_img != null) return;
                int W = Nv * (Gw + Pad), H = 2 * (Th + Pad);
                var px = new byte[W * H * 4];
                void Put(Tex t, int x0, int y0)
                {
                    for (int y = 0; y < t.H; y++)
                        Array.Copy(t.Px, y * t.W * 4, px, ((y0 + y) * W + x0) * 4, t.W * 4);
                }
                // le texture si generano in parallelo: sono parecchie
                var texs = new (Tex p, Tex g)[Nv];
                Parallel.For(0, Nv, k =>
                {
                    var p = Export3D.MakeTexture($"piano_{k}"); while (p.W > Pw) p = p.Half();
                    var g = Export3D.MakeTexture($"terra_{k}"); while (g.H > Th) g = g.Half();
                    texs[k] = (p, g);
                });
                for (int k = 0; k < Nv; k++)
                {
                    var (p, g) = texs[k];
                    int px0 = k * (Pw + Pad), gx0 = k * (Gw + Pad);
                    Put(p, px0, 0); Put(g, gx0, Th + Pad);
                    // mezzo pixel dentro il bordo, per non prendere il colore della casella accanto
                    Tiles[$"piano_{k}"] = new SKRect(px0 + 0.5f, 0.5f, px0 + p.W - 0.5f, p.H - 0.5f);
                    Tiles[$"terra_{k}"] = new SKRect(gx0 + 0.5f, Th + Pad + 0.5f, gx0 + g.W - 0.5f, Th + Pad + g.H - 0.5f);
                }
                for (int y = 0; y < 16; y++)
                    for (int x = 0; x < 16; x++) { int i = (y * W + Nv * (Pw + Pad) + x) * 4; px[i] = px[i + 1] = px[i + 2] = px[i + 3] = 255; }
                var info = new SKImageInfo(W, H, SKColorType.Rgba8888, SKAlphaType.Unpremul);
                var h = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
                try { _img = SKImage.FromPixelCopy(info, h.AddrOfPinnedObject(), W * 4); }
                finally { h.Free(); }
            }
        }
    }

    static readonly SKColor FootColor = new(0xD9, 0xD6, 0xCF);

    /// <summary>Impronta a terra dell'edificio nascosto.</summary>
    static Mesh Footprint(V2[] ring, int building)
    {
        var P = new List<float>();
        try
        {
            var gf = new NetTopologySuite.Geometries.GeometryFactory();
            var poly = gf.CreatePolygon(ring.Append(ring[0]).Select(q => new NetTopologySuite.Geometries.Coordinate(q.X, q.Y)).ToArray());
            var tris = NetTopologySuite.Triangulate.Polygon.PolygonTriangulator.Triangulate(poly);
            for (int i = 0; i < tris.NumGeometries; i++)
            {
                var c = tris.GetGeometryN(i).Coordinates;
                for (int k = 0; k < 3; k++) { P.Add((float)c[k].X); P.Add((float)c[k].Y); P.Add(0.02f); }
            }
        }
        catch { }
        int n = P.Count / 9;
        return new Mesh
        {
            P = P.ToArray(), C = Enumerable.Repeat(FootColor, n).ToArray(), N = Enumerable.Range(0, n).SelectMany(_ => new[] { 0f, 0f, 1f }).ToArray(),
            Tall = new bool[n], B = Enumerable.Repeat(building, n).ToArray(), Z = Enumerable.Repeat(0.02f, n).ToArray(), A = Enumerable.Repeat(1e9f, n).ToArray()
        };
    }

    static Mesh Concat(List<Mesh> ms) => new()
    {
        T = ms.All(m => m.T.Length == 0) ? Array.Empty<float>() : ms.SelectMany(m => m.T.Length > 0 ? m.T : WhiteT(m.Count)).ToArray(),
        CT = ms.SelectMany(m => m.CT.Length == m.Count ? m.CT : m.C).ToArray(),
        P = ms.SelectMany(m => m.P).ToArray(), C = ms.SelectMany(m => m.C).ToArray(), N = ms.SelectMany(m => m.N).ToArray(),
        Tall = ms.SelectMany(m => m.Tall).ToArray(), B = ms.SelectMany(m => m.B).ToArray(),
        Z = ms.SelectMany(m => m.Z).ToArray(), A = ms.SelectMany(m => m.A).ToArray()
    };

    /// <summary>Punti degli elementi disegnati da tenere in vista (contorni ogni 2 m e interno).</summary>
    static List<(double, double, double)> SamplesOf(Project p)
    {
        var res = new List<(double, double, double)>();
        var els = p.Shown.Where(e => e.Error == null && e.Polygon.Count >= 3).ToList();
        double per = els.Sum(e => PL.Length(e.Polygon) + V2.Dist(e.Polygon[^1], e.Polygon[0]));
        double step = Math.Max(2, per / 2500);
        foreach (var e in els)
        {
            double z = e.HasHeight ? e.Height + 0.05 : 0.1;
            var r = e.Polygon;
            for (int i = 0; i < r.Count; i++)
            {
                V2 a = r[i], b = r[(i + 1) % r.Count];
                int n = Math.Max(1, (int)(V2.Dist(a, b) / step));
                for (int k = 0; k < n; k++) { var q = a + (b - a) * (k / (double)n); res.Add((q.X, q.Y, z)); }
            }
        }
        return res;
    }

    // ── griglia degli edifici per il test di visibilità ──
    const double Cell = 8;
    Dictionary<(int, int), List<int>> _grid = new();
    double _hmax;
    void BuildGrid()
    {
        _grid = new();
        _hmax = _blds.Count > 0 ? _blds.Max(b => b.H) : 0;
        for (int i = 0; i < _blds.Count; i++)
        {
            var b = _blds[i].Box;
            for (int gx = (int)Math.Floor(b.MinX / Cell); gx <= (int)Math.Floor(b.MaxX / Cell); gx++)
                for (int gy = (int)Math.Floor(b.MinY / Cell); gy <= (int)Math.Floor(b.MaxY / Cell); gy++)
                {
                    if (!_grid.TryGetValue((gx, gy), out var l)) _grid[(gx, gy)] = l = new();
                    l.Add(i);
                }
        }
    }

    /// <summary>Il segmento dalla fotocamera al punto attraversa il volume dell'edificio?</summary>
    static bool Blocks(Bld b, double cx, double cy, double cz, double sx, double sy, double sz)
    {
        double dx = sx - cx, dy = sy - cy;
        var ts = new List<double> { 0, 1 };
        var r = b.Ring;
        for (int i = 0; i < r.Length; i++)
        {
            V2 a = r[i], c = r[(i + 1) % r.Length];
            double ex = c.X - a.X, ey = c.Y - a.Y;
            double den = dx * ey - dy * ex;
            if (Math.Abs(den) < 1e-12) continue;
            double t = ((a.X - cx) * ey - (a.Y - cy) * ex) / den;
            double u = ((a.X - cx) * dy - (a.Y - cy) * dx) / den;
            if (t > 0 && t < 1 && u >= 0 && u <= 1) ts.Add(t);
        }
        ts.Sort();
        for (int i = 0; i + 1 < ts.Count; i++)
        {
            double t0 = ts[i], t1 = ts[i + 1];
            if (t1 - t0 < 1e-9) continue;
            double tm = (t0 + t1) / 2;
            if (!PL.PointInRing(r, new V2(cx + dx * tm, cy + dy * tm))) continue;
            double z0 = cz + (sz - cz) * t0, z1 = cz + (sz - cz) * t1;
            if (Math.Min(z0, z1) < b.H) return true;
        }
        return false;
    }

    /// <summary>Il raggio dalla fotocamera al punto attraversa un edificio visibile (non nascosto)?</summary>
    bool RayBlocked(double cx, double cy, double cz, double sx, double sy, double sz)
    {
        if (_blds.Count == 0) return false;
        double hmax = _hmax;
        double t0 = cz > hmax && cz > sz ? Math.Clamp((cz - hmax) / (cz - sz), 0, 1) : 0;
        double ax = cx + (sx - cx) * t0, ay = cy + (sy - cy) * t0;
        double len = Math.Sqrt((sx - ax) * (sx - ax) + (sy - ay) * (sy - ay));
        int steps = Math.Max(1, (int)(len / (Cell * 0.5)));
        var seen = new HashSet<int>();
        for (int k = 0; k <= steps; k++)
        {
            double x = ax + (sx - ax) * k / steps, y = ay + (sy - ay) * k / steps;
            if (!_grid.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(y / Cell)), out var l)) continue;
            foreach (var bi in l)
            {
                if ((bi < _hidden.Length && _hidden[bi]) || !seen.Add(bi)) continue;
                if (Blocks(_blds[bi], cx, cy, cz, sx, sy, sz)) return true;
            }
        }
        return false;
    }

    void UpdateHidden(double cx, double cy, double cz)
    {
        if (_hidden.Length != _blds.Count) _hidden = new bool[_blds.Count];
        Array.Clear(_hidden);
        if (!AutoHide || _blds.Count == 0 || _samples.Count == 0) return;
        double hmax = _blds.Max(b => b.H);
        var seen = new HashSet<int>();
        foreach (var (sx, sy, sz) in _samples)
        {
            // solo il tratto del raggio sotto l'edificio più alto può essere coperto
            double t0 = cz > hmax && cz > sz ? Math.Clamp((cz - hmax) / (cz - sz), 0, 1) : 0;
            double ax = cx + (sx - cx) * t0, ay = cy + (sy - cy) * t0;
            double len = Math.Sqrt((sx - ax) * (sx - ax) + (sy - ay) * (sy - ay));
            int steps = Math.Max(1, (int)(len / (Cell * 0.5)));
            seen.Clear();
            for (int k = 0; k <= steps; k++)
            {
                double x = ax + (sx - ax) * k / steps, y = ay + (sy - ay) * k / steps;
                if (!_grid.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(y / Cell)), out var l)) continue;
                foreach (var bi in l)
                {
                    if (_hidden[bi] || !seen.Add(bi)) continue;
                    if (Blocks(_blds[bi], cx, cy, cz, sx, sy, sz)) _hidden[bi] = true;
                }
            }
        }
    }

    // ───────────── disegno ─────────────

    (double x, double y, double z) Eye()
    {
        double yr = Yaw * Math.PI / 180, pr = Pitch * Math.PI / 180;
        double fx = Math.Cos(pr) * Math.Sin(yr), fy = Math.Cos(pr) * Math.Cos(yr), fz = -Math.Sin(pr);
        return (Tx - fx * Dist, Ty - fy * Dist, -fz * Dist);
    }

    public double LastMs, LastHideMs;

    /// <summary>
    /// Scena e inquadratura per l'immagine fotorealistica: la stessa della vista (edifici nascosti esclusi, facciate e
    /// persone e veicoli come sono accesi), con i materiali e le texture dell'esportazione 3D.
    /// </summary>
    /// <summary>Dati per l'esportazione per Blender: copia del progetto, edifici nascosti, facciate, persone e veicoli, inquadratura.</summary>
    public (Project copy, bool[] hidden, bool facades, bool users, BlenderExport.Camera cam)? BlenderSetup(int width)
    {
        if (_ed?.Data is not { } data) return null;
        var copy = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("blender.ciclo", _ed.Project, data)), data.Origin);
        copy.Regenerate();
        var eye = Eye();
        double yr = Yaw * Math.PI / 180, pr = Pitch * Math.PI / 180;
        double asp = Bounds.Width / Math.Max(1, Bounds.Height);
        int h = Math.Max(16, (int)Math.Round(width / Math.Clamp(asp, 0.3, 4)));
        var cam = new BlenderExport.Camera(eye.x, eye.y, eye.z, Math.Cos(pr) * Math.Sin(yr), Math.Cos(pr) * Math.Cos(yr), -Math.Sin(pr), Fov, width, h);
        return (copy, (bool[])_hidden.Clone(), _texOn, _showUsers, cam);
    }

    public (Func<CicloDraft.IO.PhotoReal> build, Action<CicloDraft.IO.PhotoReal, int, int> camera)? PhotoSetup()
    {
        if (_ed?.Data is not { } data) return null;
        var copy = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("foto.ciclo", _ed.Project, data)), data.Origin);
        copy.Regenerate();
        var hidden = (bool[])_hidden.Clone();
        bool tex = _texOn, users = _showUsers;
        var eye = Eye();
        double yr = Yaw * Math.PI / 180, pr = Pitch * Math.PI / 180;
        var f = new System.Numerics.Vector3((float)(Math.Cos(pr) * Math.Sin(yr)), (float)(Math.Cos(pr) * Math.Cos(yr)), (float)-Math.Sin(pr));
        var r = new System.Numerics.Vector3((float)Math.Cos(yr), (float)-Math.Sin(yr), 0);
        var u = System.Numerics.Vector3.Cross(r, f);
        var e = new System.Numerics.Vector3((float)eye.x, (float)eye.y, (float)eye.z);
        CicloDraft.IO.PhotoReal Build()
        {
            var pr2 = new CicloDraft.IO.PhotoReal();
            var mats = new Dictionary<Export3D.Mat, int>();
            var texs = new Dictionary<string, Tex>();
            int MatOf(Export3D.Mat m)
            {
                if (mats.TryGetValue(m, out var id)) return id;
                var c = Avalonia.Media.Color.Parse(m.Hex);
                bool facade = m.TexKey != null && (m.TexKey.StartsWith("piano_") || m.TexKey.StartsWith("terra_"));
                bool useTex = m.TexKey != null && (tex || !facade);
                Tex? t = null;
                if (useTex && !texs.TryGetValue(m.TexKey!, out t)) texs[m.TexKey!] = t = Export3D.MakeTexture(m.TexKey!);
                var mm = new CicloDraft.IO.PhotoReal.Material
                {
                    Albedo = useTex ? System.Numerics.Vector3.One : CicloDraft.IO.PhotoReal.Lin(c.R, c.G, c.B),
                    Tex = t, AlphaMask = m.AlphaMask,
                    Spec = m.Rough < 0.3 ? 0.5f : m.Metal > 0.5 ? 0.15f : 0
                };
                return mats[m] = pr2.AddMaterial(mm);
            }
            void Node(Export3D.Node n)
            {
                foreach (var (m, p) in n.Parts)
                {
                    int id = MatOf(m);
                    for (int k = 0; k + 2 < p.Idx.Count; k += 3)
                    {
                        System.Numerics.Vector3 P(int v) => new(p.Pos[3 * v], -p.Pos[3 * v + 2], p.Pos[3 * v + 1]);   // da glTF a (Est, Nord, quota)
                        System.Numerics.Vector2 T(int v) => p.Tex.Count >= 2 * (v + 1) ? new(p.Tex[2 * v], p.Tex[2 * v + 1]) : default;
                        int a = (int)p.Idx[k], b = (int)p.Idx[k + 1], c = (int)p.Idx[k + 2];
                        pr2.AddTriangle(P(a), P(b), P(c), T(a), T(b), T(c), id);
                    }
                }
                foreach (var ch in n.Children) Node(ch);
            }
            var o = new Export3DOptions { Textures = true, Ground = true, BikeSymbols = true, Sun = false, Trees = true, StreetLights = true, Buildings = false };
            Node(Export3D.BuildScene(copy, data, o, out _, out _, out _));
            var list = Export3D.BuildingNodes(data, new Export3DOptions { Textures = tex, DefaultBuildingHeight = o.DefaultBuildingHeight });
            for (int i = 0; i < list.Count; i++) if (i >= hidden.Length || !hidden[i]) Node(list[i].Node);
            if (users)
            {
                var (P, C) = UsersForVr(copy);
                int um = pr2.AddMaterial(new CicloDraft.IO.PhotoReal.Material());
                for (int t = 0; t < C.Length; t++)
                {
                    // il colore della vista è già ombreggiato: si schiarisce un po' per usarlo come colore della superficie
                    uint cc = C[t];
                    byte Up(uint ch) => (byte)Math.Min(255, (int)(ch * 1.15));
                    uint col = Up(cc & 255) | (uint)Up((cc >> 8) & 255) << 8 | (uint)Up((cc >> 16) & 255) << 16 | 0xFF000000u;
                    System.Numerics.Vector3 V(int k) => new(P[9 * t + 3 * k], P[9 * t + 3 * k + 1], P[9 * t + 3 * k + 2]);
                    pr2.AddTriangle(V(0), V(1), V(2), default, default, default, um, col);
                }
            }
            pr2.Build();
            return pr2;
        }
        void Cam(CicloDraft.IO.PhotoReal p, int w, int h) => p.SetCamera(e, f, r, u, Fov, w, h);
        return (Build, Cam);
    }
    public override void Render(DrawingContext ctx)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = new Rect(Bounds.Size);
        ctx.FillRectangle(new SolidColorBrush(Color.Parse("#FFE9E7E1")), r);
        if (Bounds.Width < 10 || Bounds.Height < 10) return;
        var eye = Eye();
        UpdateHidden(eye.x, eye.y, eye.z);
        double th = sw.Elapsed.TotalMilliseconds;
        var fr = Frame(eye);
        LastMs = sw.Elapsed.TotalMilliseconds; LastHideMs = th;
        ctx.Custom(new DrawOp(r, fr));
    }

    record FrameData(SKPoint[] Pos, SKColor[] Col, float HorizonY, int Tris, SKPoint[]? Tex);

    FrameData Frame((double x, double y, double z) eye)
    {
        double W = Bounds.Width, H = Bounds.Height;
        double yr = Yaw * Math.PI / 180, pr = Pitch * Math.PI / 180;
        double fx = Math.Cos(pr) * Math.Sin(yr), fy = Math.Cos(pr) * Math.Cos(yr), fz = -Math.Sin(pr);
        double rx = Math.Cos(yr), ry = -Math.Sin(yr), rz = 0;
        double ux = ry * fz - rz * fy, uy = rz * fx - rx * fz, uz = rx * fy - ry * fx;
        double F = H / 2 / Math.Tan(Fov * Math.PI / 360);
        const double Near = 0.5;
        double far = Math.Max(400, Dist * 8);

        var low = new List<(float key, SKPoint a, SKPoint b, SKPoint c, SKColor col, int z, float area, SKPoint ta, SKPoint tb, SKPoint tc)>();
        var tall = new List<(float key, SKPoint a, SKPoint b, SKPoint c, SKColor col, int z, float area, SKPoint ta, SKPoint tb, SKPoint tc)>();
        var cxs = new double[3]; var cys = new double[3]; var czs = new double[3];

        void Add(Mesh m, bool foot, bool[]? figVis = null, List<(float key, SKPoint a, SKPoint b, SKPoint c, SKColor col, int z, float area, SKPoint ta, SKPoint tb, SKPoint tc)>? target = null)
        {
            for (int t = 0; t < m.Count; t++)
            {
                if (figVis != null && !figVis[m.G[t]]) continue;
                int bi = m.B[t];
                if (bi >= 0 && bi < _hidden.Length && _hidden[bi] != foot) continue;
                int o = 9 * t;
                // faccia rivolta altrove: non si vede
                double nx = m.N[3 * t], ny = m.N[3 * t + 1], nz = m.N[3 * t + 2];
                if (!foot && nx * (eye.x - m.P[o]) + ny * (eye.y - m.P[o + 1]) + nz * (eye.z - m.P[o + 2]) < 0) continue;
                bool behind = false, allBehind = true;
                double key = 0;
                for (int k = 0; k < 3; k++)
                {
                    double dx = m.P[o + 3 * k] - eye.x, dy = m.P[o + 3 * k + 1] - eye.y, dz = m.P[o + 3 * k + 2] - eye.z;
                    cxs[k] = dx * rx + dy * ry + dz * rz; cys[k] = dx * ux + dy * uy + dz * uz; czs[k] = dx * fx + dy * fy + dz * fz;
                    if (czs[k] < Near) behind = true; else allBehind = false;
                    key += czs[k];
                }
                if (allBehind || key / 3 > far) continue;
                var col = m.C[t];
                int zmm = (int)Math.Round(m.Z[t] * 1000); float ar = m.A[t];
                var list = target ?? (m.Tall[t] ? tall : low);
                bool tex = m.T.Length > 0 && _texOn;
                SKPoint T0 = tex ? new(m.T[6 * t], m.T[6 * t + 1]) : Atlas.W0, T1 = tex ? new(m.T[6 * t + 2], m.T[6 * t + 3]) : Atlas.W1, T2 = tex ? new(m.T[6 * t + 4], m.T[6 * t + 5]) : Atlas.W2;
                if (tex && !(T0 == Atlas.W0 && T1 == Atlas.W1)) col = m.CT[t];
                SKPoint S(double x, double y, double z) => new((float)(W / 2 + F * x / z), (float)(H / 2 - F * y / z));
                if (!behind)
                {
                    var a = S(cxs[0], cys[0], czs[0]); var b = S(cxs[1], cys[1], czs[1]); var c = S(cxs[2], cys[2], czs[2]);
                    if (Math.Max(a.X, Math.Max(b.X, c.X)) < 0 || Math.Min(a.X, Math.Min(b.X, c.X)) > W ||
                        Math.Max(a.Y, Math.Max(b.Y, c.Y)) < 0 || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > H) continue;
                    list.Add(((float)key, a, b, c, col, zmm, ar, T0, T1, T2));
                    continue;
                }
                // taglio sul piano vicino (Sutherland–Hodgman), poi a ventaglio
                var poly = new List<(double x, double y, double z, SKPoint t)>(4);
                var tv = new[] { T0, T1, T2 };
                for (int k = 0; k < 3; k++)
                {
                    int j = (k + 1) % 3;
                    bool inK = czs[k] >= Near, inJ = czs[j] >= Near;
                    if (inK) poly.Add((cxs[k], cys[k], czs[k], tv[k]));
                    if (inK != inJ)
                    {
                        double s = (Near - czs[k]) / (czs[j] - czs[k]);
                        poly.Add((cxs[k] + (cxs[j] - cxs[k]) * s, cys[k] + (cys[j] - cys[k]) * s, Near,
                            new SKPoint((float)(tv[k].X + (tv[j].X - tv[k].X) * s), (float)(tv[k].Y + (tv[j].Y - tv[k].Y) * s))));
                    }
                }
                for (int k = 1; k + 1 < poly.Count; k++)
                    list.Add(((float)key, S(poly[0].x, poly[0].y, poly[0].z), S(poly[k].x, poly[k].y, poly[k].z), S(poly[k + 1].x, poly[k + 1].y, poly[k + 1].z), col, zmm, ar,
                        poly[0].t, poly[k].t, poly[k + 1].t));
            }
        }
        Add(_foot, true);
        Add(_proj, false);
        // persone e veicoli: si disegnano dopo gli edifici, ma solo quelli non coperti da un edificio visibile.
        // (Con l'ordinamento «dal fondo» un muro grande, il cui centro è più vicino, finirebbe sopra chi gli sta davanti.)
        var users = new List<(float key, SKPoint a, SKPoint b, SKPoint c, SKColor col, int z, float area, SKPoint ta, SKPoint tb, SKPoint tc)>();
        if (_showUsers && _userPts.Count > 0)
        {
            var vis = new bool[_userPts.Count];
            for (int g = 0; g < vis.Length; g++)
            {
                var (ux0, uy0, uz0, uh) = _userPts[g];
                vis[g] = !RayBlocked(eye.x, eye.y, eye.z, ux0, uy0, uz0 + Math.Min(0.4, uh * 0.3)) || !RayBlocked(eye.x, eye.y, eye.z, ux0, uy0, uz0 + uh * 0.9);
            }
            Add(_users, false, vis, users);
        }
        Add(_bldMesh, false);

        // prima le superfici a terra, dal basso verso l'alto (a parità di quota gli elementi più piccoli sopra i più grandi,
        // come nella mappa 2D: corsia ciclabile e parcheggi sopra la carreggiata); poi ciò che sporge, dal più lontano al più vicino
        low.Sort((p, q) => p.z != q.z ? p.z.CompareTo(q.z) : p.area != q.area ? q.area.CompareTo(p.area) : q.key.CompareTo(p.key));
        tall.Sort((p, q) => q.key.CompareTo(p.key));
        users.Sort((p, q) => q.key.CompareTo(p.key));
        tall.AddRange(users);
        int n = low.Count + tall.Count;
        var pos = new SKPoint[n * 3]; var cols = new SKColor[n * 3]; var texs = new SKPoint[n * 3];
        int i = 0;
        foreach (var tr in low.Concat(tall))
        {
            pos[i] = tr.a; pos[i + 1] = tr.b; pos[i + 2] = tr.c;
            cols[i] = cols[i + 1] = cols[i + 2] = tr.col;
            texs[i] = tr.ta; texs[i + 1] = tr.tb; texs[i + 2] = tr.tc;
            i += 3;
        }
        float horizon = (float)(H / 2 - F * Math.Tan(pr));
        return new FrameData(pos, cols, horizon, n, _texOn ? texs : null);
    }

    sealed class DrawOp : ICustomDrawOperation
    {
        readonly FrameData _f;
        public DrawOp(Rect b, FrameData f) { Bounds = b; _f = f; }
        public Rect Bounds { get; }
        public void Dispose() { }
        public bool Equals(ICustomDrawOperation? other) => false;
        public bool HitTest(Point p) => Bounds.Contains(p);
        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } lf) return;
            using var lease = lf.Lease();
            var cv = lease.SkCanvas;
            float w = (float)Bounds.Width, h = (float)Bounds.Height;
            // cielo sopra l'orizzonte, terreno chiaro sotto
            float hy = Math.Clamp(_f.HorizonY, -1, h + 1);
            using (var sky = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, Math.Max(1, hy)), new[] { new SKColor(0xB9, 0xD3, 0xEA), new SKColor(0xE8, 0xEF, 0xF4) }, SKShaderTileMode.Clamp) })
                if (hy > 0) cv.DrawRect(0, 0, w, hy, sky);
            using (var ground = new SKPaint { Color = new SKColor(0xE9, 0xE7, 0xE1) })
                if (hy < h) cv.DrawRect(0, Math.Max(0, hy), w, h - Math.Max(0, hy), ground);
            if (_f.Tris == 0) return;
            using var verts = SKVertices.CreateCopy(SKVertexMode.Triangles, _f.Pos, _f.Tex, _f.Col);
            using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true };
            if (_f.Tex != null && Atlas.Image is { } img)
            {
                // facciate: il colore del triangolo (luce e sfumatura dell'edificio) moltiplica la texture; gli altri triangoli
                // puntano a un quadratino bianco dell'atlante e restano del loro colore
                using var sh = img.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.None));
                paint.Shader = sh;
                cv.DrawVertices(verts, SKBlendMode.Modulate, paint);
            }
            else cv.DrawVertices(verts, SKBlendMode.Dst, paint);
        }
    }

    // ───────────── mouse ─────────────

    Point? _last; bool _orbit;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var pp = e.GetCurrentPoint(this);
        _orbit = pp.Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        _last = pp.Position;
        e.Pointer.Capture(this);
        Focus();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_last is not { } l) return;
        var p = e.GetPosition(this);
        double dx = p.X - l.X, dy = p.Y - l.Y;
        _last = p;
        if (_orbit)
        {
            Yaw = (Yaw - dx * 0.35) % 360;
            Pitch = Math.Clamp(Pitch + dy * 0.25, 4, 89);
        }
        else
        {
            double m = Dist * 2 * Math.Tan(Fov * Math.PI / 360) / Math.Max(1, Bounds.Height);
            double yr = Yaw * Math.PI / 180;
            double rx = Math.Cos(yr), ry = -Math.Sin(yr), fx = Math.Sin(yr), fy = Math.Cos(yr);
            double k = 1 / Math.Max(0.25, Math.Sin(Pitch * Math.PI / 180));
            Tx += (-dx * rx + dy * fx * k) * m;
            Ty += (-dx * ry + dy * fy * k) * m;
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _last = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Dist = Math.Clamp(Dist * Math.Pow(0.87, e.Delta.Y), 4, 4000);
        InvalidateVisual();
        e.Handled = true;
    }
}
