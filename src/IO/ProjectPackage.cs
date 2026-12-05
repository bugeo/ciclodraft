using System.IO.Compression;
using System.Text.Json;
using CicloDraft.Model;

namespace CicloDraft.IO;

/// <summary>Cosa mettere nel pacchetto .ciclozip.</summary>
public class PackageOptions
{
    public bool Photos { get; set; } = true;
    /// <summary>Le foto ripulite dalle auto (PNG grandi: si possono ricalcolare, ma servono i modelli).</summary>
    public bool CleanPhotos { get; set; } = true;
}

/// <summary>
/// Pacchetto di progetto .ciclozip: uno zip con il progetto (.ciclo, percorsi relativi), il suo GeoPackage, le foto dei
/// fotoinserimenti con i loro file e info.json (formato, versione, contenuto). Si apre con «Apri progetto»: viene estratto
/// in una cartella e poi aperto come un progetto normale.
/// </summary>
public static class ProjectPackage
{
    public const string Ext = ".ciclozip";
    /// <summary>Estensione usata fino a dicembre 2026: i pacchetti vecchi si aprono ancora.</summary>
    public const string OldExt = ".cicloz";
    public static bool IsPackage(string path) => path.EndsWith(Ext, StringComparison.OrdinalIgnoreCase) || path.EndsWith(OldExt, StringComparison.OrdinalIgnoreCase);
    public const int FormatVersion = 1;
    const string InfoName = "info.json";
    static readonly string[] PhotoSidecars = { ".fotoinserimento.json", ".maschera.png", ".senza_auto.png" };

    public class Info
    {
        public string Formato { get; set; } = "ciclozip";
        public int Versione { get; set; } = FormatVersion;
        public string CreatoCon { get; set; } = "";
        public string Data { get; set; } = "";
        public string Nome { get; set; } = "";
        public string Progetto { get; set; } = "";
        public string? SistemaDiRiferimento { get; set; }
        public int Elementi { get; set; }
        public int Fotoinserimenti { get; set; }
        public List<FileInfoDto> File { get; set; } = new();
    }
    public class FileInfoDto { public string Nome { get; set; } = ""; public long Byte { get; set; } }

    static readonly JsonSerializerOptions Js = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    static string Version => typeof(ProjectPackage).Assembly.GetName().Version?.ToString(3) ?? "";

    /// <summary>I file di una foto: la foto e quelli accanto (punti, maschera, foto senza auto).</summary>
    public static IEnumerable<string> PhotoFiles(string photo, bool clean)
    {
        if (File.Exists(photo)) yield return photo;
        foreach (var s in PhotoSidecars)
        {
            if (!clean && s == ".senza_auto.png") continue;
            var f = Path.ChangeExtension(photo, null) + s;
            if (File.Exists(f)) yield return f;
        }
    }

    /// <summary>Scrive il pacchetto. Restituisce un riepilogo (file e dimensione).</summary>
    public static string Create(string zipPath, Project p, GpkgData data, string name, PackageOptions o)
    {
        if (!File.Exists(data.Path)) throw new FileNotFoundException("Il GeoPackage del progetto non si trova più: " + data.Path);
        var gpkgName = SafeName(Path.GetFileName(data.Path));
        var cicloName = SafeName(name) + ".ciclo";

        // progetto con i percorsi relativi al pacchetto
        var dto = ProjectFile.FromJson(ProjectFile.ToJson(Path.Combine(Path.GetTempPath(), cicloName), p, data));
        dto.GpkgPath = gpkgName;
        var photoEntries = new List<(string src, string entry)>();
        var usedPhotoNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var photos = new List<ProjectFile.PhotoDto>();
        if (o.Photos)
            foreach (var r in p.Photos)
            {
                if (!File.Exists(r.Path)) continue;
                // foto con lo stesso nome da cartelle diverse: si rinominano (con i loro file)
                string stem = SafeName(Path.GetFileNameWithoutExtension(r.Path)), ext = Path.GetExtension(r.Path);
                string unique = stem; int k = 2;
                while (!usedPhotoNames.Add(unique + ext)) unique = $"{stem} ({k++})";
                var baseSrc = Path.ChangeExtension(r.Path, null);
                foreach (var f in PhotoFiles(r.Path, o.CleanPhotos))
                {
                    var suffix = f.Substring(baseSrc.Length);
                    photoEntries.Add((f, "foto/" + unique + suffix));
                }
                var rel = "foto/" + unique + ext;
                photos.Add(new ProjectFile.PhotoDto { Path = rel, RelPath = rel, Name = r.Name });
            }
        dto.Photos = photos.Count > 0 ? photos : null;

        var info = new Info
        {
            CreatoCon = "CicloDraft " + Version, Data = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), Nome = name, Progetto = cicloName,
            SistemaDiRiferimento = data.Crs, Elementi = p.Elements.Count, Fotoinserimenti = photos.Count
        };

