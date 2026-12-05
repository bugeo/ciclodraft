using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using CicloDraft.Geometry;
using NetTopologySuite.Geometries;
using NetTopologySuite.Operation.Polygonize;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace CicloDraft.IO;

/// <summary>
/// Dati da OpenStreetMap per partire senza file: ricerca dell'indirizzo (Nominatim) e scaricamento di edifici, strade,
/// marciapiedi, ciclabili, aree pedonali, verde, recinzioni e alberi (Overpass) in un GeoPackage in UTM.
/// Dati © OpenStreetMap contributors, licenza ODbL.
/// </summary>
public static class OsmImport
{
    public const string Attribution = "© OpenStreetMap contributors (ODbL)";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly GeometryFactory Gf = new();
    static readonly string[] OverpassUrls = { "https://overpass-api.de/api/interpreter", "https://overpass.private.coffee/api/interpreter" };

    static HttpClient? _http;
    static HttpClient Http
    {
        get
        {
            if (_http != null) return _http;
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(180) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("CicloDraft/1.0 (progettazione di ciclabili e marciapiedi)");
            h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("it");
            return _http = h;
        }
    }

    public record Place(string Name, double Lat, double Lon);

    /// <summary>Cerca un indirizzo o un luogo. Accetta anche «lat, lon» in gradi.</summary>
    public static async Task<List<Place>> Search(string text, CancellationToken ct)
    {
        text = text.Trim();
        var m = System.Text.RegularExpressions.Regex.Match(text, @"^\s*(-?\d{1,2}(?:[.,]\d+)?)\s*[,; ]\s*(-?\d{1,3}(?:[.,]\d+)?)\s*$");
        if (m.Success)
        {
            double a = double.Parse(m.Groups[1].Value.Replace(',', '.'), Inv), b = double.Parse(m.Groups[2].Value.Replace(',', '.'), Inv);
            return new() { new Place($"{a.ToString("0.00000", Inv)}, {b.ToString("0.00000", Inv)}", a, b) };
        }
        var url = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=6&addressdetails=0&q=" + Uri.EscapeDataString(text);
        var json = await Http.GetStringAsync(url, ct);
        using var doc = JsonDocument.Parse(json);
        var res = new List<Place>();
        foreach (var e in doc.RootElement.EnumerateArray())
            res.Add(new Place(e.GetProperty("display_name").GetString() ?? "", double.Parse(e.GetProperty("lat").GetString()!, Inv), double.Parse(e.GetProperty("lon").GetString()!, Inv)));
        return res;
    }

    /// <summary>Riquadro in gradi (sud, ovest, nord, est) di un quadrato di lato 2·raggio attorno al punto.</summary>
    public static (double s, double w, double n, double e) Box(double lat, double lon, double radius)
    {
        double dLat = radius / 111_320.0, dLon = radius / (111_320.0 * Math.Cos(lat * Math.PI / 180));
        return (lat - dLat, lon - dLon, lat + dLat, lon + dLon);
    }

    public static string Query((double s, double w, double n, double e) b) =>
        $"[out:json][timeout:150][bbox:{b.s.ToString("0.000000", Inv)},{b.w.ToString("0.000000", Inv)},{b.n.ToString("0.000000", Inv)},{b.e.ToString("0.000000", Inv)}];\n" +
        "(\n" +
        "  way[\"building\"];\n  relation[\"building\"][\"type\"=\"multipolygon\"];\n" +
        "  way[\"highway\"];\n  way[\"area:highway\"];\n  relation[\"highway\"=\"pedestrian\"][\"type\"=\"multipolygon\"];\n" +
        "  way[\"place\"=\"square\"];\n" +
        "  way[\"leisure\"~\"^(park|garden|playground|pitch)$\"];\n  way[\"landuse\"~\"^(grass|village_green|flowerbed)$\"];\n" +
        "  way[\"barrier\"~\"^(fence|wall|hedge|retaining_wall|guard_rail)$\"];\n" +
        "  node[\"natural\"=\"tree\"];\n  way[\"natural\"=\"tree_row\"];\n" +
        ");\nout geom qt;";

