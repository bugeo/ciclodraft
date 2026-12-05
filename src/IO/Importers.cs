using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CicloDraft.Geometry;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace CicloDraft.IO;

/// <summary>
/// Punto di ingresso unico per i dati scaricati: cartelle e archivi .zip (anche uno dentro l'altro) si aprono da soli;
/// oltre a GeoPackage e shapefile si leggono GeoJSON, KML/KMZ, GML e DXF (in memoria, senza programmi esterni).
/// I dati in gradi (WGS84) vengono portati in metri, in UTM (fuso 32 o 33).
/// </summary>
public static class Importers
{
    /// <summary>Estensioni che il programma sa leggere.</summary>
    public static readonly string[] Readable = { ".gpkg", ".shp", ".geojson", ".json", ".kml", ".kmz", ".gml", ".dxf" };
    /// <summary>Estensioni da proporre nella finestra «Apri».</summary>
    public static readonly string[] Patterns = { "*.gpkg", "*.shp", "*.zip", "*.geojson", "*.json", "*.kml", "*.kmz", "*.gml", "*.dxf" };

    static readonly GeometryFactory Gf = new();
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ───────────── file, cartelle, archivi ─────────────

    /// <summary>
    /// Dai file e dalle cartelle trascinati ai file da leggere: le cartelle si scorrono, gli .zip si estraggono in una
    /// cartella temporanea (e così quelli che contengono). Le note spiegano ciò che non si può leggere.
    /// </summary>
    public static (List<string> files, List<string> notes) Expand(IEnumerable<string> inputs)
    {
        var files = new List<string>(); var notes = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Visit(string p, int depth)
        {
            if (depth > 6 || !seen.Add(Path.GetFullPath(p))) return;
            if (Directory.Exists(p))
            {
                if (p.TrimEnd('\\', '/').EndsWith(".gdb", StringComparison.OrdinalIgnoreCase))
                { notes.Add($"{Path.GetFileName(p.TrimEnd('\\', '/'))}: è un File Geodatabase (Esri), che CicloDraft non legge. Esportalo in GeoPackage o shapefile da QGIS (o ArcGIS) e trascina quello."); return; }
                foreach (var f in Directory.EnumerateFileSystemEntries(p).OrderBy(x => x)) Visit(f, depth + 1);
                return;
            }
            if (!File.Exists(p)) return;
            var ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".zip")
            {
                try { Visit(Extract(p), depth + 1); }
                catch (Exception ex) { notes.Add($"{Path.GetFileName(p)}: non riesco ad aprire l'archivio ({ex.Message})."); }
                return;
            }
            if (ext == ".dwg") { notes.Add($"{Path.GetFileName(p)}: il DWG non si legge direttamente. Aprilo nel programma CAD e salvalo come DXF, poi trascina il DXF."); return; }
            if (ext == ".json" && !LooksLikeGeoJson(p)) return;
            if (Readable.Contains(ext)) files.Add(p);
        }
        foreach (var i in inputs) Visit(i, 0);
        return (files, notes);
    }

    static bool LooksLikeGeoJson(string p)
    {
        try
        {
            using var r = new StreamReader(p);
            var buf = new char[4096]; int n = r.Read(buf, 0, buf.Length);
            var s = new string(buf, 0, n);
            return s.Contains("\"type\"") && (s.Contains("FeatureCollection") || s.Contains("\"Feature\"") || s.Contains("coordinates"));
        }
        catch { return false; }
    }

    /// <summary>Le estrazioni più vecchie di una settimana si cancellano.</summary>
    static void CleanOld()
    {
        try
        {
            if (!Directory.Exists(TempRoot)) return;
            foreach (var d in Directory.GetDirectories(TempRoot))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-7)) Directory.Delete(d, true);
        }
        catch { }
    }

    /// <summary>Cartella dei dati preparati da CicloDraft (Documenti\CicloDraft).</summary>
    public static string DataFolder
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(docs)) docs = Path.GetTempPath();
            var d = Path.Combine(docs, "CicloDraft");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    /// <summary>La cartella data se ci si può scrivere e non è quella temporanea delle estrazioni, altrimenti Documenti\CicloDraft.</summary>
    public static string WritableDir(string dir)
    {
        try
        {
            if (Path.GetFullPath(dir).StartsWith(Path.GetFullPath(TempRoot), StringComparison.OrdinalIgnoreCase)) return DataFolder;
            var probe = Path.Combine(dir, $".cd_{Guid.NewGuid():N}");
            File.WriteAllText(probe, ""); File.Delete(probe);
            return dir;
        }
        catch { return DataFolder; }
    }

    public static bool TempRootContains(string path) => Path.GetFullPath(path).StartsWith(Path.GetFullPath(TempRoot), StringComparison.OrdinalIgnoreCase);

    public static string TempRoot => Path.Combine(Path.GetTempPath(), "CicloDraft-import");

    /// <summary>Per un file estratto da uno zip: il nome dello zip (senza il codice della cartella temporanea).</summary>
    public static string ZipNameOf(string extracted)
    {
        var rel = Path.GetRelativePath(TempRoot, extracted);
        var first = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0];
        int i = first.LastIndexOf('-');
        return i > 0 ? first[..i] : first;
    }

    /// <summary>Estrae un archivio in una cartella temporanea (la stessa per lo stesso file, così la seconda volta è immediato).</summary>
    static string Extract(string zip)
    {
        var fi = new FileInfo(zip);
        uint h = 2166136261;   // FNV-1a: stabile fra un avvio e l'altro (string.GetHashCode non lo è)
        foreach (var ch in fi.FullName.ToLowerInvariant() + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks) { h ^= ch; h *= 16777619; }
        var key = $"{Path.GetFileNameWithoutExtension(zip)}-{h:x8}";
        CleanOld();
        var dir = Path.Combine(TempRoot, key);
        if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, ".ok"))) return dir;
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        using (var za = ZipFile.OpenRead(zip))
        {
            var root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            foreach (var e in za.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;
                var dest = Path.GetFullPath(Path.Combine(dir, e.FullName));
                if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;   // percorsi che uscirebbero dalla cartella
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                e.ExtractToFile(dest, true);
            }
        }
        File.WriteAllText(Path.Combine(dir, ".ok"), "");
        return dir;
    }

    // ───────────── livelli in memoria ─────────────

    record Feat(string Group, NtsGeometry G, Dictionary<string, object?> P);

    static string Family(NtsGeometry g) => g switch
    {
        Polygon or MultiPolygon => "poligoni",
        LineString or MultiLineString => "linee",
        Point or MultiPoint => "punti",
        _ => ""
    };

    static NtsGeometry AsMulti(NtsGeometry g) => g switch
    {
        Polygon p => Gf.CreateMultiPolygon(new[] { p }),
        LineString l => Gf.CreateMultiLineString(new[] { l }),
        _ => g
    };

    /// <summary>Livelli in memoria da elementi già in metri (usato per OpenStreetMap).</summary>
    public static List<SourceLayer> FromFeatures(string path, IEnumerable<(string group, NtsGeometry g, Dictionary<string, object?> props)> feats, SrsInfo? srs)
        => Build(path, feats.Select(f => new Feat(f.group, f.g, f.props)), srs);

    /// <summary>Riunisce gli elementi in livelli: uno per gruppo e tipo di geometria (punti, linee, poligoni).</summary>
    static List<SourceLayer> Build(string path, IEnumerable<Feat> feats, SrsInfo? srs)
    {
        var res = new List<SourceLayer>();
        var groups = feats.Where(f => f.G is { IsEmpty: false } && Family(f.G) != "").GroupBy(f => (f.Group, fam: Family(f.G))).ToList();
        var byGroup = groups.GroupBy(g => g.Key.Group).ToDictionary(g => g.Key, g => g.Count());
        foreach (var g in groups.OrderBy(g => g.Key.Group).ThenBy(g => g.Key.fam))
        {
            var list = g.ToList();
            var cols = new List<string>();
            foreach (var f in list) foreach (var k in f.P.Keys) if (!cols.Contains(k)) cols.Add(k);
            cols = cols.Take(60).ToList();
            var types = cols.Select(c =>
            {
                var vals = list.Select(f => f.P.TryGetValue(c, out var v) ? v : null).Where(v => v != null).Take(200).ToList();
                return vals.Count > 0 && vals.All(v => v is long or int) ? "INTEGER" : vals.Count > 0 && vals.All(v => v is double or long or int) ? "REAL" : "TEXT";
            }).ToList();
            var items = list.Select(f => (AsMulti(f.G), cols.Select((c, i) => f.P.TryGetValue(c, out var v) ? Conv(v, types[i]) : null).ToArray())).ToList();
            var box = BBox.Empty;
            foreach (var (geom, _) in items) { var e = geom.EnvelopeInternal; box = box.Union(new BBox(e.MinX, e.MinY, e.MaxX, e.MaxY)); }
            string name = byGroup[g.Key.Group] > 1 ? $"{g.Key.Group} ({g.Key.fam})" : g.Key.Group;
            var l = new SourceLayer
            {
                FilePath = path, Kind = SourceKind.Mem, Table = name, GeomColumn = "geom",
                GeomType = g.Key.fam switch { "poligoni" => "MULTIPOLYGON", "linee" => "MULTILINESTRING", _ => "POINT" },
                HasZ = false, Count = items.Count, Extent = box, Srs = srs, Mem = items
            };
            var usedCols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < cols.Count; i++)
            {
                var cn = SafeCol(cols[i]); var b0 = cn;
                for (int k = 2; !usedCols.Add(cn); k++) cn = $"{b0}_{k}";
                l.Columns.Add(new SourceColumn(cn, types[i]));
            }
            res.Add(l);
        }
        return res;
    }

    static object? Conv(object? v, string type) => v == null ? null : type switch
    {
        "INTEGER" => Convert.ToInt64(v, Inv),
        "REAL" => Convert.ToDouble(v, Inv),
        _ => Convert.ToString(v, Inv)
    };

    static string SafeCol(string c)
    {
        var s = new string(c.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());
        if (s.Length == 0 || char.IsDigit(s[0])) s = "c_" + s;
        return s.Equals("geom", StringComparison.OrdinalIgnoreCase) || s.Equals("fid", StringComparison.OrdinalIgnoreCase) ? s + "_" : s;
    }

    /// <summary>Coordinate in gradi: si proiettano in UTM nel fuso del centro dei dati.</summary>
    sealed class Wgs
    {
        public int Zone;
        public V2 P(double lon, double lat) => Utm.Forward(lon, lat, Zone);
    }

    static bool LooksGeographic(IEnumerable<(double x, double y)> pts)
    {
        int n = 0;
        foreach (var (x, y) in pts.Take(500)) { if (Math.Abs(x) > 180 || Math.Abs(y) > 90) return false; n++; }
        return n > 0;
    }

    /// <summary>Sistema di riferimento indovinato dall'intervallo delle coordinate (solo dove non ci sono dubbi: Gauss-Boaga).</summary>
    public static SrsInfo? GuessSrs(BBox b)
    {
        if (b.IsEmpty || b.MinY < 3.9e6 || b.MaxY > 5.3e6) return null;
        if (b.MinX > 1.25e6 && b.MaxX < 1.9e6) return new SrsInfo(3003, Utm.EpsgName(3003), "EPSG", 3003, "");
        if (b.MinX > 2.25e6 && b.MaxX < 2.9e6) return new SrsInfo(3004, Utm.EpsgName(3004), "EPSG", 3004, "");
        return null;
    }

    static SrsInfo? EpsgSrs(int code) => code <= 0 ? null : new SrsInfo(code, Utm.EpsgName(code), "EPSG", code, "");

    static int EpsgFrom(string? s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        if (s.Contains("CRS84", StringComparison.OrdinalIgnoreCase)) return 4326;
        var m = System.Text.RegularExpressions.Regex.Match(s, @"EPSG[:/]*(?:\d+(?:\.\d+)*)?[:/#]*(\d{4,6})", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups[1].Value) : 0;
    }

    /// <summary>Applica la proiezione a una geometria (in gradi → metri).</summary>
    static NtsGeometry Project(NtsGeometry g, Wgs w)
    {
        var c = g.Copy();
        c.Apply(new Proj(w));
        c.GeometryChanged();
        return c;
    }

    sealed class Proj : ICoordinateSequenceFilter
    {
        readonly Wgs _w; public Proj(Wgs w) => _w = w;
        public void Filter(CoordinateSequence seq, int i) { var p = _w.P(seq.GetX(i), seq.GetY(i)); seq.SetX(i, p.X); seq.SetY(i, p.Y); }
        public bool Done => false;
        public bool GeometryChanged => true;
    }

    static List<SourceLayer> Finish(string path, List<Feat> feats, int epsg)
    {
        // gradi (dichiarati o evidenti): si va in UTM
        var pts = feats.SelectMany(f => f.G.Coordinates.Take(4)).Select(c => (c.X, c.Y)).ToList();
        if (epsg == 4326 || epsg == 0 && LooksGeographic(pts))
        {
            if (pts.Count == 0) return new();
            var w = new Wgs { Zone = Utm.Zone(pts.Average(p => p.Item1)) };
            var proj = feats.Select(f => f with { G = Project(f.G, w) }).ToList();
            return Build(path, proj, Utm.Srs(w.Zone));
        }
        var srs = EpsgSrs(epsg);
        if (srs == null)
        {
            var b = BBox.Empty; foreach (var (x, y) in pts) b = b.Union(new BBox(x, y, x, y));
            srs = GuessSrs(b);
        }
        return Build(path, feats, srs);
    }

    // ───────────── GeoJSON ─────────────

    public static List<SourceLayer> ReadGeoJson(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        var root = doc.RootElement;
        int epsg = 0;
        if (root.TryGetProperty("crs", out var crs) && crs.TryGetProperty("properties", out var cp) && cp.TryGetProperty("name", out var cn)) epsg = EpsgFrom(cn.GetString());
        string group = Path.GetFileNameWithoutExtension(path);
        var feats = new List<Feat>();
        void AddFeature(JsonElement f)
        {
            if (!f.TryGetProperty("geometry", out var ge) || ge.ValueKind != JsonValueKind.Object) return;
            var g = JsonGeom(ge);
            if (g == null) return;
            var props = new Dictionary<string, object?>();
            if (f.TryGetProperty("properties", out var pe) && pe.ValueKind == JsonValueKind.Object)
                foreach (var p in pe.EnumerateObject()) props[p.Name] = JsonVal(p.Value);
            foreach (var part in Split(g)) feats.Add(new Feat(group, part, props));
        }
        var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
        if (type == "FeatureCollection" && root.TryGetProperty("features", out var fs)) foreach (var f in fs.EnumerateArray()) AddFeature(f);
        else if (type == "Feature") AddFeature(root);
        else if (JsonGeom(root) is { } g0) foreach (var part in Split(g0)) feats.Add(new Feat(group, part, new()));
        return Finish(path, feats, epsg);
    }

    /// <summary>Le collezioni miste si dividono per tipo di geometria.</summary>
    static IEnumerable<NtsGeometry> Split(NtsGeometry g)
    {
        if (g is GeometryCollection gc && g is not (MultiPolygon or MultiLineString or MultiPoint))
        {
            foreach (var x in gc.Geometries) foreach (var y in Split(x)) yield return y;
        }
        else yield return g;
    }

    static object? JsonVal(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.String => v.GetString(),
        JsonValueKind.Number => v.TryGetInt64(out var l) ? (object)l : v.GetDouble(),
        JsonValueKind.True => 1L, JsonValueKind.False => 0L,
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        _ => v.GetRawText()
    };

    static Coordinate JC(JsonElement a) => new(a[0].GetDouble(), a[1].GetDouble());
    static Coordinate[] JCs(JsonElement a) => a.EnumerateArray().Select(JC).ToArray();
    static Polygon? JPoly(JsonElement rings)
    {
        var rs = rings.EnumerateArray().Select(r => Ring(JCs(r))).Where(r => r != null).ToList();
        return rs.Count == 0 ? null : Gf.CreatePolygon(rs[0], rs.Skip(1).ToArray()!);
    }

    static LinearRing? Ring(Coordinate[] c)
    {
        if (c.Length < 3) return null;
        if (!c[0].Equals2D(c[^1])) c = c.Append(c[0].Copy()).ToArray();
        return c.Length >= 4 ? Gf.CreateLinearRing(c) : null;
    }

    static NtsGeometry? JsonGeom(JsonElement g)
    {
        try
        {
            var type = g.GetProperty("type").GetString();
            if (type == "GeometryCollection") return Gf.CreateGeometryCollection(g.GetProperty("geometries").EnumerateArray().Select(JsonGeom).Where(x => x != null).ToArray()!);
            var c = g.GetProperty("coordinates");
            return type switch
            {
                "Point" => Gf.CreatePoint(JC(c)),
                "MultiPoint" => Gf.CreateMultiPointFromCoords(JCs(c)),
                "LineString" => Gf.CreateLineString(JCs(c)),
                "MultiLineString" => Gf.CreateMultiLineString(c.EnumerateArray().Select(l => Gf.CreateLineString(JCs(l))).ToArray()),
                "Polygon" => JPoly(c),
                "MultiPolygon" => Gf.CreateMultiPolygon(c.EnumerateArray().Select(JPoly).Where(p => p != null).ToArray()!),
                _ => null
            };
        }
        catch { return null; }
    }

    // ───────────── KML / KMZ ─────────────

    public static List<SourceLayer> ReadKml(string path)
    {
        XDocument doc;
        if (Path.GetExtension(path).Equals(".kmz", StringComparison.OrdinalIgnoreCase))
        {
            using var za = ZipFile.OpenRead(path);
            var e = za.Entries.FirstOrDefault(x => x.Name.Equals("doc.kml", StringComparison.OrdinalIgnoreCase)) ?? za.Entries.FirstOrDefault(x => x.Name.EndsWith(".kml", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("il KMZ non contiene un file KML");
            using var s = e.Open(); doc = XDocument.Load(s);
        }
        else doc = XDocument.Load(path);
        string fileGroup = Path.GetFileNameWithoutExtension(path);
        var feats = new List<Feat>();
        foreach (var pm in doc.Descendants().Where(x => x.Name.LocalName == "Placemark"))
        {
            var folder = pm.Ancestors().FirstOrDefault(a => a.Name.LocalName == "Folder");
            string group = folder?.Elements().FirstOrDefault(x => x.Name.LocalName == "name")?.Value.Trim() is { Length: > 0 } fn ? fn : fileGroup;
            var props = new Dictionary<string, object?>();
            if (pm.Elements().FirstOrDefault(x => x.Name.LocalName == "name") is { } nm) props["nome"] = nm.Value.Trim();
            foreach (var d in pm.Descendants().Where(x => x.Name.LocalName is "Data" or "SimpleData"))
            {
                var key = d.Attribute("name")?.Value; if (string.IsNullOrEmpty(key)) continue;
                var val = d.Name.LocalName == "Data" ? d.Elements().FirstOrDefault(x => x.Name.LocalName == "value")?.Value : d.Value;
                props[key] = Num(val);
            }
            foreach (var g in KmlGeoms(pm)) feats.Add(new Feat(group, g, props));
        }
        return Finish(path, feats, 4326);
    }

    /// <summary>Testo che è un numero → numero; i codici con lo zero davanti (0201) restano testo.</summary>
    static object? Num(string? s)
    {
        if (s == null) return null;
        if (s.Length > 1 && s[0] == '0' && s[1] != '.' || s.Length > 2 && s.StartsWith("-0") && s[2] != '.') return s;
        if (long.TryParse(s, NumberStyles.AllowLeadingSign, Inv, out var l)) return l;
        if (double.TryParse(s, NumberStyles.Float, Inv, out var d)) return d;
        return s;
    }

    static Coordinate[] KmlCoords(XElement? c)
    {
        if (c == null) return Array.Empty<Coordinate>();
        var res = new List<Coordinate>();
        foreach (var tok in c.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = tok.Split(',');
            if (p.Length >= 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out var x) && double.TryParse(p[1], NumberStyles.Float, Inv, out var y)) res.Add(new Coordinate(x, y));
        }
        return res.ToArray();
    }

    static IEnumerable<NtsGeometry> KmlGeoms(XElement pm)
    {
        foreach (var e in pm.Descendants())
        {
            XElement? C(XElement x) => x.Descendants().FirstOrDefault(y => y.Name.LocalName == "coordinates");
            switch (e.Name.LocalName)
            {
                case "Point": { var c = KmlCoords(C(e)); if (c.Length > 0) yield return Gf.CreatePoint(c[0]); break; }
                case "LineString": { var c = KmlCoords(C(e)); if (c.Length >= 2) yield return Gf.CreateLineString(c); break; }
                case "Polygon":
                    {
                        var outer = e.Descendants().FirstOrDefault(x => x.Name.LocalName == "outerBoundaryIs");
                        var shell = outer != null ? Ring(KmlCoords(C(outer))) : null;
                        if (shell == null) break;
                        var holes = e.Descendants().Where(x => x.Name.LocalName == "innerBoundaryIs").Select(x => Ring(KmlCoords(C(x)))).Where(r => r != null).ToArray();
                        yield return Gf.CreatePolygon(shell, holes!);
                        break;
                    }
            }
        }
    }

    // ───────────── GML ─────────────

    static readonly HashSet<string> GmlGeomNames = new() { "Point", "LineString", "Polygon", "MultiPoint", "MultiLineString", "MultiPolygon", "MultiSurface", "MultiCurve", "Surface", "Curve", "CompositeSurface", "CompositeCurve", "MultiGeometry" };

    public static List<SourceLayer> ReadGml(string path)
    {
        var doc = XDocument.Load(path);
        int epsg = EpsgFrom(doc.Descendants().Select(x => x.Attribute("srsName")?.Value).FirstOrDefault(v => v != null));
        bool swap = epsg == 4326 && doc.Descendants().Any(x => (x.Attribute("srsName")?.Value ?? "").Contains("urn", StringComparison.OrdinalIgnoreCase) || (x.Attribute("srsName")?.Value ?? "").Contains("opengis.net/def", StringComparison.OrdinalIgnoreCase));
        var feats = new List<Feat>();
        IEnumerable<XElement> Members()
        {
            foreach (var m in doc.Descendants().Where(x => x.Name.LocalName is "featureMember" or "member"))
                foreach (var f in m.Elements()) yield return f;
            foreach (var m in doc.Descendants().Where(x => x.Name.LocalName == "featureMembers"))
                foreach (var f in m.Elements()) yield return f;
        }
        foreach (var f in Members())
        {
            var props = new Dictionary<string, object?>();
            foreach (var c in f.Elements().Where(x => !x.HasElements && x.Name.LocalName != "boundedBy"))
                props[c.Name.LocalName] = Num(c.Value.Trim());
            var geoms = f.Descendants().Where(x => GmlGeomNames.Contains(x.Name.LocalName) && !x.Ancestors().TakeWhile(a => a != f).Any(a => GmlGeomNames.Contains(a.Name.LocalName))).ToList();
            foreach (var ge in geoms)
                if (GmlGeom(ge, swap) is { } g) foreach (var part in Split(g)) feats.Add(new Feat(f.Name.LocalName, part, props));
        }
        return Finish(path, feats, epsg);
    }

    static Coordinate[] GmlCoords(XElement e, bool swap)
    {
        var res = new List<Coordinate>();
        int dim = int.TryParse(e.AncestorsAndSelf().Select(a => a.Attribute("srsDimension")?.Value).FirstOrDefault(v => v != null), out var dd) ? dd : 2;
        void Add(double a, double b) => res.Add(swap ? new Coordinate(b, a) : new Coordinate(a, b));
        foreach (var pl in e.Descendants().Where(x => x.Name.LocalName is "posList" or "pos" or "coordinates").DefaultIfEmpty())
        {
            if (pl == null) break;
            if (pl.Name.LocalName == "coordinates")
            {
                foreach (var tok in pl.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = tok.Split(',');
                    if (p.Length >= 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out var x) && double.TryParse(p[1], NumberStyles.Float, Inv, out var y)) Add(x, y);
                }
                continue;
            }
            var nums = pl.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s, Inv)).ToArray();
            int d = pl.Attribute("srsDimension") is { } sd && int.TryParse(sd.Value, out var dv) ? dv : pl.Name.LocalName == "pos" ? nums.Length : dim;
            if (d < 2) d = 2;
            for (int i = 0; i + 1 < nums.Length; i += d) Add(nums[i], nums[i + 1]);
        }
        return res.ToArray();
    }

    static NtsGeometry? GmlGeom(XElement e, bool swap)
    {
        try
        {
            switch (e.Name.LocalName)
            {
                case "Point": { var c = GmlCoords(e, swap); return c.Length > 0 ? Gf.CreatePoint(c[0]) : null; }
                case "LineString": case "Curve": case "CompositeCurve": { var c = GmlCoords(e, swap); return c.Length >= 2 ? Gf.CreateLineString(c) : null; }
                case "Polygon": case "Surface":
                    {
                        // per ogni Polygon o PolygonPatch: esterno e fori
                        var polys = new List<Polygon>();
                        var patches = e.Name.LocalName == "Polygon" ? new[] { e } : e.Descendants().Where(x => x.Name.LocalName is "PolygonPatch" or "Polygon").ToArray();
                        foreach (var p in patches)
                        {
                            var ext = p.Elements().FirstOrDefault(x => x.Name.LocalName is "exterior" or "outerBoundaryIs");
                            var shell = ext != null ? Ring(GmlCoords(ext, swap)) : null;
                            if (shell == null) continue;
                            var holes = p.Elements().Where(x => x.Name.LocalName is "interior" or "innerBoundaryIs").Select(x => Ring(GmlCoords(x, swap))).Where(r => r != null).ToArray();
                            polys.Add(Gf.CreatePolygon(shell, holes!));
                        }
                        return polys.Count == 0 ? null : polys.Count == 1 ? polys[0] : Gf.CreateMultiPolygon(polys.ToArray());
                    }
                default:
                    {
                        // collezioni: le parti
                        var parts = e.Descendants().Where(x => x.Name.LocalName is "Point" or "LineString" or "Polygon" or "Curve" or "Surface"
                                                               && !x.Ancestors().TakeWhile(a => a != e).Any(a => a.Name.LocalName is "Polygon" or "Surface" or "Curve"))
                                                   .Select(x => GmlGeom(x, swap)).Where(g => g != null).ToArray();
                        return parts.Length == 0 ? null : Gf.CreateGeometryCollection(parts!);
                    }
            }
        }
        catch { return null; }
    }

    // ───────────── DXF ─────────────

    /// <summary>
    /// DXF ASCII: linee, polilinee (chiuse = poligoni), punti, cerchi (il centro), blocchi inseriti (il punto di inserimento),
    /// facce 3D. Un livello per layer del DXF e tipo di geometria. Il sistema di riferimento si indovina dalle coordinate.
    /// </summary>
    public static List<SourceLayer> ReadDxf(string path)
    {
        using (var fs = File.OpenRead(path))
        {
            var head = new byte[22]; int n = fs.Read(head, 0, head.Length);
            if (Encoding.ASCII.GetString(head, 0, n).StartsWith("AutoCAD Binary DXF")) throw new InvalidDataException("DXF binario: salvalo come DXF ASCII dal programma CAD");
        }
        var lines = File.ReadAllLines(path, Encoding.Latin1);
        var feats = new List<Feat>();
        int i = 0;
        // fino alla sezione ENTITIES
        bool found = false;
        for (; i + 1 < lines.Length; i += 2)
            if (lines[i].Trim() == "2" && lines[i + 1].Trim() == "ENTITIES") { i += 2; found = true; break; }
        if (!found) throw new InvalidDataException("nel DXF non c'è la sezione delle entità");

        string? type = null; var codes = new List<(int c, string v)>();
        string? polyLayer = null; bool polyClosed = false; var polyPts = new List<Coordinate>();
        void Flush()
        {
            if (type == null) return;
            string layer = codes.FirstOrDefault(x => x.c == 8).v ?? "0";
            double D(int c) => double.TryParse(codes.FirstOrDefault(x => x.c == c).v, NumberStyles.Float, Inv, out var d) ? d : 0;
            int I(int c) => int.TryParse(codes.FirstOrDefault(x => x.c == c).v?.Trim(), out var v) ? v : 0;
            var props = new Dictionary<string, object?> { ["layer"] = layer, ["entita"] = type };
            switch (type)
            {
                case "LINE":
                    feats.Add(new Feat(layer, Gf.CreateLineString(new[] { new Coordinate(D(10), D(20)), new Coordinate(D(11), D(21)) }), props)); break;
                case "LWPOLYLINE":
                    {
                        var pts = new List<Coordinate>(); double? x = null;
                        foreach (var (c, v) in codes)
                        {
                            if (c == 10) x = double.Parse(v, Inv);
                            else if (c == 20 && x != null) { pts.Add(new Coordinate(x.Value, double.Parse(v, Inv))); x = null; }
                        }
                        AddPoly(layer, pts, (I(70) & 1) == 1, props); break;
                    }
                case "POLYLINE": polyLayer = layer; polyClosed = (I(70) & 1) == 1; polyPts.Clear(); break;
                case "VERTEX": if (polyLayer != null) polyPts.Add(new Coordinate(D(10), D(20))); break;
                case "SEQEND":
                    if (polyLayer != null) { AddPoly(polyLayer, new List<Coordinate>(polyPts), polyClosed, new Dictionary<string, object?> { ["layer"] = polyLayer, ["entita"] = "POLYLINE" }); polyLayer = null; }
                    break;
                case "POINT": feats.Add(new Feat(layer, Gf.CreatePoint(new Coordinate(D(10), D(20))), props)); break;
                case "CIRCLE": props["raggio"] = D(40); feats.Add(new Feat(layer, Gf.CreatePoint(new Coordinate(D(10), D(20))), props)); break;
                case "INSERT": props["blocco"] = codes.FirstOrDefault(x => x.c == 2).v; feats.Add(new Feat(layer, Gf.CreatePoint(new Coordinate(D(10), D(20))), props)); break;
                case "3DFACE":
                    AddPoly(layer, new List<Coordinate> { new(D(10), D(20)), new(D(11), D(21)), new(D(12), D(22)), new(D(13), D(23)) }, true, props); break;
            }
        }
        void AddPoly(string layer, List<Coordinate> pts, bool closed, Dictionary<string, object?> props)
        {
            for (int k = pts.Count - 1; k > 0; k--) if (pts[k].Equals2D(pts[k - 1])) pts.RemoveAt(k);
            if (pts.Count < 2) return;
            bool ring = closed || pts.Count >= 4 && pts[0].Equals2D(pts[^1]);
            if (ring && Ring(pts.ToArray()) is { } r)
            {
                var p = Gf.CreatePolygon(r);
                if (p.Area > 1e-6) { feats.Add(new Feat(layer, p, props)); return; }
            }
            feats.Add(new Feat(layer, Gf.CreateLineString(pts.ToArray()), props));
        }
        for (; i + 1 < lines.Length; i += 2)
        {
            if (!int.TryParse(lines[i].Trim(), out int code)) continue;
            var val = lines[i + 1].Trim();
            if (code == 0)
            {
                Flush();
                if (val == "ENDSEC") { type = null; break; }
                type = val; codes.Clear();
            }
            else codes.Add((code, val));
        }
        Flush();
        return Finish(path, feats, 0);
    }
}
