using Avalonia.Controls;
using Avalonia.Platform.Storage;
using CicloDraft.IO;
using CicloDraft.Model;

namespace CicloDraft;

public partial class SharePackageWindow : Window
{
    readonly Project? _project;
    readonly GpkgData? _data;
    readonly string _name = "progetto";

    public SharePackageWindow() { InitializeComponent(); }

    public SharePackageWindow(Project p, GpkgData data, string name) : this()
    {
        _project = p; _data = data; _name = name;
        static string Mb(long b) => b < 1048576 ? $"{Math.Max(1, b / 1024)} KB" : $"{b / 1048576.0:0.0} MB".Replace('.', ',');
        long Size(string f) => File.Exists(f) ? new FileInfo(f).Length : 0;
        BaseSize.Text = Mb(Size(data.Path));
        var photos = p.Photos.Where(r => File.Exists(r.Path)).ToList();
        long all = photos.Sum(r => ProjectPackage.PhotoFiles(r.Path, true).Sum(Size));
        long clean = photos.Sum(r => Size(Path.ChangeExtension(r.Path, null) + ".senza_auto.png"));
        PhotosCheck.Content = $"Fotoinserimenti ({photos.Count})";
        PhotosSize.Text = photos.Count > 0 ? Mb(all - clean) : "";
        CleanSize.Text = clean > 0 ? Mb(clean) : "";
        PhotosCheck.IsEnabled = photos.Count > 0; PhotosCheck.IsChecked = photos.Count > 0;
        CleanCheck.IsEnabled = clean > 0; CleanCheck.IsChecked = clean > 0;
        PhotosCheck.IsCheckedChanged += (_, _) => CleanCheck.IsEnabled = PhotosCheck.IsChecked == true && clean > 0;
        int missing = p.Photos.Count - photos.Count;
        if (missing > 0) StatusText.Text = $"{missing} {(missing == 1 ? "foto non si trova" : "foto non si trovano")} sul computer e non {(missing == 1 ? "sarà inclusa" : "saranno incluse")}.";
        CloseBtn.Click += (_, _) => Close();
        ShareBtn.Click += async (_, _) => await Share();
    }

    public PackageOptions Options() => new() { Photos = PhotosCheck.IsChecked == true, CleanPhotos = PhotosCheck.IsChecked == true && CleanCheck.IsChecked == true };

    async Task Share()
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Condividi progetto", SuggestedFileName = _name + ProjectPackage.Ext, DefaultExtension = "ciclozip", ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("Progetto CicloDraft da condividere") { Patterns = new[] { "*.ciclozip" } } }
        });
        if (f?.TryGetLocalPath() is not { } path) return;
        await ShareTo(path);
    }

    public async Task<bool> ShareTo(string path)
    {
        if (_project == null || _data == null) return false;
        ShareBtn.IsEnabled = false;
        StatusText.Text = "Preparazione del pacchetto…";
        try
        {
            var o = Options();
            var r = await Task.Run(() => ProjectPackage.Create(path, _project, _data, _name, o));
            StatusText.Text = $"Salvato {Path.GetFileName(path)} ({r}). Chi lo riceve lo apre con File › Apri progetto.";
            return true;
        }
        catch (Exception ex) { StatusText.Text = "Non riesco a creare il pacchetto: " + ex.Message; return false; }
        finally { ShareBtn.IsEnabled = true; }
    }
}
