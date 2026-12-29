using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace DubDetective;

// Keep the miniature independent of the active palette and the user's library.
internal sealed class ThemeSample : StackPanel
{
    internal ThemeSample()
    {
        Height = 140;
        Spacing = 9;
        Margin = new Thickness(0, 0, 0, 6);
        IsHitTestVisible = false;
    }

    internal void Show(AppPalette theme)
    {
        Children.Clear();
        var strip = new UniformGrid { Rows = 1, ColumnSpacing = 4 };
        var outline = new SolidColorBrush(Color.FromArgb(150, 133, 140, 153));
        foreach (var color in theme.Swatches)
            strip.Children.Add(new Border
            {
                Background = new SolidColorBrush(color), Height = 15, CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1), BorderBrush = outline
            });
        var row = new DockPanel();
        var action = new Border
        {
            Background = new SolidColorBrush(theme["primaryAction"]), CornerRadius = new CornerRadius(5),
            Padding = new Thickness(16, 7),
            Child = new TextBlock
            {
                Text = "Scan library", FontWeight = FontWeight.SemiBold, FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = new SolidColorBrush(Appearance.Readable(theme, "onPrimaryAction", theme["primaryAction"]))
            }
        };
        DockPanel.SetDock(action, Dock.Right);
        row.Children.Add(action);
        row.Children.Add(new Border
        {
            Background = new SolidColorBrush(theme["surface"]), CornerRadius = new CornerRadius(5),
            Margin = new Thickness(0, 0, 8, 0),
            Child = new PathIcon
            {
                Data = (Geometry)Application.Current!.FindResource("Audio")!,
                HorizontalAlignment = HorizontalAlignment.Center, Width = 26, Height = 26,
                Foreground = new SolidColorBrush(Appearance.Readable(theme, "primaryText", theme["surface"]))
            }
        });
        Children.Add(new Border
        {
            Background = new SolidColorBrush(theme["appBackground"]), CornerRadius = new CornerRadius(6),
            Child = row, Height = 116, Padding = new Thickness(14, 28)
        });
        Children.Add(strip);
    }
}
