using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CicloDraft.IO;

namespace CicloDraft;

/// <summary>
/// Render con il Blender installato sul computer: la scena dell'inquadratura viene esportata in una cartella di lavoro
/// (una volta sola), Blender la renderizza in background con Cycles e l'immagine compare qui. Dimensione e qualità
/// cambiano solo le impostazioni (scena.json), non la scena.
/// </summary>
public partial class BlenderRenderWindow : Window
{
    readonly Action<string>? _export;
    readonly BlenderExport.Camera? _cam;
    readonly string _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CicloDraft", "render-blender");
    bool _exported;
    Process? _proc;
    bool _stopped;
    string? _image;
    readonly List<string> _log = new();
    readonly List<string> _problems = new();

    public BlenderRenderWindow() { InitializeComponent(); }

    public BlenderRenderWindow(Action<string> export, BlenderExport.Camera cam) : this()
    {
        _export = export; _cam = cam;
        RenderBtn.Click += async (_, _) => await Run();
        StopBtn.Click += (_, _) => Stop();
        SaveBtn.Click += async (_, _) => await Save();
        CopyBtn.Click += async (_, _) => await Copy();
        OpenBtn.Click += (_, _) => OpenInBlender();
        SiteBtn.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://www.blender.org/download/") { UseShellExecute = true }); } catch { } };
        PickBtn.Click += async (_, _) => await PickBlender();
        LogBox.PointerPressed += (_, _) => LogBox.IsVisible = false;   // clic: chiude la console
        Opened += async (_, _) => await Run();
        Closed += (_, _) => Stop();
    }

    bool CheckBlender()
    {
        bool ok = BlenderExport.FindBlender() != null;
        PickBtn.IsVisible = SiteBtn.IsVisible = !ok;
        if (!ok)
        {
            Placeholder.Text = "Blender non è installato in una cartella nota.\nInstallalo (è gratuito) e premi «Renderizza», oppure indica dove si trova blender.exe.";
            StatusText.Text = "Blender non trovato.";
        }
        return ok;
    }

