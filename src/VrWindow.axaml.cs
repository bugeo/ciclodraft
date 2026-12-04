using Avalonia.Controls;
using Avalonia.Threading;
using CicloDraft.Controls;
using CicloDraft.Geometry;
using CicloDraft.IO;
using CicloDraft.Model;

namespace CicloDraft;

/// <summary>
/// Visore VR: prepara la scena 3D del progetto e la serve in HTTPS sulla rete locale, dove il browser del visore
/// (Meta Quest) la apre come pagina WebXR. «Invia le modifiche» rifà la scena: il visore la ricarica da solo.
/// </summary>
public partial class VrWindow : Window
{
    readonly Editor? _ed;
    readonly Func<(V2 c, V2 up)>? _view;
    readonly VrServer _server = new();
    int _version;
    VrScene? _scene;

    /// <summary>La scena in una cartella da caricare su un sito: il visore la apre dall'indirizzo del sito, senza il PC.</summary>
    async Task SaveSite()
    {
        if (_busy) return;
        if (_scene == null) await Send();
        if (_scene is not { } sc) return;
        var dirs = await StorageProvider.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions
        {
            Title = "Dove salvo la cartella per il sito? Verrà creata «CicloDraft-VR»", AllowMultiple = false
        });
        if (dirs.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(dirs[0]) is not { } parent) return;
        try
        {
            var dest = ProjectPackage.FreeFolder(parent, "CicloDraft-VR");
            await Task.Run(() => sc.WriteSite(dest));
            Status($"Cartella salvata: {dest}. Caricala così com'è su un sito https (per esempio trascinandola su app.netlify.com/drop, "
                   + "o in una cartella del sito GitHub Pages) e nel visore apri l'indirizzo della cartella. Chi ha l'indirizzo vede il progetto.");
        }
        catch (Exception ex) { Status("Non riesco a salvare la cartella: " + ex.Message); }
    }
    bool _busy;

    public VrWindow() { InitializeComponent(); }

    public VrWindow(Editor ed, Func<(V2 c, V2 up)> view) : this()
    {
        _ed = ed; _view = view;
        bool hasBuildings = ed.Data?.Layers.Any(l => (LayerRole)l.Role is LayerRole.Edifici3D or LayerRole.Muri) == true;
        BuildingsCheck.IsChecked = hasBuildings; BuildingsCheck.IsEnabled = hasBuildings;
        FacadesCheck.IsEnabled = hasBuildings;
        bool trees = ed.Data?.Layers.Any(l => l.Role != 0 && l.IsTrees && l.Points.Count > 0) == true;
        TreesCheck.IsChecked = trees; TreesCheck.IsEnabled = trees;
        CloseBtn.Click += (_, _) => Close();
        SendBtn.Click += async (_, _) => await Send();
        SiteBtn.Click += async (_, _) => await SaveSite();
        CopyBtn.Click += async (_, _) => { if (Clipboard != null) await Avalonia.Input.Platform.ClipboardExtensions.SetTextAsync(Clipboard, AddrText.Text ?? ""); };
        _server.Connected += ip => Dispatcher.UIThread.Post(() => Status($"Il visore ({ip}) ha aperto la pagina."));
        Opened += async (_, _) => await StartAll();
        Closed += (_, _) => _server.Dispose();
    }

    void Status(string s) => StatusText.Text = s;

    async Task StartAll()
    {
        try
        {
            Status("Avvio il server…");
            await Task.Run(_server.Start);
            var ips = VrServer.LocalAddresses();
            if (ips.Count == 0) { AddrText.Text = "—"; Status("Questo PC non sembra collegato a una rete: collega il PC alla stessa rete Wi-Fi del visore."); }
            else
            {
                AddrText.Text = $"https://{ips[0]}:{_server.Port}";
                if (ips.Count > 1)
                {
                    OtherAddr.Text = "Se non si apre, prova: " + string.Join("  ·  ", ips.Skip(1).Select(i => $"https://{i}:{_server.Port}"));
                    OtherAddr.IsVisible = true;
                }
            }
        }
        catch (Exception ex) { Status("Non riesco ad avviare il server: " + ex.Message); return; }
        await Send();
    }

    async Task Send()
    {
        if (_busy || _ed == null || _view == null) return;
        _busy = true; SendBtn.IsEnabled = false;
        try
        {
            Status("Preparo la scena…");
            var data = _ed.Data;
            // copia del progetto: si può continuare a modificarlo mentre la scena si prepara
            var copy = ProjectFile.ToProject(ProjectFile.FromJson(ProjectFile.ToJson("visore.ciclo", _ed.Project, data)), data?.Origin ?? new V2(0, 0));
            var (c, up) = _view();
            var opt = new VrScene.Options
            {
                Buildings = BuildingsCheck.IsChecked == true, Facades = FacadesCheck.IsChecked == true,
                Users = UsersCheck.IsChecked == true, Trees = TreesCheck.IsChecked == true,
                Radius = (double)(RadiusBox.Value ?? 250)
            };
            int ver = ++_version;
            var t0 = DateTime.Now;
            var sc = await Task.Run(() => VrScene.Build(copy, data, opt, c, up, ver, View3D.UsersForVr));
            _server.SetScene(sc); _scene = sc;
            double mb = (sc.Bin.Length + sc.Textures.Values.Sum(t => t.Length)) / 1048576.0;
            Status($"Scena pronta: {sc.Triangles:N0} triangoli, {mb:0.0} MB ({(DateTime.Now - t0).TotalSeconds:0.0} s). "
                   + (ver > 1 ? "Il visore la ricarica da solo entro qualche secondo." : "Apri l'indirizzo nel visore."));
        }
        catch (Exception ex) { Status("Errore nel preparare la scena: " + ex.Message); }
        finally { _busy = false; SendBtn.IsEnabled = true; }
    }
}
