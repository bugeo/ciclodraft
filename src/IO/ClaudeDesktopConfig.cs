using System.Text.Json;
using System.Text.Json.Nodes;

namespace CicloCAD.IO;

/// <summary>
/// Aggiunge CicloCAD ai server MCP di Claude Desktop (claude_desktop_config.json),
/// così l'utente non deve modificare il file a mano. Il file precedente viene copiato in .bak.
/// </summary>
public static class ClaudeDesktopConfig
{
    /// <summary>I file di configurazione possibili (Windows ha anche la versione dello Store, in una cartella a parte).</summary>
    public static List<string> Candidates()
    {
        var list = new List<string>();
        if (OperatingSystem.IsMacOS())
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "Claude", "claude_desktop_config.json"));
        else if (OperatingSystem.IsWindows())
        {
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Claude", "claude_desktop_config.json"));
            var pk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
            try
            {
                if (Directory.Exists(pk))
                    foreach (var d in Directory.GetDirectories(pk, "Claude_*"))
                        list.Add(Path.Combine(d, "LocalCache", "Roaming", "Claude", "claude_desktop_config.json"));
            }
            catch { }
        }
        else
            list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "Claude", "claude_desktop_config.json"));
        return list;
    }

    /// <summary>Scrive la voce «ciclocad»; restituisce i file modificati.</summary>
    public static List<string> Connect(string exePath)
    {
        var all = Candidates();
        // si scrive dove Claude è installato (cartella esistente); se non c'è niente, nel percorso standard
        var targets = all.Where(p => Directory.Exists(Path.GetDirectoryName(p))).ToList();
        if (targets.Count == 0) targets.Add(all[0]);
        foreach (var path in targets)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            JsonObject root;
            if (File.Exists(path))
            {
                var text = File.ReadAllText(path);
                try { root = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) as JsonObject ?? new JsonObject(); }
                catch { throw new InvalidOperationException($"Il file {path} non è un JSON valido: correggilo o cancellalo e riprova."); }
                File.Copy(path, path + ".bak", true);
            }
            else root = new JsonObject();
            if (root["mcpServers"] is not JsonObject servers) root["mcpServers"] = servers = new JsonObject();
            servers.Remove("ciclodraft");   // la voce del vecchio nome del programma
            servers["ciclocad"] = new JsonObject { ["command"] = exePath, ["args"] = new JsonArray("--mcp") };
            File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        return targets;
    }

    /// <summary>CicloCAD è già nella configurazione con questo eseguibile?</summary>
    public static bool IsConnected(string exePath) =>
        Candidates().Any(p =>
        {
            try { return File.Exists(p) && JsonNode.Parse(File.ReadAllText(p))?["mcpServers"]?["ciclocad"]?["command"]?.GetValue<string>() == exePath; }
            catch { return false; }
        });
}
