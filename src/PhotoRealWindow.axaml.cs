using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CicloDraft.IO;

namespace CicloDraft;

/// <summary>
/// Immagine fotorealistica dell'inquadratura della vista 3D (<see cref="PhotoReal"/>): si vede affinarsi passata dopo
/// passata; «Ferma qui» la tiene com'è, «Salva immagine…» la salva in PNG o JPEG.
/// </summary>
public partial class PhotoRealWindow : Window
{
    readonly Func<PhotoReal>? _build;
    readonly Action<PhotoReal, int, int>? _camera;
    readonly double _aspect;
    PhotoReal? _scene;
    CancellationTokenSource? _cts;
    WriteableBitmap? _bmp;
    byte[]? _last;
    int _runId;

    public PhotoRealWindow() { InitializeComponent(); }

    public PhotoRealWindow(Func<PhotoReal> build, Action<PhotoReal, int, int> camera, double aspect) : this()
    {
        _build = build; _camera = camera; _aspect = Math.Clamp(aspect, 0.3, 4);
        SizeBox.SelectionChanged += (_, _) => { if (IsLoaded) _ = Run(); };
        QualityBox.SelectionChanged += (_, _) => { if (IsLoaded) _ = Run(); };
        StopBtn.Click += (_, _) => { _cts?.Cancel(); };
        SaveBtn.Click += async (_, _) => await Save();
        CopyBtn.Click += async (_, _) => await Copy();
        Opened += async (_, _) => await Run();
        Closed += (_, _) => _cts?.Cancel();
    }

    async Task Run()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        int id = ++_runId;
        int w = SizeBox.SelectedIndex switch { 1 => 2560, 2 => 3840, _ => 1920 };
        int h = Math.Max(16, (int)Math.Round(w / _aspect));
        int total = QualityBox.SelectedIndex switch { 0 => 1, 2 => 32, _ => 8 };
        try
        {
            if (_scene == null)
            {
                StatusText.Text = "Preparo la scena…"; Progress.IsIndeterminate = true;
                _scene = await Task.Run(_build!, cts.Token);
                Progress.IsIndeterminate = false;
            }
            var sc = _scene;
            _camera!(sc, w, h);
            _bmp = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
            Preview.Source = _bmp;
            var t0 = DateTime.Now;
            StatusText.Text = $"Calcolo l'immagine ({w} × {h}, {sc.Triangles:N0} triangoli)…";
            for (int s = 0; s < total; s++)
            {
                await Task.Run(() => sc.Pass(cts.Token), cts.Token);
                if (cts.IsCancellationRequested || id != _runId) break;
                // anteprima: spesso all'inizio, poi ogni tanto (il filtro costa)
                if (s < 4 || s % 4 == 3 || s == total - 1)
                {
                    var px = await Task.Run(() => sc.Image(), cts.Token);
                    Show(px);
                }
                double el = (DateTime.Now - t0).TotalSeconds, left = el / (s + 1) * (total - s - 1);
                Progress.Value = (s + 1.0) / total;
                StatusText.Text = $"Passata {s + 1} di {total} · {w} × {h} · mancano circa {Fmt(left)}";
                SaveBtn.IsEnabled = CopyBtn.IsEnabled = true;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { StatusText.Text = "Errore: " + ex.Message; return; }
        if (id != _runId || _scene == null) return;
        if (_scene.Samples > 0)
        {
            var px = await Task.Run(() => _scene.Image());
            Show(px);
            StatusText.Text = $"Immagine pronta: {_scene.Width} × {_scene.Height}, {_scene.Samples} passate. Salvala con «Salva immagine…» o copiala con «Copia».";
            Progress.Value = 1;
            SaveBtn.IsEnabled = CopyBtn.IsEnabled = true;
        }
    }

    static string Fmt(double s) => s < 60 ? $"{Math.Ceiling(s)} s" : $"{Math.Floor(s / 60)} min {Math.Ceiling(s % 60)} s";

    void Show(byte[] px)
    {
        if (_bmp == null) return;
        _last = px;
        using (var fb = _bmp.Lock())
        {
            int row = _bmp.PixelSize.Width * 4;
            for (int y = 0; y < _bmp.PixelSize.Height; y++)
                System.Runtime.InteropServices.Marshal.Copy(px, y * row, fb.Address + y * fb.RowBytes, row);
        }
        Preview.InvalidateVisual();
    }

    /// <summary>Copia l'immagine negli appunti (si incolla con Ctrl+V in altri programmi).</summary>
    async Task Copy()
    {
        if (_last == null || _scene == null || Clipboard is not { } cb) return;
        int w = _scene.Width, h = _scene.Height;
        var px = _last;
        try
        {
            var png = await Task.Run(() =>
            {
                using var img = SkiaSharp.SKImage.FromPixelCopy(new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque), px);
                using var data = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                return data.ToArray();
            });
            using var ms = new MemoryStream(png);
            var bmp = new Avalonia.Media.Imaging.Bitmap(ms);
            await Avalonia.Input.Platform.ClipboardExtensions.SetBitmapAsync(cb, bmp);
            StatusText.Text = $"Immagine copiata negli appunti ({w} × {h}): incollala con Ctrl+V.";
        }
        catch (Exception ex) { StatusText.Text = "Non riesco a copiare l'immagine: " + ex.Message; }
    }

    async Task Save()
    {
        if (_last == null || _scene == null) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Salva immagine", SuggestedFileName = "vista_fotorealistica.png", DefaultExtension = "png",
            FileTypeChoices = new[] { new FilePickerFileType("Immagine PNG") { Patterns = new[] { "*.png" } }, new FilePickerFileType("Immagine JPEG") { Patterns = new[] { "*.jpg" } } }
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        int w = _scene.Width, h = _scene.Height;
        var px = _last;
        await Task.Run(() =>
        {
            using var img = SkiaSharp.SKImage.FromPixelCopy(new SkiaSharp.SKImageInfo(w, h, SkiaSharp.SKColorType.Rgba8888, SkiaSharp.SKAlphaType.Opaque), px);
            bool jpg = path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase);
            using var data = img.Encode(jpg ? SkiaSharp.SKEncodedImageFormat.Jpeg : SkiaSharp.SKEncodedImageFormat.Png, 92);
            using var fs = File.Create(path);
            data.SaveTo(fs);
        });
        StatusText.Text = "Salvata in " + path;
    }
}
