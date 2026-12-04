using System.Text.Json;

namespace CicloDraft.IO;

/// <summary>Impostazioni del programma che restano tra un avvio e l'altro (impostazioni.json).</summary>
public sealed class AppSettings
{
    /// <summary>Server MCP nel programma acceso (un assistente AI può lavorare sul progetto aperto).</summary>
    public bool McpEnabled { get; set; } = true;

    /// <summary>blender.exe scelto a mano (quando non è in una cartella nota).</summary>
    public string? BlenderPath { get; set; }

    static string FilePath => Path.Combine(McpBridge.SettingsDir, "impostazioni.json");

    public static AppSettings Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch { return new(); }
    }

    public void Save()
    {
        try { File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true })); } catch { }
    }
}
