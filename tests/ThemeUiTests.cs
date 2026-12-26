using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace DubDetective.Tests;

internal static partial class Program
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    private static Color Ink(IBrush? brush) => ((ISolidColorBrush)brush!).Color;

    private static void CheckHeader(MainWindow window)
    {
        Rect Bounds(Control c) => new(c.TranslatePoint(default, window)!.Value, c.Bounds.Size);
        var title = Bounds(window.AppName);
        var mode = Bounds(window.AppearanceButton);
        var palette = Bounds(window.PaletteButton);
        Check(title.Right <= mode.Left && mode.Left - title.Right <= 18 && mode.Width >= 32 &&
              mode.Right <= palette.Left && palette.Left - mode.Right <= 4 &&
              palette.Right < Bounds(window.AddButton).Left && Bounds(window.ScanButton).Right <= window.Bounds.Width &&
              Math.Abs(mode.Center.Y - title.Center.Y) < 2, "Header alignment");
        Check(AutomationProperties.GetName(window.PaletteButton) == "Color themes" &&
              AutomationProperties.GetName(window.AppearanceButton)!.Contains("Switch to"), "Accessible names");
        Check(Bounds(window.LicenseTarget) == new Rect(0, 0, 8, 8), "Keep literal license corner");
    }

    private static void CaptureTheme(Window window, string? target, string name, int? height = null)
    {
        if (target == null) return;
        Check(window.ActualThemeVariant == ThemeVariant.Dark, "Dark sample required");
        window.UpdateLayout();
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, height ?? (int)window.Bounds.Height));
        bitmap.Render(window);
        using var stream = File.Open(Path.Combine(target, name + ".png"), FileMode.CreateNew, FileAccess.Write);
        bitmap.Save(stream, PngBitmapEncoderOptions.Default);
    }

    private static async Task TestPicker(MainWindow window, string profile, string? target)
    {
        var app = (App)Application.Current!;
        var style = window.Appearance;
        Check(style.Library.Selected == "system" && style.IsDark, "Start on desktop appearance");
        Click(window.AppearanceButton);
        Check(!style.IsDark && new ThemeLibrary(profile).Selected == "light" &&
            window.AppearanceIcon.Data == app.FindResource("SunIcon"), "Light mode and icon");
        Click(window.AppearanceButton);
        Check(style.IsDark && new ThemeLibrary(profile).Selected == "dark" &&
            window.AppearanceIcon.Data == app.FindResource("MoonIcon"), "Dark mode and icon");

        var path = Path.Combine(profile, "palette.json");
        var samples = new[]
        {
            ThemeLibraryTests.Sample("night", "Deep Ocean", true, "#0E1F2B", "#172F40", "#F0F9FF", "#67DBC9", "#204259"),
            ThemeLibraryTests.Sample("day", "Rose Garden", false, "#FCF1F3", "#FFFFFF", "#441A2C", "#95254B", "#F6DBE3"),
            ThemeLibraryTests.Sample("iris", "Evening Iris", true, "#211C33", "#302744", "#FBF6FF", "#C8B2FF", "#433461"),
            ThemeLibraryTests.Sample("field", "Sage", false, "#EDF4ED", "#FBFEFC", "#1E3328", "#346443", "#DCEBDD")
        };
        File.WriteAllText(path, JsonSerializer.Serialize(new { schemaVersion = 2, themes = samples }));
        Check(style.Library.Import(path).StartsWith("Added 4"), "Theme collection");
        Click(window.PaletteButton);
        await Task.Delay(280);
        var picker = window.OwnedWindows.OfType<ThemePicker>().Single();
        Button Choice(string name) => picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, name));
        Button Action(string name) => picker.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Content, name));
        Click(Choice("day"));
        Check(!style.IsDark && style.Library.Selected == "day", "Light preview");
        Click(Choice("night"));
        await Task.Delay(250);
        CaptureTheme(picker, target, "themes");
        Check(Choice("night").Classes.Contains("chosen") && style.IsDark && !style.UseMica &&
            Ink(window.Background) == Color.Parse("#0E1F2B") && Ink(picker.Background) == Ink(window.Background) &&
            Ink(Action("Done").Presenter!.Background) == Color.Parse("#67DBC9"), "Picker applies immediately");
        Click(Action("Add/remove themes"));
        await Task.Delay(140);
        Click(picker.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Remove")));
        Click(picker.GetVisualDescendants().OfType<Button>().First(b => Equals(b.Content, "Cancel") && b.IsVisible));
        Check(style.Library.Themes.Count == 4, "Cancel removal");
        Click(Action("Back"));
        await Task.Delay(140);
        Click(Choice("system"));
        Check(style.Library.Selected == "system" && app.RequestedThemeVariant == ThemeVariant.Default &&
            style.UseMica && new ThemeLibrary(profile).Selected == "system", "Reset to desktop");
        Click(Choice("night"));
        Click(Action("Done"));
        await Task.Delay(100);
        Check(Ink(window.AddButton.Presenter!.Background) == Color.Parse("#67DBC9"), "Active window accent restored");
        Click(window.AppearanceButton);
        Check(!style.IsDark && style.Library.Selected == "light" && style.Library.Themes.Count == 4, "Leave custom theme");
        foreach (string mode in new[] { "system", "light", "dark" })
        {
            style.Select(mode);
            app.Resources["SystemAccentColor"] = Colors.DarkOrchid;
            await Task.Delay(100);
            Check(Ink(window.AddButton.Presenter!.Background) == Colors.DarkOrchid, "Live Fluent accent " + mode);
            app.Resources.Remove("SystemAccentColor");
        }
        style.Select("night");
        app.SetContrast(new PlatformColorValues { ThemeVariant = PlatformThemeVariant.Light,
            ContrastPreference = ColorContrastPreference.High });
        Check(!window.AppearanceButton.IsEnabled && style.HighContrast && !style.IsDark && !window.Classes.Contains("custom"),
            "High contrast priority");
        app.SetContrast(new PlatformColorValues { ThemeVariant = PlatformThemeVariant.Light });
        Check(style.IsDark && Ink(window.Background) == Color.Parse("#0E1F2B") && window.AppearanceButton.IsEnabled,
            "Restore after contrast");
        Check(Appearance.Contrast(Ink(window.Foreground), Ink(window.Background)) >= 4.5, "Readable workspace");
        Console.WriteLine("PASS theme picker, variants, placement, local restoration, accent and high contrast");
    }

    private static async Task TestResults(MainWindow window, string? target)
    {
        Check(Ink(window.Sidebar.Background) == Color.Parse("#172F40") &&
              Ink(window.SearchBox.Background) == Color.Parse("#204259") &&
              Ink(window.StatusFilter.Background) == Ink(window.SearchBox.Background), "Results palette");
        int headerHeight = (int)window.Sidebar.TranslatePoint(default, window)!.Value.Y;
        Check(headerHeight is > 50 and < 100, "Only the header is in the capture");
        CaptureTheme(window, target, "header", headerHeight);
        window.StatusFilter.IsDropDownOpen = true;
        await Task.Delay(220);
        var item = (ComboBoxItem)window.StatusFilter.ContainerFromIndex(1)!;
        Check(Ink(item.Background) == Color.Parse("#172F40") &&
              Appearance.Contrast(Ink(item.Foreground), Ink(item.Background)) >= 4.5, "Readable status popup");
        window.StatusFilter.IsDropDownOpen = false;
        window.Appearance.Select("day");
        await Task.Delay(140);
        Check(Ink(window.Sidebar.Background) == Colors.White && Ink(window.SearchBox.Background) == Color.Parse("#F6DBE3"),
            "Switch custom colors on existing results");
    }
}
