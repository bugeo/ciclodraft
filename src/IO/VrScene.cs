using System.Text;
using System.Text.Json.Nodes;
using CicloDraft.Geometry;
using CicloDraft.Model;

namespace CicloDraft.IO;

/// <summary>
/// Scena per il visore (pagina WebXR servita da <see cref="VrServer"/>): la stessa geometria dell'esportazione 3D,
/// riunita per materiale (poche chiamate di disegno, adatte a un visore autonomo), più persone e veicoli.
/// Formato: <c>scena.json</c> (materiali, parti, punto di partenza) e <c>scena.bin</c> (float32 e uint32 little-endian);
/// texture PNG in <c>t/&lt;chiave&gt;.png</c>. Coordinate glTF: X = Est, Y = quota, −Z = Nord, origine locale del progetto.
/// </summary>
public sealed class VrScene
{
    public byte[] Json = Array.Empty<byte>();
    public byte[] Bin = Array.Empty<byte>();
    public readonly Dictionary<string, byte[]> Textures = new();
    public int Triangles;
    public int Version;

    public sealed class Options
    {
        public bool Buildings = true, Facades = true, Users = true, Trees = true;
        /// <summary>Edifici, alberi e marciapiedi esistenti solo entro questa distanza dal progetto (m); 0 = tutti.</summary>
        public double Radius = 300;
    }

    /// <param name="start">Punto di partenza (coordinate del progetto) e direzione in cui guardare (vettore in pianta).</param>
    public static VrScene Build(Project project, GpkgData? data, Options opt, V2 start, V2 look, int version,
                                Func<Project, (float[] P, uint[] C)>? users)
    {
        var o = new Export3DOptions
        {
            Buildings = opt.Buildings, Textures = opt.Facades, Trees = opt.Trees, Sun = false, Ground = true,
            StreetLights = true, BikeSymbols = true, Markings = true, ExistingSidewalks = true
        };
        if (opt.Radius > 0)
        {
            var box = BBox.Empty;
            foreach (var e in project.Shown.Where(e => e.Polygon.Count >= 3)) box = box.Union(BBox.Of(e.Polygon));
            if (!box.IsEmpty) o.Area = new BBox(box.MinX - opt.Radius, box.MinY - opt.Radius, box.MaxX + opt.Radius, box.MaxY + opt.Radius);
        }
        var root = Export3D.BuildScene(project, data, o, out _, out _, out _);

        // tutte le parti dello stesso materiale in un'unica geometria
        var byMat = new Dictionary<Export3D.Mat, List<Export3D.MeshPart>>();
        void Walk(Export3D.Node n)
        {
            foreach (var (m, p) in n.Parts)
                if (p.Idx.Count > 0) { if (!byMat.TryGetValue(m, out var l)) byMat[m] = l = new(); l.Add(p); }
            foreach (var c in n.Children) Walk(c);
        }
        Walk(root);

        var vs = new VrScene { Version = version };
        var bin = new MemoryStream();
        var w = new BinaryWriter(bin);
        void Align() { while (bin.Length % 4 != 0) bin.WriteByte(0); }
        var mats = new JsonArray();
        foreach (var (m, parts) in byMat.OrderBy(kv => kv.Key.AlphaMask ? 1 : 0))
        {
            int nv = parts.Sum(p => p.Pos.Count / 3), ni = parts.Sum(p => p.Idx.Count);
            Align();
            long oPos = bin.Length; foreach (var p in parts) foreach (var f in p.Pos) w.Write(f);
            long oNrm = bin.Length; foreach (var p in parts) foreach (var f in p.Nrm) w.Write(f);
            long oUv = bin.Length; foreach (var p in parts) foreach (var f in p.Tex) w.Write(f);
            long oIdx = bin.Length; uint baseV = 0;
            foreach (var p in parts) { foreach (var i in p.Idx) w.Write(i + baseV); baseV += (uint)(p.Pos.Count / 3); }
            vs.Triangles += ni / 3;
            string? tex = null;
            if (m.TexKey != null && (opt.Facades || !(m.TexKey.StartsWith("piano_") || m.TexKey.StartsWith("terra_"))))
            {
                tex = m.TexKey;
                if (!vs.Textures.ContainsKey(tex))
                {
                    var t = Export3D.MakeTexture(tex);
                    while (t.W > 1024 || t.H > 1024) t = t.Half();   // il visore ha poca memoria: texture al massimo 1024 px
                    vs.Textures[tex] = t.Png();
                }
            }
            var c = tex != null ? (r: 1.0, g: 1.0, b: 1.0) : Hex(m.Hex);   // con la texture il colore è già nella texture (come nel glTF)
            mats.Add(new JsonObject
            {
                ["nome"] = m.Name, ["colore"] = new JsonArray(c.r, c.g, c.b), ["texture"] = tex,
                ["maschera"] = m.AlphaMask, ["dueFacce"] = m.DoubleSided,
                ["vertici"] = nv, ["indici"] = ni, ["pos"] = oPos, ["nrm"] = oNrm, ["uv"] = oUv, ["idx"] = oIdx
            });
        }

        // persone e veicoli: triangoli con il colore già ombreggiato
        JsonObject? usersJ = null;
        if (opt.Users && users != null)
        {
            var (P, C) = users(project);
            int nt = C.Length;
            if (nt > 0)
            {
                Align();
                long oP = bin.Length;
                // da (x, y, quota) a coordinate glTF
                for (int i = 0; i < P.Length; i += 3) { w.Write(P[i]); w.Write(P[i + 2]); w.Write(-P[i + 1]); }
                long oC = bin.Length;
                foreach (var col in C) w.Write(col);
                usersJ = new JsonObject { ["triangoli"] = nt, ["pos"] = oP, ["col"] = oC };
                vs.Triangles += nt;
            }
        }
        Align();
        w.Flush();
        vs.Bin = bin.ToArray();

        // partenza: quota della superficie sotto il punto (marciapiede rialzato o strada)
        start = StartPoint(project, start);
        var under = project.Shown.Where(x => x.Error == null && x.Polygon.Count >= 3 && PL.PointInRing(x.Polygon, start)).OrderBy(x => x.Metrics.Area).FirstOrDefault();
        double z0 = under is { HasHeight: true } u ? u.Height : 0;
        var lk = look.Len < 1e-9 ? new V2(0, 1) : look * (1 / look.Len);
        var j = new JsonObject
        {
            ["versione"] = version,
            ["triangoli"] = vs.Triangles,
            ["partenza"] = new JsonObject { ["x"] = start.X, ["y"] = z0, ["z"] = -start.Y, ["dx"] = lk.X, ["dz"] = -lk.Y },
            ["materiali"] = mats,
            ["utenti"] = usersJ
        };
        vs.Json = Encoding.UTF8.GetBytes(j.ToJsonString());
        return vs;
    }