    async Task PickBlender()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Dov'è blender.exe?", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Blender") { Patterns = new[] { "blender.exe", "blender", "Blender" } } }
        });
        if (files.Count == 0 || files[0].TryGetLocalPath() is not { } p) return;
        var s = AppSettings.Load(); s.BlenderPath = p; s.Save();
        if (CheckBlender()) await Run();
    }

    async Task Run()
    {
        if (_proc != null || _export == null || _cam == null) return;
        if (!CheckBlender()) return;
        var blender = BlenderExport.FindBlender()!;
        int w = SizeBox.SelectedIndex switch { 1 => 2560, 2 => 3840, _ => 1920 };
        int samples = QualityBox.SelectedIndex switch { 0 => 32, 2 => 512, _ => 128 };
        RenderBtn.IsEnabled = false; SaveBtn.IsEnabled = CopyBtn.IsEnabled = _image != null; StopBtn.IsEnabled = true;
        LogBox.IsVisible = false; _log.Clear(); _problems.Clear(); _stopped = false;
        Progress.IsIndeterminate = true;
        var t0 = DateTime.Now;
        try
        {
            if (!_exported)
            {
                StatusText.Text = "Preparo la scena per Blender…";
                if (_image == null) Placeholder.Text = "Preparo la scena…";
                await Task.Run(() =>
                {
                    try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
                    Directory.CreateDirectory(_dir);
                    _export(_dir);
                });
                _exported = true;
            }
            BlenderExport.WriteConfig(_dir, _cam, w, samples);
            var png = Path.Combine(_dir, "render.png");
            try { File.Delete(png); } catch { }
            StatusText.Text = "Avvio Blender…";
            if (_image == null) Placeholder.Text = "Blender sta lavorando in background: l'immagine compare qui quando è pronta.";

            var psi = new ProcessStartInfo(blender)
            {
                ArgumentList = { "-b", "--python", Path.Combine(_dir, "scena.py"), "--", "--render" },
                WorkingDirectory = _dir, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            var p = _proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) Dispatcher.UIThread.Post(() => Line(e.Data, samples, t0)); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) Dispatcher.UIThread.Post(() => Line(e.Data, samples, t0)); };
            p.Start();
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            await p.WaitForExitAsync();
            await Task.Delay(100);   // le ultime righe della console
            int code = 0; try { code = p.ExitCode; } catch { }
            _proc = null;
            if (_stopped) { StatusText.Text = "Render fermato."; return; }
            if (File.Exists(png))
            {
                _image = Path.Combine(_dir, $"render_{DateTime.Now:HHmmss}.png");
                File.Copy(png, _image, true);
                using (var fs = File.OpenRead(_image)) Preview.Source = new Bitmap(fs);
                Placeholder.Text = "";
                Progress.IsIndeterminate = false; Progress.Value = 1;
                var el = DateTime.Now - t0;
                StatusText.Text = $"Immagine pronta: {w} px, {samples} campioni, in {Fmt(el.TotalSeconds)}." +
                                  (_problems.Count > 0 ? " Alcune parti non sono riuscite: " + string.Join(", ", _problems) + "." : " Salvala con «Salva immagine…».");
                SaveBtn.IsEnabled = CopyBtn.IsEnabled = true;
                if (_problems.Count > 0) ShowLog();
            }
            else
            {
                StatusText.Text = $"Blender non ha prodotto l'immagine (codice {code}). Qui sotto le ultime righe della sua console.";
                if (_image == null) Placeholder.Text = "";
                ShowLog();
            }
        }
        catch (Exception ex) { StatusText.Text = "Errore: " + ex.Message; _proc = null; }
        finally
        {
            Progress.IsIndeterminate = false;
            RenderBtn.IsEnabled = true; StopBtn.IsEnabled = false;
            OpenBtn.IsEnabled = File.Exists(Path.Combine(_dir, "scena.blend"));
        }
    }

    static readonly Regex SampleRx = new(@"Sample (\d+)/(\d+)"), RemainRx = new(@"Remaining:\s*([\d:.]+)");

    void Line(string s, int samples, DateTime t0)
    {
        _log.Add(s);
        if (_log.Count > 400) _log.RemoveAt(0);
        if (s.StartsWith("CicloDraft: ") && s.Contains("NON riuscito")) _problems.Add(s[12..s.IndexOf(" NON")]);
        if (s.StartsWith("CicloDraft: scheda video")) Title = "CicloDraft · Render con Blender · " + s[12..];
        if (s.Contains("Loading render kernels") || s.Contains("Compiling"))
            StatusText.Text = "Blender prepara la scheda video (la prima volta può richiedere qualche minuto)…";
        else if (s.Contains("CicloDraft: scena.glb"))
            StatusText.Text = "Blender ha caricato la scena…";
        else if (s.Contains("Updating") && !s.Contains("Sample"))
            StatusText.Text = "Blender prepara la scena per il render…";
        else if (s.Contains("Denoising"))
            StatusText.Text = "Tolgo il rumore…";
        var m = SampleRx.Match(s);
        if (m.Success)
        {
            int k = int.Parse(m.Groups[1].Value), n = Math.Max(1, int.Parse(m.Groups[2].Value));
            Progress.IsIndeterminate = false; Progress.Value = (double)k / n;
            var r = RemainRx.Match(s);
            StatusText.Text = $"Campione {k} di {n}" + (r.Success ? $" · mancano circa {Remain(r.Groups[1].Value)}" : "") +
                              $" · {Fmt((DateTime.Now - t0).TotalSeconds)} dall'inizio";
        }
    }

    static string Remain(string s)
    {
        var parts = s.Split(':');
        double sec = 0;
        foreach (var p in parts) sec = sec * 60 + (double.TryParse(p, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0);
        return Fmt(sec);
    }

    static string Fmt(double s) => s < 60 ? $"{Math.Ceiling(s)} s" : $"{Math.Floor(s / 60)} min {Math.Ceiling(s % 60)} s";

    void ShowLog()
    {
        LogText.Text = string.Join("\n", _log.TakeLast(60));
        LogBox.IsVisible = _log.Count > 0;
    }

    void Stop()
    {
        if (_proc is not { } p) return;
        _stopped = true;
        try { p.Kill(true); } catch { }
    }

    void OpenInBlender()
    {
        var blend = Path.Combine(_dir, "scena.blend");
        if (BlenderExport.FindBlender() is not { } b || !File.Exists(blend)) return;
        try { Process.Start(new ProcessStartInfo(b) { ArgumentList = { blend }, WorkingDirectory = _dir, UseShellExecute = false }); }
        catch (Exception ex) { StatusText.Text = "Non riesco ad aprire Blender: " + ex.Message; }
    }

    /// <summary>Copia l'immagine negli appunti (si incolla con Ctrl+V in altri programmi).</summary>
    async Task Copy()
    {
        if (_image == null || !File.Exists(_image) || Clipboard is not { } cb) return;
        try
        {
            using var fs = File.OpenRead(_image);
            var bmp = new Bitmap(fs);
            await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(cb, bmp);
            StatusText.Text = "Immagine copiata negli appunti: incollala con Ctrl+V.";
        }
        catch (Exception ex) { StatusText.Text = "Non riesco a copiare l'immagine: " + ex.Message; }
    }

    async Task Save()
    {
        if (_image == null || !File.Exists(_image)) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Salva immagine", SuggestedFileName = "render_blender.png", DefaultExtension = "png",
            FileTypeChoices = new[] { new FilePickerFileType("Immagine PNG") { Patterns = new[] { "*.png" } }, new FilePickerFileType("Immagine JPEG") { Patterns = new[] { "*.jpg" } } }
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        var src = _image;
        await Task.Run(() =>
        {
            bool jpg = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
            if (!jpg) { File.Copy(src, path, true); return; }
            using var bmp = SkiaSharp.SKBitmap.Decode(src);
            using var img = SkiaSharp.SKImage.FromBitmap(bmp);
            using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 92);
            using var fs = File.Create(path);
            data.SaveTo(fs);
        });
        StatusText.Text = "Salvata in " + path;
    }
}
