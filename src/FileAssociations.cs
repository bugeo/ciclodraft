using System.Runtime.InteropServices;

namespace CicloCAD;

/// <summary>
/// Windows: .ciclo e .ciclozip (e i vecchi .cicloz) si aprono con CicloCAD con un doppio clic. Le chiavi vanno nel registro dell'utente
/// (HKCU, senza permessi di amministratore) e puntano all'eseguibile avviato per ultimo. Sul Mac lo dichiara Info.plist.
/// </summary>
static class FileAssociations
{
    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    public static void Register()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null || !exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(exe).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase)) return;
            bool changed = false;
            changed |= Set(".ciclo", "CicloCAD.Progetto", "Progetto CicloCAD", exe);
            changed |= Set(".ciclozip", "CicloCAD.Pacchetto", "Progetto CicloCAD da condividere", exe);
            changed |= Set(".cicloz", "CicloCAD.Pacchetto", "Progetto CicloCAD da condividere", exe);   // pacchetti vecchi
            if (changed) SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // le icone si aggiornano subito
        }
        catch { }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    static bool Set(string ext, string progId, string description, string exe)
    {
        var command = $"\"{exe}\" \"%1\"";
        using var classes = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes");
        using (var cmd = classes.OpenSubKey($@"{progId}\shell\open\command"))
            if (cmd?.GetValue("") as string == command) return false;
        using (var k = classes.CreateSubKey(ext)) k.SetValue("", progId);
        using (var k = classes.CreateSubKey(progId)) k.SetValue("", description);
        using (var k = classes.CreateSubKey($@"{progId}\DefaultIcon")) k.SetValue("", $"\"{exe}\",0");
        using (var k = classes.CreateSubKey($@"{progId}\shell\open\command")) k.SetValue("", command);
        return true;
    }
}