    /// <summary>
    /// Se il centro della mappa non cade su un elemento (per esempio dentro un edificio), si parte dal punto più vicino
    /// del progetto, preferendo marciapiedi e ciclopedonali entro 30 m, 70 cm dentro l'elemento.
    /// </summary>
    static V2 StartPoint(Project project, V2 c)
    {
        var els = project.Shown.Where(x => x.Error == null && x.Polygon.Count >= 3).ToList();
        if (els.Count == 0 || els.Any(x => PL.PointInRing(x.Polygon, c))) return c;
        var ring = (Element e) => { var r = new List<V2>(e.Polygon) { e.Polygon[0] }; return r; };
        var near = els.Select(e => (e, pr: PL.Project(ring(e), c))).OrderBy(t => t.pr.Distance).ToList();
        var walk = near.FirstOrDefault(t => t.e.Type is ElementType.Marciapiede or ElementType.Ciclopedonale && t.pr.Distance < near[0].pr.Distance + 30);
        var (best, pr) = walk.e != null ? walk : near[0];
        var r = ring(best);
        int i = Math.Clamp(pr.Segment, 0, r.Count - 2);
        var d = r[i + 1] - r[i]; var n = d.Len < 1e-9 ? new V2(0, 0) : new V2(-d.Y, d.X) * (1 / d.Len);
        foreach (var k in new[] { 0.7, -0.7, 0.2, -0.2 })
        {
            var q = pr.Point + n * k;
            if (PL.PointInRing(best.Polygon, q)) return q;
        }
        return pr.Point;
    }

    /// <summary>
    /// Scrive la scena in una cartella da caricare su un sito (GitHub Pages, Netlify…): la stessa pagina e gli stessi file
    /// che manda il server, con indirizzi relativi. Serve un sito in https (la VR nel browser funziona solo lì).
    /// </summary>
    public void WriteSite(string dir)
    {
        Directory.CreateDirectory(dir);
        Directory.CreateDirectory(Path.Combine(dir, "t"));
        File.WriteAllBytes(Path.Combine(dir, "index.html"), VrServer.Page());
        File.WriteAllBytes(Path.Combine(dir, "scena.json"), Json);
        File.WriteAllBytes(Path.Combine(dir, "scena.bin"), Bin);
        File.WriteAllText(Path.Combine(dir, "versione"), Version.ToString());
        foreach (var (k, png) in Textures) File.WriteAllBytes(Path.Combine(dir, "t", k + ".png"), png);
    }

    static (double r, double g, double b) Hex(string h)
    {
        h = h.TrimStart('#');
        return (Convert.ToInt32(h[..2], 16) / 255.0, Convert.ToInt32(h[2..4], 16) / 255.0, Convert.ToInt32(h[4..6], 16) / 255.0);
    }
}
