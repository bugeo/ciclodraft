using Avalonia.Controls;
using CicloDraft.IO;

namespace CicloDraft;

/// <summary>Chiede se scaricare i modelli per «Rimuovi auto» e li scarica mostrando l'avanzamento. Restituisce la cartella (null = annullato).</summary>
public partial class ModelDownloadWindow : Window
{
    CancellationTokenSource? _cts;
    string? _dir;

    public ModelDownloadWindow()
    {
        InitializeComponent();
        static string Mb(long b) => $"{b / 1048576.0:0}";
        SubText.Text = $"Circa {Mb(ModelDownloader.TotalBytes)} MB, da scaricare una volta sola";
        InfoText.Text = "«Rimuovi auto» usa quattro reti neurali che lavorano sul computer, senza internet. " +
                        $"Si scaricano da GitHub nella cartella {ModelDownloader.TargetDir()}.";
        DownloadBtn.Click += async (_, _) => await Run();
        CancelBtn.Click += (_, _) => { if (_cts != null) _cts.Cancel(); else Close(null); };
        Closing += (_, _) => _cts?.Cancel();
    }

    async Task Run()
    {
        DownloadBtn.IsEnabled = false; Bar.IsVisible = true;
        _cts = new CancellationTokenSource();
        var prog = new Progress<(long done, long total, string file)>(p =>
        {
            Bar.Value = p.total > 0 ? (double)p.done / p.total : 0;
            StatusText.Text = $"{p.done / 1048576.0:0} di {p.total / 1048576.0:0} MB · {p.file}";
        });
        try
        {
            _dir = await ModelDownloader.Download(prog, _cts.Token);
            Close(_dir);
        }
        catch (OperationCanceledException) { StatusText.Text = "Download interrotto. I file già scaricati restano: la prossima volta riprende da lì."; Reset(); }
        catch (Exception ex) { StatusText.Text = "Non riesco a scaricare i modelli: " + ex.Message + " Controlla la connessione e riprova."; Reset(); }
    }

    void Reset() { _cts = null; DownloadBtn.IsEnabled = true; DownloadBtn.Content = "Riprova"; }
}
