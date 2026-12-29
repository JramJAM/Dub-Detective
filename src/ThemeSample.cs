using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DubDetective;

// A fixed, fictional album. Only the candidate theme can affect this drawing.
internal sealed class ThemeSample : Control
{
    private static readonly Geometry Mountains = Geometry.Parse("M0,32 L11,21 18,26 29,18 36,27 52,12 70,29 83,18 100,25 V51 H0 Z");
    private static readonly Geometry Ridge = Geometry.Parse("M0,31 L16,23 24,26 37,12 55,28 63,24 80,34 100,29 V39 H0 Z");
    private static readonly Geometry Shore = Geometry.Parse("M0,35 L8,32 18,36 33,39 46,40 29,43 17,44 45,46 55,51 H0 Z M100,35 L84,39 72,39 81,43 94,43 82,46 68,51 H100 Z");
    private AppPalette? palette;

    internal ThemeSample()
    {
        Height = 140;
        Margin = new Thickness(0, 0, 0, 6);
        IsHitTestVisible = false;
    }

    internal void Show(AppPalette theme)
    {
        palette = theme;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (palette is not { } theme || Bounds.Width <= 0) return;
        double scale = Math.Min(Bounds.Width / 288, 1);
        double width = Bounds.Width / scale;
        SolidColorBrush Ink(string role) => new(theme[role]);
        SolidColorBrush Swatch(string key) => new(Color.Parse(theme.Swatch(key)));
        void Box(string role, double x, double y, double w, double h, double radius = 3, string? edge = null) =>
            context.DrawRectangle(Ink(role), edge == null ? null : new Pen(Ink(edge)), new Rect(x, y, w, h), radius, radius);
        void Text(string text, double x, double y, double size, string role, bool bold = false)
        {
            var face = new Typeface(FontFamily.Default, FontStyle.Normal, bold ? FontWeight.Bold : FontWeight.Normal);
            var caption = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, Ink(role));
            context.DrawText(caption, new Point(x, y));
        }

        using (context.PushTransform(Matrix.CreateScale(scale, scale)))
        {
            Box("appBackground", .5, .5, width - 1, 115, 6, "controlBorder");
            Box("navigationBackground", 1, 1, 68, 114, 5);
            Text("Gallery", 10, 8, 12, "navigationText", true);
            Text("Library", 11, 33, 10, "navigationText");
            Box("selectedBackground", 6, 50, 58, 19);
            Text("Albums", 11, 53, 10, "selectedForeground", true);
            Text("Favorites", 11, 76, 10, "navigationText");
            Text("Edit album", 76, 6, 12, "primaryText", true);
            Box("successBackground", width - 65, 5, 57, 16, 8);
            Text("Synced", width - 54, 7, 9, "successForeground");
            Box("surface", 75, 27, width - 82, 81, 4, "decorativeBorder");

            using (context.PushTransform(Matrix.CreateTranslation(80, 33)))
            using (context.PushTransform(Matrix.CreateScale((width - 188) / 100, 69d / 51)))
            {
                var sky = new LinearGradientBrush
                {
                    StartPoint = RelativePoint.TopLeft, EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops =
                    {
                        new GradientStop(theme["alternateSurface"], 0),
                        new GradientStop(Swatch("s4").Color, .45),
                        new GradientStop(theme["graphicAccent"], .68),
                        new GradientStop(Swatch("s1").Color, 1)
                    }
                };
                context.DrawRectangle(sky, null, new Rect(0, 0, 100, 51));
                context.DrawEllipse(Ink("graphicAccent"), null, new Point(68, 13), 6, 5);
                context.DrawGeometry(Swatch("s4"), null, Mountains);
                context.DrawGeometry(Swatch("s5"), null, Ridge);
                context.DrawGeometry(Swatch("s2"), null, Shore);
            }
            Text("Album name", width - 103, 34, 9, "secondaryText", true);
            Box("inputBackground", width - 103, 49, 90, 18, 3, "inputBorder");
            Text("Weekend away", width - 98, 52, 9, "inputText");
            Box("secondaryAction", width - 103, 80, 45, 20, 3, "controlBorder");
            Text("Cancel", width - 96, 84, 9, "onSecondaryAction");
            Box("primaryAction", width - 53, 80, 40, 20);
            Text("Save", width - 45, 84, 9, "onPrimaryAction", true);
        }

        double step = (Bounds.Width + 3) / ThemeFile.Swatches.Count;
        if (step <= 4) return;
        var border = new Pen(new SolidColorBrush(Color.FromArgb(150, 133, 140, 153)));
        foreach (var (i, key) in ThemeFile.Swatches.Index())
            context.DrawRectangle(Swatch(key), border, new Rect(i * step + .5, 125, step - 4, 14), 3, 3);
    }
}
