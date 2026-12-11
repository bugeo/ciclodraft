using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CicloCAD.IO;

/// <summary>
/// Collegamento tra un assistente AI e il programma aperto.
/// Il programma, quando è aperto, ascolta su http://127.0.0.1:PORTA/mcp e scrive porta e pid in «mcp.json»
/// (nella cartella delle impostazioni). «CicloCAD --mcp» fa da ponte: legge JSON-RPC da stdin,
/// lo inoltra al programma aperto e ne riscrive le risposte su stdout.
/// </summary>
public static class McpBridge
{
    public const int DefaultPort = 47821;

    public static string SettingsDir
    {
        get
        {
            var env = Environment.GetEnvironmentVariable("CICLOCAD_SETTINGS");
            var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dir = env ?? Path.Combine(root, "CicloCAD");
            // il programma si chiamava CicloDraft: la prima volta si portano qui impostazioni, recenti e certificato
            if (env == null && !Directory.Exists(dir)) CopyOld(Path.Combine(root, "CicloDraft"), dir);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Copia la cartella del vecchio nome (CicloDraft) in quella nuova, se c'è.</summary>
    internal static void CopyOld(string from, string to)
    {
        try
        {
            if (!Directory.Exists(from)) return;
            foreach (var f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var dest = Path.Combine(to, Path.GetRelativePath(from, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                if (!File.Exists(dest)) File.Copy(f, dest);
            }
        }
        catch { }
    }

    static string InfoPath => Path.Combine(SettingsDir, "mcp.json");

    public sealed class Info { public int Port { get; set; } public int Pid { get; set; } }

    public static void WriteInfo(int port)
    {
        try { File.WriteAllText(InfoPath, JsonSerializer.Serialize(new Info { Port = port, Pid = Environment.ProcessId })); } catch { }
    }

    public static void DeleteInfo()
    {
        try
        {
            if (File.Exists(InfoPath) && JsonSerializer.Deserialize<Info>(File.ReadAllText(InfoPath))?.Pid == Environment.ProcessId) File.Delete(InfoPath);
        }
        catch { }
    }

    static string? Url()
    {
        try
        {
            if (!File.Exists(InfoPath)) return null;
            var i = JsonSerializer.Deserialize<Info>(File.ReadAllText(InfoPath));
            return i is { Port: > 0 } ? $"http://127.0.0.1:{i.Port}/mcp" : null;
        }
        catch { return null; }
    }

    const string NotOpen =
        "CicloCAD non è aperto, oppure nel programma è spento il server MCP (menu «Assistente AI»). " +
        "Chiedi all'utente di aprire CicloCAD e riprova.";

    public static int Run()
    {
        McpServer.LiveInstructions = true;
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        Console.SetOut(Console.Error);
        var stdin = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        string? line;
        while ((line = stdin.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            string? reply = Forward(http, line);
            if (reply != null) stdout.WriteLine(reply);
        }
        return 0;
    }

    /// <summary>Inoltra una riga; se il programma non risponde, la risposta la dà il ponte stesso.</summary>
    static string? Forward(HttpClient http, string line)
    {
        // l'indirizzo si rilegge ogni volta: il programma può essere stato chiuso e riaperto su un'altra porta
        if (Url() is { } url)
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(line, Encoding.UTF8, "application/json") };
                req.Headers.Accept.ParseAdd("application/json");
                req.Headers.Accept.ParseAdd("text/event-stream");
                using var res = http.Send(req);
                if (res.StatusCode == System.Net.HttpStatusCode.Accepted) return null;
                if (res.IsSuccessStatusCode)
                {
                    var body = new StreamReader(res.Content.ReadAsStream()).ReadToEnd();
                    return string.IsNullOrWhiteSpace(body) ? null : JsonNode.Parse(body)!.ToJsonString();  // una riga sola
                }
            }
            catch { }
        }
        return Offline(line);
    }

    /// <summary>
    /// Programma chiuso: il collegamento risponde comunque a initialize e tools/list
    /// (così l'assistente vede gli strumenti), e a ogni strumento con un messaggio che spiega cosa fare.
    /// </summary>
    static string? Offline(string line)
    {
        JsonNode? msg;
        try { msg = JsonNode.Parse(line); } catch { return null; }
        if (msg is not JsonObject o) return null;
        var id = o["id"]?.DeepClone();
        string method = o["method"]?.GetValue<string>() ?? "";
        if (method == "tools/call")
            return new JsonObject
            {
                ["jsonrpc"] = "2.0", ["id"] = id,
                ["result"] = new JsonObject
                {
                    ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = NotOpen }),
                    ["isError"] = true
                }
            }.ToJsonString();
        return McpServer.HandleOffline(o)?.ToJsonString();
    }
}