        var tmp = zipPath + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void Text(string entry, string text)
            {
                var e = zip.CreateEntry(entry, CompressionLevel.Optimal);
                using var w = new StreamWriter(e.Open());
                w.Write(text);
                info.File.Add(new FileInfoDto { Nome = entry, Byte = System.Text.Encoding.UTF8.GetByteCount(text) });
            }
            void Copy(string src, string entry)
            {
                // le immagini sono già compresse: si mettono così come sono
                var level = src.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || src.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || src.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                zip.CreateEntryFromFile(src, entry, level);
                info.File.Add(new FileInfoDto { Nome = entry, Byte = new FileInfo(src).Length });
            }
            Text(cicloName, ProjectFile.Serialize(dto));
            Copy(data.Path, gpkgName);
            foreach (var (src, entry) in photoEntries) Copy(src, entry);
            var ie = zip.CreateEntry(InfoName, CompressionLevel.Optimal);
            using (var w = new StreamWriter(ie.Open())) w.Write(JsonSerializer.Serialize(info, Js));
        }
        File.Move(tmp, zipPath, true);
        long size = new FileInfo(zipPath).Length;
        return $"{info.File.Count + 1} file, {size / 1048576.0:0.0} MB".Replace('.', ',');
    }

    /// <summary>Legge info.json del pacchetto (null se manca).</summary>
    public static Info? ReadInfo(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var e = zip.GetEntry(InfoName);
        if (e == null) return null;
        using var r = new StreamReader(e.Open());
        return JsonSerializer.Deserialize<Info>(r.ReadToEnd(), Js);
    }

    /// <summary>Cartella libera per estrarre: «nome», poi «nome (2)», «nome (3)»…</summary>
    public static string FreeFolder(string parent, string name)
    {
        var baseName = SafeName(name);
        var dir = Path.Combine(parent, baseName);
        for (int k = 2; Directory.Exists(dir) || File.Exists(dir); k++) dir = Path.Combine(parent, $"{baseName} ({k})");
        return dir;
    }

    /// <summary>Estrae il pacchetto in una cartella nuova e restituisce il percorso del .ciclo da aprire.</summary>
    public static string Extract(string zipPath, string destDir)
    {
        if (Directory.Exists(destDir) && Directory.EnumerateFileSystemEntries(destDir).Any())
            throw new IOException("La cartella esiste già e non è vuota: " + destDir);
        using var zip = ZipFile.OpenRead(zipPath);
        Info? info = null;
        if (zip.GetEntry(InfoName) is { } ie)
            using (var r = new StreamReader(ie.Open())) info = JsonSerializer.Deserialize<Info>(r.ReadToEnd(), Js);
        if (info != null && info.Versione > FormatVersion)
            throw new InvalidDataException($"Il pacchetto è stato creato con una versione più recente di CicloDraft ({info.CreatoCon}): aggiorna il programma.");
        var ciclo = info?.Progetto is { Length: > 0 } pn && zip.GetEntry(pn) != null ? pn
            : zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase))?.FullName;
        if (ciclo == null) throw new InvalidDataException("Nel pacchetto non c'è un progetto (.ciclo).");

        var root = Path.GetFullPath(destDir);
        Directory.CreateDirectory(root);
        var rootSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
            // nessun file deve finire fuori dalla cartella scelta
            var target = Path.GetFullPath(Path.Combine(root, ProjectFile.LocalRel(e.FullName)));
            if (!target.StartsWith(rootSep, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Il pacchetto contiene percorsi non validi: " + e.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, false);
        }
        return Path.Combine(root, ProjectFile.LocalRel(ciclo));
    }

    static string SafeName(string s)
    {
        foreach (var c in Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' })) s = s.Replace(c, '_');
        s = s.Trim().TrimEnd('.');
        return s.Length == 0 ? "progetto" : s;
    }
}