    /// <summary>Scarica i dati del riquadro (prova un secondo server se il primo non risponde).</summary>
    public static async Task<string> Download((double s, double w, double n, double e) b, CancellationToken ct)
    {
        Exception? last = null;
        foreach (var url in OverpassUrls)
        {
            try
            {
                using var content = new FormUrlEncodedContent(new[] { new KeyValuePair<string, string>("data", Query(b)) });
                using var r = await Http.PostAsync(url, content, ct);
                var body = await r.Content.ReadAsStringAsync(ct);
                if (!r.IsSuccessStatusCode) { last = new HttpRequestException($"{(int)r.StatusCode} {r.ReasonPhrase}"); continue; }
                if (!body.TrimStart().StartsWith("{")) { last = new InvalidDataException("risposta non valida dal server"); continue; }
                return body;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { last = ex; }
        }
        throw new HttpRequestException("i server di OpenStreetMap non rispondono (" + last?.Message + "). Riprova fra poco o con un raggio più piccolo.");
    }

    // ───────────── dalla risposta ai livelli ─────────────

    static readonly HashSet<string> RoadTypes = new()
    {
        "motorway", "trunk", "primary", "secondary", "tertiary", "unclassified", "residential", "living_street", "service", "road", "busway",
        "motorway_link", "trunk_link", "primary_link", "secondary_link", "tertiary_link", "pedestrian"
    };

    /// <summary>Dalla risposta di Overpass (JSON) ai livelli in memoria, in UTM.</summary>
    public static List<SourceLayer> Parse(string json, (double s, double w, double n, double e) b, string sourceName)
    {
        int zone = Utm.Zone((b.w + b.e) / 2);
        V2 P(JsonElement g) => Utm.Forward(g.GetProperty("lon").GetDouble(), g.GetProperty("lat").GetDouble(), zone);
        Coordinate[] Coords(JsonElement geom)
        {
            var list = new List<Coordinate>();
            foreach (var g in geom.EnumerateArray())
            {
                if (g.ValueKind != JsonValueKind.Object) continue;
                var p = P(g);
                if (list.Count == 0 || list[^1].X != p.X || list[^1].Y != p.Y) list.Add(new Coordinate(p.X, p.Y));
            }
            return list.ToArray();
        }

        var feats = new List<(string group, NtsGeometry g, Dictionary<string, object?> props)>();
        using var doc = JsonDocument.Parse(json);
        foreach (var el in doc.RootElement.GetProperty("elements").EnumerateArray())
        {
            string type = el.GetProperty("type").GetString() ?? "";
            long id = el.GetProperty("id").GetInt64();
            var tags = new Dictionary<string, string>();
            if (el.TryGetProperty("tags", out var te)) foreach (var t in te.EnumerateObject()) tags[t.Name] = t.Value.GetString() ?? "";
            string T(string k) => tags.TryGetValue(k, out var v) ? v : "";

            if (type == "node")
            {
                if (T("natural") != "tree") continue;
                var p = Utm.Forward(el.GetProperty("lon").GetDouble(), el.GetProperty("lat").GetDouble(), zone);
                feats.Add(("OSM_alberi", Gf.CreatePoint(new Coordinate(p.X, p.Y)), new()
                {
                    ["osm_id"] = id, ["specie"] = Nz(T("species:it"), T("species"), T("genus")), ["ALTEZZA"] = Meters(T("height")),
                    ["chioma"] = Meters(T("diameter_crown"))
                }));
                continue;
            }

            NtsGeometry? area = null; LineString? line = null;
            if (type == "way" && el.TryGetProperty("geometry", out var ge))
            {
                var c = Coords(ge);
                if (c.Length < 2) continue;
                bool closed = c.Length >= 4 && c[0].Equals2D(c[^1]);
                if (closed) area = Gf.CreatePolygon(c);
                line = Gf.CreateLineString(c);
            }
            else if (type == "relation" && el.TryGetProperty("members", out var mem))
            {
                area = Multipolygon(mem, Coords);
                if (area == null) continue;
            }
            else continue;

            string bld = T("building"), hw = T("highway"), ahw = T("area:highway");
            var props = new Dictionary<string, object?> { ["osm_id"] = id };
            if (T("name") is { Length: > 0 } nm) props["nome"] = nm;

            if (bld is { Length: > 0 } && bld != "no")
            {
                if (area == null) continue;
                props["tipo"] = bld;
                double? lev = double.TryParse(T("building:levels"), NumberStyles.Float, Inv, out var lv) ? lv : null;
                props["piani"] = lev;
                props["ALTEZZA"] = Meters(T("height")) ?? (lev is { } l ? Math.Round(l * 3.0 + 1, 1) : null);
                feats.Add(("OSM_edifici", area, props));
            }
            else if (ahw is "footway" or "pedestrian" or "cycleway" || T("place") == "square" || hw == "pedestrian" && area != null && (T("area") == "yes" || type == "relation"))
            {
                if (area == null) continue;
                props["tipo"] = ahw.Length > 0 ? ahw : T("place") == "square" ? "piazza" : "pedestrian";
                feats.Add(("OSM_aree_pedonali", area, props));
            }
            else if (hw.Length > 0 && line != null)
            {
                if (T("area") == "yes") continue;
                props["highway"] = hw;
                props["sensounico"] = T("oneway") is "yes" or "1" or "-1" ? 1L : 0L;
                props["corsie"] = long.TryParse(T("lanes"), out var ln) ? ln : null;
                props["larghezza"] = Meters(T("width"));
                props["superficie"] = T("surface") is { Length: > 0 } sf ? sf : null;
                if (T("layer") is { Length: > 0 } lay) props["livello"] = lay;
                if (T("bridge") is "yes" || T("tunnel") is "yes") props["ponte_galleria"] = T("bridge") == "yes" ? "ponte" : "galleria";
                bool cyc = hw == "cycleway" || hw == "path" && T("bicycle") == "designated" || hw == "footway" && T("bicycle") == "designated" && T("segregated") == "yes";
                if (cyc) feats.Add(("OSM_ciclabili", line, props));
                else if (hw == "footway" || hw == "path" && T("foot") == "designated" || hw == "steps") { props["tipo"] = T("footway"); feats.Add(("OSM_marciapiedi", line, props)); }
                else if (RoadTypes.Contains(hw))
                {
                    props["marciapiede"] = T("sidewalk") is { Length: > 0 } sw ? sw : null;
                    props["ciclabile"] = Nz(T("cycleway"), T("cycleway:both"), T("cycleway:right"), T("cycleway:left"));
                    feats.Add(("OSM_strade", line, props));
                }
            }
            else if (T("barrier") is { Length: > 0 } bar && line != null)
            {
                props["tipo"] = bar;
                props["ALTEZZA"] = Meters(T("height"));
                feats.Add(("OSM_recinzioni", line, props));
            }
            else if (T("natural") == "tree_row" && line != null)
            {
                feats.Add(("OSM_filari", line, props));
            }
            else if (area != null && (T("leisure").Length > 0 || T("landuse").Length > 0))
            {
                props["tipo"] = Nz(T("leisure"), T("landuse"));
                feats.Add(("OSM_verde", area, props));
            }
        }
        var srs = Utm.Srs(zone);
        return Importers.FromFeatures(sourceName, feats.Select(f => f.g is Polygon or MultiPolygon && !f.g.IsValid ? f with { g = f.g.Buffer(0) } : f), srs);
    }

    static string? Nz(params string[] v) => v.FirstOrDefault(x => !string.IsNullOrEmpty(x));

    static double? Meters(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Trim().ToLowerInvariant().Replace(',', '.');
        double f = 1;
        if (s.EndsWith("ft") || s.EndsWith("'")) { f = 0.3048; s = s.TrimEnd('\'').Replace("ft", ""); }
        s = s.Replace("m", "").Trim();
        return double.TryParse(s, NumberStyles.Float, Inv, out var d) && d > 0 && d < 500 ? Math.Round(d * f, 2) : null;
    }

    /// <summary>Relazione multipoligono: anelli esterni meno quelli interni (i tratti si uniscono anche se spezzati in più vie).</summary>
    static NtsGeometry? Multipolygon(JsonElement members, Func<JsonElement, Coordinate[]> coords)
    {
        var outer = new List<LineString>(); var inner = new List<LineString>();
        foreach (var m in members.EnumerateArray())
        {
            if (m.GetProperty("type").GetString() != "way" || !m.TryGetProperty("geometry", out var g)) continue;
            var c = coords(g);
            if (c.Length < 2) continue;
            (m.TryGetProperty("role", out var r) && r.GetString() == "inner" ? inner : outer).Add(Gf.CreateLineString(c));
        }
        NtsGeometry? Poly(List<LineString> ls)
        {
            if (ls.Count == 0) return null;
            var pz = new Polygonizer();
            pz.Add(Gf.CreateMultiLineString(ls.ToArray()).Union());
            var polys = pz.GetPolygons().Cast<Polygon>().ToList();
            if (polys.Count == 0) return null;
            // il poligonatore restituisce anche i buchi come poligoni: si tiene la differenza simmetrica, che li toglie
            NtsGeometry acc = polys[0];
            for (int i = 1; i < polys.Count; i++) acc = acc.SymmetricDifference(polys[i]);
            return acc;
        }
        var o = Poly(outer);
        if (o == null || o.IsEmpty) return null;
        var h = Poly(inner);
        var res = h != null ? o.Difference(h) : o;
        return res.IsEmpty ? null : res;
    }

    /// <summary>Scrive i livelli in un GeoPackage ritagliato al riquadro (edifici interi).</summary>
    public static ClipResult WriteGpkg(string outPath, List<SourceLayer> layers, (double s, double w, double n, double e) b, IProgress<string>? progress, CancellationToken ct)
    {
        int zone = Utm.Zone((b.w + b.e) / 2);
        var corners = new[] { (b.w, b.s), (b.e, b.s), (b.e, b.n), (b.w, b.n) }.Select(p => Utm.Forward(p.Item1, p.Item2, zone)).ToList();
        var o = new ClipOptions { Area = corners, Margin = 0, Cut = true, KeepBuildingsWhole = true, DefaultSrs = Utm.Srs(zone) };
        return GpkgClipper.Write(outPath, layers, o, progress, ct);
    }

    /// <summary>Cartella dei GeoPackage scaricati da OpenStreetMap.</summary>
    public static string Folder
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (string.IsNullOrEmpty(docs)) docs = Path.GetTempPath();
            var d = Path.Combine(docs, "CicloDraft", "OpenStreetMap");
            Directory.CreateDirectory(d);
            return d;
        }
    }

    public static string SafeFileName(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        s = new string(s.Select(c => bad.Contains(c) || c == ',' ? ' ' : c).ToArray());
        s = string.Join("_", s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return s.Length > 50 ? s[..50] : s.Length == 0 ? "osm" : s;
    }
}
