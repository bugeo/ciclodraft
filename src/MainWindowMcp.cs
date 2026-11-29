using System.Diagnostics;
using Avalonia.Controls;
using CicloDraft.IO;
using CicloDraft.Model;

namespace CicloDraft;

/// <summary>Il server MCP nel programma: l'assistente AI lavora sul progetto aperto nella finestra.</summary>
public partial class MainWindow : McpServer.ILiveHost
{
    readonly McpHost _mcp = new();
    readonly AppSettings _settings = AppSettings.Load();

    Editor McpServer.ILiveHost.Editor => _ed;
    string? McpServer.ILiveHost.ProjectPath => _projectPath;
    bool McpServer.ILiveHost.HasUnsavedChanges => HasUnsavedChanges;
    Task McpServer.ILiveHost.OpenProject(string path) => OpenProjectPath(path, false);
    void McpServer.ILiveHost.OpenGeoPackage(string path) => LoadGpkg(path);

    void McpServer.ILiveHost.Saved(string path)
    {
        _projectPath = path; _savedSnap = Snapshot();
        WatchProject(path);
        RecentFiles.Add(path, "progetto");
        _ed.Message = "L'assistente ha salvato il progetto in " + path;
        _ed.NotifyAll();
    }

    void McpServer.ILiveHost.Changed()
    {
        if (_ed.Message is { Length: > 0 } m && !m.StartsWith("Assistente:")) _ed.Message = "Assistente: " + m;
        _ed.NotifyAll();
        Map.InvalidateVisual();
    }

    void InitMcp()
    {
        McpOnMenu.IsChecked = _settings.McpEnabled;
        McpOnMenu.Click += (_, _) =>
        {
            _settings.McpEnabled = McpOnMenu.IsChecked;
            _settings.Save();
            ApplyMcp(true);
        };
        McpCopyMenu.Click += async (_, _) =>
        {
            if (!_mcp.Running) { Fail("Il server MCP è spento: attivalo dal menu «Assistente AI»."); return; }
            if (Clipboard != null) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(Clipboard, _mcp.Url);
            Ok("Indirizzo copiato: " + _mcp.Url + " (trasporto «Streamable HTTP»).");
        };
        McpClaudeMenu.Click += async (_, _) => await ConnectClaude();
        McpHelpMenu.Click += (_, _) => OpenUrl("https://github.com/bugeo/ciclodraft/wiki/Server-MCP");
        Opened += (_, _) => ApplyMcp(false);
        Closed += (_, _) => _mcp.Stop();
    }

    void ApplyMcp(bool tell)
    {
        if (_settings.McpEnabled)
        {
            if (!_mcp.Start(this)) { Fail("Non riesco ad avviare il server MCP: le porte sono occupate."); McpOnMenu.IsChecked = false; return; }
            McpOnMenu.Header = $"Server MCP attivo (porta {_mcp.Port})";
            if (tell) Ok("Server MCP attivo: un assistente collegato lavora sul progetto aperto qui.");
        }
        else
        {
            _mcp.Stop();
            McpOnMenu.Header = "Server MCP attivo";
            if (tell) Ok("Server MCP spento: gli assistenti AI non possono più modificare il progetto.");
        }
    }

    async Task ConnectClaude()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) { Fail("Non trovo il percorso del programma."); return; }
        if (!await AskConfirm("Collega a Claude Desktop",
                "CicloDraft verrà aggiunto agli strumenti di Claude Desktop (il file di configurazione attuale viene copiato in .bak).\n\n" +
                "Poi chiudi del tutto Claude Desktop (anche dall'icona vicino all'orologio) e riaprilo: nella chat troverai gli strumenti «ciclodraft», " +
                "che lavorano sul progetto aperto qui.\n\nSe sposti o rinomini CicloDraft, ripeti questo passaggio.", "Collega"))
            return;
        try
        {
            var files = ClaudeDesktopConfig.Connect(exe);
            if (!_settings.McpEnabled) { _settings.McpEnabled = true; _settings.Save(); McpOnMenu.IsChecked = true; ApplyMcp(false); }
            Ok("Collegato a Claude Desktop (" + string.Join(", ", files) + "). Riavvia Claude Desktop.");
        }
        catch (Exception ex) { Fail("Collegamento non riuscito: " + ex.Message); }
    }

    // per le prove automatiche
    public Editor EditorForTest => _ed;
    public void UndoForTest() => Undo();
    public void StopMcpForTest() => _mcp.Stop();

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
