using System.Numerics;
using System.Runtime.CompilerServices;

namespace CicloDraft.IO;

/// <summary>
/// Immagine fotorealistica della vista 3D: un piccolo motore a raggi (path tracing) sulla stessa scena dell'esportazione 3D.
/// Luce del sole con ombre morbide, luce del cielo e un rimbalzo della luce tra le superfici (le strade schiariscono le
/// facciate, gli angoli si scuriscono), texture dei materiali, foschia in lontananza, anti-aliasing e resa «da pellicola»
/// (tone mapping ACES). La luce indiretta è ripulita dal rumore con un filtro che rispetta i contorni (à-trous).
/// Coordinate: X = Est, Y = Nord, Z = quota.
/// </summary>
public sealed class PhotoReal
{
    // ───────── scena ─────────
    public sealed class Material
    {
        public Vector3 Albedo = Vector3.One;   // lineare
        public Tex? Tex;
        public bool AlphaMask;
        public float Spec;                      // riflesso del cielo (vetri, vernici): 0 = opaco
    }

    readonly List<Material> _mats = new();
    readonly List<float> _v = new();     // 9 per triangolo
    readonly List<float> _uv = new();    // 6 per triangolo
    readonly List<int> _m = new();       // materiale
    readonly List<uint> _col = new();    // colore proprio (persone e veicoli), 0 = quello del materiale

    public int Triangles => TM.Length > 0 ? TM.Length : _m.Count;

    public int AddMaterial(Material m) { _mats.Add(m); return _mats.Count - 1; }

