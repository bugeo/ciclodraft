using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using CicloDraft.Model;

namespace CicloDraft;

/// <summary>«Filtra elementi»: un popup con i tipi usati nel progetto, ognuno con il suo flag di visibilità.</summary>
public partial class MainWindow
{
    async Task ShowTypeFilter()
    {
        var p = _ed.Project;
        var types = p.Elements.Select(e => e.Type).Distinct()
            .OrderBy(Element.TypeLabel, System.StringComparer.Create(new System.Globalization.CultureInfo("it-IT"), true)).ToList();
        var dlg = new Window { Title = "Filtra elementi", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var list = new StackPanel { Spacing = 2 };
        var checks = new List<(ElementType t, CheckBox c)>();
        bool busy = false;
        foreach (var t in types)
        {
            int n = p.Elements.Count(e => e.Type == t);
            var c = new CheckBox { IsChecked = !p.HiddenTypes.Contains(t), Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8, Children =
                {
                    new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = Brush.Parse(Controls.MapCanvas.Hex(t)), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = Element.TypeLabel(t), VerticalAlignment = VerticalAlignment.Center },
                    new TextBlock { Text = $"({n})", Foreground = (IBrush)this.FindResource("TextTertiary")!, VerticalAlignment = VerticalAlignment.Center }
                }
            } };
            var tt = t;
            c.IsCheckedChanged += (_, _) => { if (!busy) { _ed.SetTypesVisible(new[] { tt }, c.IsChecked == true); UpdateFilterBtn(); } };
            checks.Add((t, c)); list.Children.Add(c);
        }
        void All(bool on)
        {
            busy = true; foreach (var (_, c) in checks) c.IsChecked = on; busy = false;
            _ed.SetTypesVisible(types, on); UpdateFilterBtn();
        }
        var hideAll = new Button { Content = "Nascondi tutti", HorizontalContentAlignment = HorizontalAlignment.Center };
        var showAll = new Button { Content = "Mostra tutti", HorizontalContentAlignment = HorizontalAlignment.Center };
        hideAll.Click += (_, _) => All(false); showAll.Click += (_, _) => All(true);
        var close = new Button { Content = "Chiudi", MinWidth = 96, HorizontalContentAlignment = HorizontalAlignment.Center, IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        close.Classes.Add("primary");
        close.Click += (_, _) => dlg.Close();
        dlg.Content = new Border
        {
            Padding = new Thickness(24, 20), MinWidth = 320,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = "Filtra elementi", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    types.Count == 0
                        ? new TextBlock { Text = "Il progetto non ha ancora elementi.", Foreground = (IBrush)this.FindResource("TextSecondary")! }
                        : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { hideAll, showAll } },
                    new ScrollViewer { MaxHeight = 460, Content = list },
                    close
                }
            }
        };
        await dlg.ShowDialog(this);
    }

    /// <summary>Con qualche tipo spento il pulsante lo dice: «Filtra elementi (3 nascosti)».</summary>
    void UpdateFilterBtn()
    {
        int h = _ed.Project.HiddenTypes.Count(t => _ed.Project.Elements.Any(e => e.Type == t));
        FilterTypesText.Text = h == 0 ? "Filtra elementi" : $"Filtra elementi ({h} nascost{(h == 1 ? "o" : "i")})";
        FilterTypesBtn.Foreground = h > 0 ? (IBrush)this.FindResource("AccentBrush")! : (IBrush)this.FindResource("TextPrimary")!;
    }
}
