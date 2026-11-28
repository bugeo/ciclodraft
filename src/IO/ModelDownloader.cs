using System.Security.Cryptography;

namespace CicloDraft.IO;

/// <summary>
/// Scarica una volta sola i modelli per «Rimuovi auto» (circa 350 MB) dalla release «modelli-v1» del repository e li
/// mette nella cartella «modelli» accanto al programma (o, se lì non si può scrivere, nella cartella dell'utente).
/// Ogni file si scarica in un .part e si controlla con l'impronta SHA-256 prima di metterlo al suo posto.
/// </summary>
public static class ModelDownloader
{
    public const string DefaultUrl = "https://github.com/bugeo/ciclodraft/releases/download/modelli-v1/";
    /// <summary>Indirizzo dei modelli (CICLODRAFT_MODELLI_URL per provarlo con un altro server).</summary>
    public static string BaseUrl => Environment.GetEnvironmentVariable("CICLODRAFT_MODELLI_URL") is { Length: > 0 } u ? u.TrimEnd('/') + "/" : DefaultUrl;

    public static readonly (string Name, long Size, string Sha256)[] Files =
    {
        (CarRemoval.YoloFile, 35858002, "c5c2d13e59ae883e6af3b45daea64af4833a4951c92d116ec270d9ddbe998063"),
        (CarRemoval.SamEncFile, 99827815, "cf99a3b79eea0ac4f7c9b06cdce5b2763ff41a3f631213c748d497cba233df6a"),
        (CarRemoval.SamDecFile, 8742591, "40b02c2f694bb87b8360bb04ad8aaa84eab9673f4092b4911e0513890812b42e"),
        (CarRemoval.LamaFile, 204988710, "4949d8086dac6699a797ed1ceb6a0f935e76c260b0268eea10d6346ea34d211d"),
    };

    public static long TotalBytes => Files.Sum(f => f.Size);

    /// <summary>Cartella «modelli» accanto al programma (Mac: accanto a CicloDraft.app).</summary>
    static string? BesideApp()
    {
        var b = Path.GetFullPath(AppContext.BaseDirectory);
        int k = b.IndexOf(".app" + Path.DirectorySeparatorChar + "Contents", StringComparison.OrdinalIgnoreCase);
        if (k > 0 && Path.GetDirectoryName(b[..(k + 4)]) is { } appDir) return Path.Combine(appDir, "modelli");
        if (Environment.ProcessPath is { } pp && Path.GetDirectoryName(pp) is { } pd && !Path.GetFileName(pp).StartsWith("dotnet", StringComparison.OrdinalIgnoreCase))
            return Path.Combine(pd, "modelli");
        return Path.Combine(b, "modelli");
    }

    /// <summary>Cartella dei modelli nella cartella dei dati dell'utente (sempre scrivibile).</summary>
    public static string UserDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CicloDraft", "modelli");

    static bool Writable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var t = Path.Combine(dir, ".prova_scrittura");
            File.WriteAllText(t, "");
            File.Delete(t);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Dove mettere i modelli: accanto al programma se si può, altrimenti nella cartella dell'utente.</summary>
    public static string TargetDir() => BesideApp() is { } d && Writable(d) ? d : UserDir;

    /// <summary>Scarica i file che mancano. progress: (byte scaricati, byte totali, file in corso).</summary>
    public static async Task<string> Download(IProgress<(long done, long total, string file)>? progress, CancellationToken ct)
    {
        var dir = TargetDir();
        Directory.CreateDirectory(dir);
        using var http = new HttpClient { Timeout = TimeSpan.FromHours(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("CicloDraft");
        long total = TotalBytes, done = 0;
        foreach (var (name, size, sha) in Files)
        {
            var dest = Path.Combine(dir, name);
            if (File.Exists(dest) && new FileInfo(dest).Length == size) { done += size; progress?.Report((done, total, name)); continue; }
            var part = dest + ".part";
            using (var resp = await http.GetAsync(BaseUrl + name, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                if (!resp.IsSuccessStatusCode)
                    throw new IOException($"Download di {name} non riuscito ({(int)resp.StatusCode} {resp.ReasonPhrase}).");
                await using var src = await resp.Content.ReadAsStreamAsync(ct);
                await using var fs = File.Create(part);
                var buf = new byte[1 << 16];
                long got = 0;
                int n;
                while ((n = await src.ReadAsync(buf, ct)) > 0)
                {
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    got += n;
                    progress?.Report((done + got, total, name));
                }
            }
            // controllo: il file deve essere identico a quello pubblicato
            string hash;
            await using (var fs = File.OpenRead(part)) hash = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
            if (hash != sha) { File.Delete(part); throw new IOException($"Il file {name} scaricato è danneggiato: riprova."); }
            File.Move(part, dest, true);
            done += size;
        }
        return dir;
    }
}