    public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector2 ta, Vector2 tb, Vector2 tc, int mat, uint col = 0)
    {
        _v.Add(a.X); _v.Add(a.Y); _v.Add(a.Z); _v.Add(b.X); _v.Add(b.Y); _v.Add(b.Z); _v.Add(c.X); _v.Add(c.Y); _v.Add(c.Z);
        _uv.Add(ta.X); _uv.Add(ta.Y); _uv.Add(tb.X); _uv.Add(tb.Y); _uv.Add(tc.X); _uv.Add(tc.Y);
        _m.Add(mat); _col.Add(col);
    }

    // ───────── BVH ─────────
    float[] V = Array.Empty<float>(), UV = Array.Empty<float>();
    int[] TM = Array.Empty<int>(); uint[] TC = Array.Empty<uint>();
    Material[] Mats = Array.Empty<Material>();
    float[] _bmin = Array.Empty<float>(), _bmax = Array.Empty<float>();
    int[] _left = Array.Empty<int>(), _first = Array.Empty<int>(), _count = Array.Empty<int>();
    int _nodes;

    public void Build()
    {
        int n = _m.Count;
        var src = _v.ToArray(); var suv = _uv.ToArray(); var sm = _m.ToArray(); var sc = _col.ToArray();
        var idx = new int[n];
        var cen = new float[n * 3]; var lo = new float[n * 3]; var hi = new float[n * 3];
        for (int i = 0; i < n; i++)
        {
            idx[i] = i;
            for (int k = 0; k < 3; k++)
            {
                float a = src[9 * i + k], b = src[9 * i + 3 + k], c = src[9 * i + 6 + k];
                lo[3 * i + k] = MathF.Min(a, MathF.Min(b, c)); hi[3 * i + k] = MathF.Max(a, MathF.Max(b, c));
                cen[3 * i + k] = (lo[3 * i + k] + hi[3 * i + k]) * 0.5f;
            }
        }
        int cap = Math.Max(1, 2 * n);
        _bmin = new float[cap * 3]; _bmax = new float[cap * 3]; _left = new int[cap]; _first = new int[cap]; _count = new int[cap];
        _nodes = 1;
        var stack = new Stack<(int node, int first, int count)>();
        stack.Push((0, 0, n));
        const int Bins = 12;
        var binCnt = new int[Bins]; var binLo = new float[Bins * 3]; var binHi = new float[Bins * 3];
        var rArea = new float[Bins]; var rCnt = new int[Bins];
        while (stack.Count > 0)
        {
            var (nd, f, c) = stack.Pop();
            float x0 = float.MaxValue, y0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue, z1 = float.MinValue;
            float cx0 = float.MaxValue, cy0 = float.MaxValue, cz0 = float.MaxValue, cx1 = float.MinValue, cy1 = float.MinValue, cz1 = float.MinValue;
            for (int i = f; i < f + c; i++)
            {
                int t = idx[i];
                x0 = MathF.Min(x0, lo[3 * t]); y0 = MathF.Min(y0, lo[3 * t + 1]); z0 = MathF.Min(z0, lo[3 * t + 2]);
                x1 = MathF.Max(x1, hi[3 * t]); y1 = MathF.Max(y1, hi[3 * t + 1]); z1 = MathF.Max(z1, hi[3 * t + 2]);
                cx0 = MathF.Min(cx0, cen[3 * t]); cy0 = MathF.Min(cy0, cen[3 * t + 1]); cz0 = MathF.Min(cz0, cen[3 * t + 2]);
                cx1 = MathF.Max(cx1, cen[3 * t]); cy1 = MathF.Max(cy1, cen[3 * t + 1]); cz1 = MathF.Max(cz1, cen[3 * t + 2]);
            }
            _bmin[3 * nd] = x0; _bmin[3 * nd + 1] = y0; _bmin[3 * nd + 2] = z0;
            _bmax[3 * nd] = x1; _bmax[3 * nd + 1] = y1; _bmax[3 * nd + 2] = z1;
            if (c <= 4) { _left[nd] = -1; _first[nd] = f; _count[nd] = c; continue; }
            // asse più lungo dei centri, divisione con il costo SAH a 12 contenitori
            float ex = cx1 - cx0, ey = cy1 - cy0, ez = cz1 - cz0;
            int axis = ex >= ey && ex >= ez ? 0 : ey >= ez ? 1 : 2;
            float cmin = axis == 0 ? cx0 : axis == 1 ? cy0 : cz0, ext = axis == 0 ? ex : axis == 1 ? ey : ez;
            int mid;
            if (ext < 1e-6f) mid = f + c / 2;
            else
            {
                Array.Clear(binCnt);
                for (int b = 0; b < Bins; b++) { binLo[3 * b] = binLo[3 * b + 1] = binLo[3 * b + 2] = float.MaxValue; binHi[3 * b] = binHi[3 * b + 1] = binHi[3 * b + 2] = float.MinValue; }
                float k = Bins / ext;
                for (int i = f; i < f + c; i++)
                {
                    int t = idx[i]; int b = Math.Min(Bins - 1, (int)((cen[3 * t + axis] - cmin) * k));
                    binCnt[b]++;
                    for (int q = 0; q < 3; q++) { binLo[3 * b + q] = MathF.Min(binLo[3 * b + q], lo[3 * t + q]); binHi[3 * b + q] = MathF.Max(binHi[3 * b + q], hi[3 * t + q]); }
                }
                // costi da destra
                float ax0 = float.MaxValue, ay0 = float.MaxValue, az0 = float.MaxValue, ax1 = float.MinValue, ay1 = float.MinValue, az1 = float.MinValue; int cnt = 0;
                for (int b = Bins - 1; b > 0; b--)
                {
                    if (binCnt[b] > 0)
                    {
                        ax0 = MathF.Min(ax0, binLo[3 * b]); ay0 = MathF.Min(ay0, binLo[3 * b + 1]); az0 = MathF.Min(az0, binLo[3 * b + 2]);
                        ax1 = MathF.Max(ax1, binHi[3 * b]); ay1 = MathF.Max(ay1, binHi[3 * b + 1]); az1 = MathF.Max(az1, binHi[3 * b + 2]);
                    }
                    cnt += binCnt[b]; rCnt[b] = cnt; rArea[b] = cnt > 0 ? Area(ax0, ay0, az0, ax1, ay1, az1) : 0;
                }
                float best = float.MaxValue; int split = -1; cnt = 0;
                ax0 = ay0 = az0 = float.MaxValue; ax1 = ay1 = az1 = float.MinValue;
                for (int b = 0; b < Bins - 1; b++)
                {
                    if (binCnt[b] > 0)
                    {
                        ax0 = MathF.Min(ax0, binLo[3 * b]); ay0 = MathF.Min(ay0, binLo[3 * b + 1]); az0 = MathF.Min(az0, binLo[3 * b + 2]);
                        ax1 = MathF.Max(ax1, binHi[3 * b]); ay1 = MathF.Max(ay1, binHi[3 * b + 1]); az1 = MathF.Max(az1, binHi[3 * b + 2]);
                    }
                    cnt += binCnt[b];
                    if (cnt == 0 || rCnt[b + 1] == 0) continue;
                    float cost = cnt * Area(ax0, ay0, az0, ax1, ay1, az1) + rCnt[b + 1] * rArea[b + 1];
                    if (cost < best) { best = cost; split = b; }
                }
                if (split < 0) mid = f + c / 2;
                else
                {
                    int i = f, j = f + c - 1;
                    while (i <= j)
                    {
                        int t = idx[i]; int b = Math.Min(Bins - 1, (int)((cen[3 * t + axis] - cmin) * k));
                        if (b <= split) i++; else { (idx[i], idx[j]) = (idx[j], idx[i]); j--; }
                    }
                    mid = i;
                    if (mid == f || mid == f + c) mid = f + c / 2;
                }
                if (mid == f + c / 2 && split < 0)
                    Array.Sort(idx, f, c, Comparer<int>.Create((a, b) => cen[3 * a + axis].CompareTo(cen[3 * b + axis])));
            }
            int l = _nodes; _nodes += 2;
            _left[nd] = l; _count[nd] = 0;
            stack.Push((l, f, mid - f));
            stack.Push((l + 1, mid, f + c - mid));
        }
        // triangoli nell'ordine delle foglie
        V = new float[n * 9]; UV = new float[n * 6]; TM = new int[n]; TC = new uint[n];
        for (int i = 0; i < n; i++)
        {
            int t = idx[i];
            Array.Copy(src, 9 * t, V, 9 * i, 9); Array.Copy(suv, 6 * t, UV, 6 * i, 6); TM[i] = sm[t]; TC[i] = sc[t];
        }
        Mats = _mats.ToArray();
        _v.Clear(); _uv.Clear(); _m.Clear(); _col.Clear();
    }

    static float Area(float x0, float y0, float z0, float x1, float y1, float z1)
    {
        float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        return dx * dy + dy * dz + dz * dx;
    }

    struct Hit { public float T, U, W; public int Tri; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool BoxHit(int nd, Vector3 o, Vector3 inv, float tmax, out float tnear)
    {
        float tx0 = (_bmin[3 * nd] - o.X) * inv.X, tx1 = (_bmax[3 * nd] - o.X) * inv.X;
        float ty0 = (_bmin[3 * nd + 1] - o.Y) * inv.Y, ty1 = (_bmax[3 * nd + 1] - o.Y) * inv.Y;
        float tz0 = (_bmin[3 * nd + 2] - o.Z) * inv.Z, tz1 = (_bmax[3 * nd + 2] - o.Z) * inv.Z;
        float tmin = MathF.Max(MathF.Max(MathF.Min(tx0, tx1), MathF.Min(ty0, ty1)), MathF.Max(MathF.Min(tz0, tz1), 0));
        float tm = MathF.Min(MathF.Min(MathF.Max(tx0, tx1), MathF.Max(ty0, ty1)), MathF.Min(MathF.Max(tz0, tz1), tmax));
        tnear = tmin;
        return tmin <= tm;
    }

    /// <param name="any">true = basta un ostacolo qualsiasi (raggio d'ombra)</param>
    bool Trace(Vector3 o, Vector3 d, float tmax, bool any, out Hit hit)
    {
        hit = new Hit { T = tmax, Tri = -1 };
        if (_nodes == 0) return false;
        var inv = new Vector3(1f / (MathF.Abs(d.X) < 1e-12f ? 1e-12f : d.X), 1f / (MathF.Abs(d.Y) < 1e-12f ? 1e-12f : d.Y), 1f / (MathF.Abs(d.Z) < 1e-12f ? 1e-12f : d.Z));
        Span<int> stack = stackalloc int[96];
        int sp = 0;
        if (!BoxHit(0, o, inv, hit.T, out _)) return false;
        stack[sp++] = 0;
        while (sp > 0)
        {
            int nd = stack[--sp];
            if (_left[nd] < 0)
            {
                int f = _first[nd], e = f + _count[nd];
                for (int t = f; t < e; t++)
                {
                    int b = 9 * t;
                    float e1x = V[b + 3] - V[b], e1y = V[b + 4] - V[b + 1], e1z = V[b + 5] - V[b + 2];
                    float e2x = V[b + 6] - V[b], e2y = V[b + 7] - V[b + 1], e2z = V[b + 8] - V[b + 2];
                    float px = d.Y * e2z - d.Z * e2y, py = d.Z * e2x - d.X * e2z, pz = d.X * e2y - d.Y * e2x;
                    float det = e1x * px + e1y * py + e1z * pz;
                    if (MathF.Abs(det) < 1e-12f) continue;
                    float id = 1f / det;
                    float sx = o.X - V[b], sy = o.Y - V[b + 1], sz = o.Z - V[b + 2];
                    float u = (sx * px + sy * py + sz * pz) * id;
                    if (u < 0 || u > 1) continue;
                    float qx = sy * e1z - sz * e1y, qy = sz * e1x - sx * e1z, qz = sx * e1y - sy * e1x;
                    float w = (d.X * qx + d.Y * qy + d.Z * qz) * id;
                    if (w < 0 || u + w > 1) continue;
                    float tt = (e2x * qx + e2y * qy + e2z * qz) * id;
                    if (tt <= 1e-4f || tt >= hit.T) continue;
                    var m = Mats[TM[t]];
                    if (m.AlphaMask && m.Tex != null && Alpha(t, u, w, m.Tex) < 128) continue;
                    hit.T = tt; hit.U = u; hit.W = w; hit.Tri = t;
                    if (any) return true;
                }
                continue;
            }
            int l = _left[nd];
            bool hl = BoxHit(l, o, inv, hit.T, out float tl), hr = BoxHit(l + 1, o, inv, hit.T, out float tr);
            if (hl && hr)
            {
                if (tl < tr) { stack[sp++] = l + 1; stack[sp++] = l; }
                else { stack[sp++] = l; stack[sp++] = l + 1; }
            }
            else if (hl) stack[sp++] = l;
            else if (hr) stack[sp++] = l + 1;
            if (sp > 94) sp = 94;   // non dovrebbe mai succedere
        }
        return hit.Tri >= 0;
    }

    byte Alpha(int t, float u, float w, Tex tex)
    {
        float s = UV[6 * t] * (1 - u - w) + UV[6 * t + 2] * u + UV[6 * t + 4] * w;
        float r = UV[6 * t + 1] * (1 - u - w) + UV[6 * t + 3] * u + UV[6 * t + 5] * w;
        return tex.A((int)MathF.Floor(s * tex.W), (int)MathF.Floor(r * tex.H));
    }

    static readonly float[] SrgbLut = Enumerable.Range(0, 256).Select(i => { double c = i / 255.0; return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4)); }).ToArray();
    public static Vector3 Lin(byte r, byte g, byte b) => new(SrgbLut[r], SrgbLut[g], SrgbLut[b]);

    Vector3 SampleTex(Tex tex, float s, float r)
    {
        float x = s * tex.W - 0.5f, y = r * tex.H - 0.5f;
        int x0 = (int)MathF.Floor(x), y0 = (int)MathF.Floor(y);
        float fx = x - x0, fy = y - y0;
        Vector3 P(int xx, int yy)
        {
            xx = ((xx % tex.W) + tex.W) % tex.W; yy = ((yy % tex.H) + tex.H) % tex.H;
            int i = (yy * tex.W + xx) * 4;
            return new Vector3(SrgbLut[tex.Px[i]], SrgbLut[tex.Px[i + 1]], SrgbLut[tex.Px[i + 2]]);
        }
        return Vector3.Lerp(Vector3.Lerp(P(x0, y0), P(x0 + 1, y0), fx), Vector3.Lerp(P(x0, y0 + 1), P(x0 + 1, y0 + 1), fx), fy);
    }

    (Vector3 albedo, Vector3 n, float spec) Surface(in Hit h, Vector3 d)
    {
        int t = h.Tri, b = 9 * t;
        var e1 = new Vector3(V[b + 3] - V[b], V[b + 4] - V[b + 1], V[b + 5] - V[b + 2]);
        var e2 = new Vector3(V[b + 6] - V[b], V[b + 7] - V[b + 1], V[b + 8] - V[b + 2]);
        var n = Vector3.Normalize(Vector3.Cross(e1, e2));
        if (Vector3.Dot(n, d) > 0) n = -n;
        var m = Mats[TM[t]];
        Vector3 a;
        if (TC[t] != 0) { uint c = TC[t]; a = Lin((byte)c, (byte)(c >> 8), (byte)(c >> 16)); }
        else
        {
            a = m.Albedo;
            if (m.Tex != null)
            {
                float u = h.U, w = h.W;
                float s = UV[6 * t] * (1 - u - w) + UV[6 * t + 2] * u + UV[6 * t + 4] * w;
                float r = UV[6 * t + 1] * (1 - u - w) + UV[6 * t + 3] * u + UV[6 * t + 5] * w;
                a *= SampleTex(m.Tex, s, r);
            }
        }
        return (a, n, m.Spec);
    }

    // ───────── cielo e sole ─────────
    public Vector3 SunDir = Vector3.Normalize(new Vector3(-0.45f, -0.55f, 0.75f));
    public Vector3 SunColor = new Vector3(1.0f, 0.92f, 0.80f) * 3.6f;
    static readonly Vector3 Zenith = new(0.16f, 0.32f, 0.70f), Horizon = new(0.58f, 0.68f, 0.82f), GroundCol = new(0.18f, 0.17f, 0.15f);

    Vector3 Sky(Vector3 d, bool showSun)
    {
        float z = d.Z;
        Vector3 c;
        if (z < 0) c = Vector3.Lerp(Horizon * 0.8f, GroundCol, MathF.Min(1, -z * 4));
        else c = Vector3.Lerp(Horizon, Zenith, MathF.Pow(z, 0.55f));
        float cs = Vector3.Dot(d, SunDir);
        c += new Vector3(1.0f, 0.85f, 0.65f) * (0.35f * MathF.Pow(MathF.Max(0, cs), 8));          // alone attorno al sole
        if (showSun && cs > 0.99995f) c += SunColor * 30;
        return c;
    }

    // ───────── rendering ─────────
    public int Width, Height;
    Vector3 _eye, _fw, _rt, _up; float _tanHalf;
    Vector3[] _direct = Array.Empty<Vector3>(), _ind = Array.Empty<Vector3>(), _alb = Array.Empty<Vector3>(), _nrm = Array.Empty<Vector3>();
    float[] _depth = Array.Empty<float>();
    bool[] _sky = Array.Empty<bool>();
    public int Samples { get; private set; }

    public void SetCamera(Vector3 eye, Vector3 forward, Vector3 right, Vector3 up, double fovDeg, int w, int h)
    {
        _eye = eye; _fw = Vector3.Normalize(forward); _rt = Vector3.Normalize(right); _up = Vector3.Normalize(up);
        _tanHalf = (float)Math.Tan(fovDeg * Math.PI / 360);
        Width = w; Height = h;
        int n = w * h;
        _direct = new Vector3[n]; _ind = new Vector3[n]; _alb = new Vector3[n]; _nrm = new Vector3[n]; _depth = new float[n]; _sky = new bool[n];
        Samples = 0;
    }

    /// <summary>Un campione in più per ogni pixel (in parallelo sulle righe).</summary>
    public void Pass(CancellationToken ct)
    {
        int s = Samples;
        bool first = s == 0;
        Parallel.For(0, Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            var rng = new Rng((uint)(y * 9781 + s * 6271 + 1));
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x;
                float jx = first ? 0.5f : rng.Next(), jy = first ? 0.5f : rng.Next();
                float px = ((x + jx) / Width * 2 - 1) * _tanHalf * Width / Height, py = (1 - (y + jy) / Height * 2) * _tanHalf;
                var d = Vector3.Normalize(_fw + _rt * px + _up * py);
                Sample(i, d, ref rng, first);
            }
        });
        Samples++;
    }

    void Sample(int i, Vector3 d, ref Rng rng, bool first)
    {
        if (!Trace(_eye, d, 5000, false, out var h))
        {
            _direct[i] += Sky(d, true); _alb[i] += Vector3.One;
            if (first) { _sky[i] = true; _depth[i] = 1e9f; }
            return;
        }
        var p = _eye + d * h.T;
        var (a, n, spec) = Surface(h, d);
        if (first) { _nrm[i] = n; _depth[i] = h.T; }
        // luce diretta del sole (ombra morbida: il sole ha un diametro)
        var direct = Vector3.Zero;
        float ns = Vector3.Dot(n, SunDir);
        if (ns > 0)
        {
            var sd = Vector3.Normalize(SunDir + Jitter(ref rng) * 0.012f);
            if (!Trace(p + n * 0.01f, sd, 2000, true, out _)) direct = SunColor * ns;
        }
        // luce indiretta: cielo e un rimbalzo (campionamento a coseno)
        var bd = CosineDir(n, ref rng);
        Vector3 ind;
        if (!Trace(p + n * 0.01f, bd, 1500, false, out var h2)) ind = Sky(bd, false) * 0.72f;   // luce del cielo: più tenue del sole, ombre più decise
        else
        {
            var p2 = p + n * 0.01f + bd * h2.T;
            var (a2, n2, _) = Surface(h2, bd);
            var e2 = Vector3.Zero;
            float ns2 = Vector3.Dot(n2, SunDir);
            if (ns2 > 0 && !Trace(p2 + n2 * 0.01f, SunDir, 2000, true, out _)) e2 = SunColor * ns2;
            // oltre il secondo rimbalzo: una stima della luce del cielo
            e2 += Vector3.Lerp(GroundCol * 1.2f, Horizon * 0.9f, 0.5f + 0.5f * n2.Z) * 0.6f;
            ind = a2 * e2;
        }
        // foschia: mescola il colore della superficie con l'orizzonte, con la distanza
        float fog = MathF.Min(0.55f, 1 - MathF.Exp(-h.T / 2500f));   // foschia leggera, solo in lontananza
        var col = a * direct;
        if (spec > 0)
        {
            var r = Vector3.Reflect(d, n);
            float fr = spec + (1 - spec) * MathF.Pow(1 - MathF.Max(0, -Vector3.Dot(d, n)), 5);
            var rc = !Trace(p + n * 0.01f, r, 800, true, out _) ? Sky(r, true) : Horizon * 0.35f;
            col = col * (1 - fr) + rc * fr;
            a *= 1 - fr;
        }
        _direct[i] += Vector3.Lerp(col, Horizon, fog);
        _ind[i] += ind;                       // irradianza indiretta (senza il colore della superficie): si filtra
        _alb[i] += a * (1 - fog);
    }

    static Vector3 Jitter(ref Rng r) => new(r.Next() * 2 - 1, r.Next() * 2 - 1, r.Next() * 2 - 1);

    static Vector3 CosineDir(Vector3 n, ref Rng r)
    {
        float u1 = r.Next(), u2 = r.Next();
        float rr = MathF.Sqrt(u1), phi = 2 * MathF.PI * u2;
        float x = rr * MathF.Cos(phi), y = rr * MathF.Sin(phi), z = MathF.Sqrt(MathF.Max(0, 1 - u1));
        var t = MathF.Abs(n.Z) < 0.9f ? Vector3.Normalize(Vector3.Cross(n, Vector3.UnitZ)) : Vector3.Normalize(Vector3.Cross(n, Vector3.UnitX));
        var b = Vector3.Cross(n, t);
        return Vector3.Normalize(t * x + b * y + n * z);
    }

    struct Rng
    {
        uint s;
        public Rng(uint seed) { s = seed * 747796405u + 2891336453u; if (s == 0) s = 1; }
        public float Next() { s ^= s << 13; s ^= s >> 17; s ^= s << 5; return (s >> 8) * (1f / 16777216f); }
    }

    /// <summary>L'immagine come è adesso (RGBA, sRGB): luce indiretta filtrata, tone mapping, leggera vignettatura.</summary>
    public byte[] Image(bool denoise = true)
    {
        int n = Width * Height; float k = 1f / Math.Max(1, Samples);
        var ind = new Vector3[n];
        for (int i = 0; i < n; i++) ind[i] = _ind[i] * k;
        if (denoise && Samples > 0) ind = ATrous(ind);
        var px = new byte[n * 4];
        Parallel.For(0, Height, y =>
        {
            for (int x = 0; x < Width; x++)
            {
                int i = y * Width + x;
                var c = _direct[i] * k + (_sky[i] ? Vector3.Zero : _alb[i] * k * ind[i]);
                float vx = (x + 0.5f) / Width - 0.5f, vy = (y + 0.5f) / Height - 0.5f;
                c *= 1 - 0.35f * (vx * vx + vy * vy) * 1.6f;     // vignettatura
                c = Aces(c * 1.05f);
                // un po' più di colore e di contrasto (la resa ACES tende a spegnere i colori)
                float lum = Vector3.Dot(c, new Vector3(0.2126f, 0.7152f, 0.0722f));
                c = Vector3.Clamp(Vector3.Lerp(new Vector3(lum), c, 1.12f), Vector3.Zero, Vector3.One);
                c = Vector3.Clamp(c * c * (new Vector3(3) - 2 * c) * 0.3f + c * 0.7f, Vector3.Zero, Vector3.One);
                px[4 * i] = ToSrgb(c.X); px[4 * i + 1] = ToSrgb(c.Y); px[4 * i + 2] = ToSrgb(c.Z); px[4 * i + 3] = 255;
            }
        });
        return px;
    }

    static Vector3 Aces(Vector3 x)
    {
        const float a = 2.51f, b = 0.03f, c = 2.43f, d = 0.59f, e = 0.14f;
        return Vector3.Clamp((x * (a * x + new Vector3(b))) / (x * (c * x + new Vector3(d)) + new Vector3(e)), Vector3.Zero, Vector3.One);
    }

    static byte ToSrgb(float v)
    {
        v = Math.Clamp(v, 0, 1);
        float s = v <= 0.0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - 0.055f;
        return (byte)Math.Clamp((int)(s * 255 + 0.5f), 0, 255);
    }

    /// <summary>Filtro à-trous (5×5, quattro passate): media la luce indiretta tra pixel vicini con stessa normale e distanza simile.</summary>
    Vector3[] ATrous(Vector3[] src)
    {
        int W = Width, H = Height;
        float[] kern = { 1f / 16, 1f / 4, 3f / 8, 1f / 4, 1f / 16 };
        var a = src; var b = new Vector3[src.Length];
        for (int it = 0; it < 4; it++)
        {
            int step = 1 << it;
            var input = a; var output = b;
            Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    int i = y * W + x;
                    if (_sky[i]) { output[i] = input[i]; continue; }
                    var n0 = _nrm[i]; float d0 = _depth[i];
                    var sum = Vector3.Zero; float ws = 0;
                    for (int dy = -2; dy <= 2; dy++)
                    {
                        int yy = y + dy * step; if (yy < 0 || yy >= H) continue;
                        for (int dx = -2; dx <= 2; dx++)
                        {
                            int xx = x + dx * step; if (xx < 0 || xx >= W) continue;
                            int j = yy * W + xx;
                            if (_sky[j]) continue;
                            float wn = MathF.Pow(MathF.Max(0, Vector3.Dot(n0, _nrm[j])), 32);
                            float wd = MathF.Exp(-MathF.Abs(_depth[j] - d0) / (0.02f * d0 * step + 0.05f));
                            float w = kern[dx + 2] * kern[dy + 2] * wn * wd;
                            sum += input[j] * w; ws += w;
                        }
                    }
                    output[i] = ws > 0 ? sum / ws : input[i];
                }
            });
            a = output; b = input;
        }
        return a;
    }
}
