using Avalonia.Controls;
using Avalonia.Input;
using CicloDraft.IO;

namespace CicloDraft;

public partial class OsmWindow : Window
{
    readonly Action<string>? _open;
    CancellationTokenSource? _cts;
    List<OsmImport.Place> _places = new();
    static readonly double[] Radii = { 150, 250, 400, 600 };

    public OsmWindow() : this(null) { }

    public OsmWindow(Action<string>? open)
    {
        InitializeComponent();
        _open = open;
        SearchBtn.Click += async (_, _) => await DoSearch();
        SearchBox.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await DoSearch(); } };
        ResultsList.SelectionChanged += (_, _) => GetBtn.IsEnabled = ResultsList.SelectedIndex >= 0 && _cts == null;
        ResultsList.DoubleTapped += async (_, _) => { if (GetBtn.IsEnabled) await DoGet(); };
        GetBtn.Click += async (_, _) => await DoGet();
        StopBtn.Click += (_, _) => _cts?.Cancel();
        Opened += (_, _) => SearchBox.Focus();
        Closed += (_, _) => _cts?.Cancel();
        Status("Scrivi un indirizzo e premi Invio.");
    }

    void Status(string s) => StatusText.Text = s;

    void Busy(bool b)
    {
        Progress.IsVisible = b; Progress.IsIndeterminate = b;
        StopBtn.IsVisible = b; SearchBtn.IsEnabled = !b;
        GetBtn.IsEnabled = !b && ResultsList.SelectedIndex >= 0;
    }

    async Task DoSearch()
    {
        var q = SearchBox.Text?.Trim();
        if (string.IsNullOrEmpty(q) || _cts != null) return;
        _cts = new CancellationTokenSource(); Busy(true);
        Status("Ricerca…");
        try
        {
            _places = await OsmImport.Search(q, _cts.Token);
            ResultsList.ItemsSource = _places.Select(p => p.Name).ToList();
            if (_places.Count > 0) { ResultsList.SelectedIndex = 0; Status($"{_places.Count} risultati: scegli il punto e premi «Scarica e apri»."); }
            else Status("Nessun risultato: prova a scrivere anche il comune, o le coordinate (lat, lon).");
        }
        catch (OperationCanceledException) { Status("Ricerca annullata."); }
        catch (Exception ex) { Status("Ricerca non riuscita: " + ex.Message + " (serve la connessione a Internet)."); }
        finally { _cts = null; Busy(false); }
    }

    async Task DoGet()
    {
        if (ResultsList.SelectedIndex < 0 || ResultsList.SelectedIndex >= _places.Count || _cts != null) return;
        var p = _places[ResultsList.SelectedIndex];
        double r = Radii[Math.Clamp(RadiusBox.SelectedIndex, 0, Radii.Length - 1)];
        var box = OsmImport.Box(p.Lat, p.Lon, r);
        _cts = new CancellationTokenSource(); Busy(true);
        var ct = _cts.Token;
        try
        {
            Status("Scaricamento da OpenStreetMap… (di solito 5-30 secondi)");
            var json = await OsmImport.Download(box, ct);
            Status($"Ricevuti {json.Length / 1024} kB: preparo i livelli…");
            var name = OsmImport.SafeFileName(p.Name.Split(',').Take(2).Aggregate((a, b) => a + " " + b));
            var outPath = Path.Combine(OsmImport.Folder, $"OSM_{name}_{DateTime.Now:yyyyMMdd_HHmm}.gpkg");
            var progress = new Progress<string>(Status);
            var res = await Task.Run(() =>
            {
                var layers = OsmImport.Parse(json, box, "OpenStreetMap");
                if (layers.Count == 0) throw new InvalidDataException("nella zona non ci sono dati utili");
                return OsmImport.WriteGpkg(outPath, layers, box, progress, ct);
            }, ct);
            Status($"Salvato {Path.GetFileName(res.Path)}: {res.Layers.Count(l => l.Features > 0)} livelli, {res.Layers.Sum(l => l.Features)} elementi.");
            _open?.Invoke(res.Path);
            Close();
        }
        catch (OperationCanceledException) { Status("Scaricamento annullato."); }
        catch (Exception ex) { Status("Non riuscito: " + ex.Message); }
        finally { _cts = null; if (IsVisible) Busy(false); }
    }
}
