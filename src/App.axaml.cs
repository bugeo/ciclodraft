using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace CicloDraft;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainWindow();
            desktop.MainWindow = main;
            // file aperto con doppio clic (Windows) o passato sulla riga di comando: .ciclo, .ciclozip, .gpkg
            if (desktop.Args is { Length: > 0 } a && File.Exists(a[0]))
            {
                var f = a[0];
                main.Opened += async (_, _) => await main.OpenFile(f);
            }
            // Mac: i file aperti dal Finder arrivano come evento
            if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime act)
                act.Activated += async (_, e) =>
                {
                    if (e is FileActivatedEventArgs fa)
                        foreach (var item in fa.Files)
                            if (item.TryGetLocalPath() is { } p) { await main.OpenFile(p); break; }
                };
            FileAssociations.Register();
        }
        base.OnFrameworkInitializationCompleted();
    }
}
