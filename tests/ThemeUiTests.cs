using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.Input;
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
        Check(title.Right <= Bounds(window.AddButton).Left && Bounds(window.ScanButton).Right <= mode.Left && mode.Width >= 26 &&
              mode.Right <= palette.Left && palette.Left - mode.Right <= 4 &&
              palette.Right <= window.Bounds.Width &&
              Math.Abs(mode.Center.Y - title.Center.Y) < 2, "Header alignment");
        Check(AutomationProperties.GetName(window.PaletteButton) == "Color themes" &&
              AutomationProperties.GetHelpText(window.AppearanceButton)!.Contains("Shift-click"), "Accessible names");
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

    private static async Task TestPicker(MainWindow window, string profile, string defaults, string? target, bool native)
    {
        var app = (App)Application.Current!;
        var style = window.Appearance;
        Check(style.Library.Selected == null && style.Library.Mode == AppAppearance.System && style.IsDark, "Start on desktop appearance");
        Click(window.AppearanceButton);
        Check(!style.IsDark && new PaletteLibrary(profile, defaults).Mode == AppAppearance.Light &&
            window.AppearanceIcon.Data == app.FindResource("SunIcon"), "Light mode and icon");
        Click(window.AppearanceButton);
        Check(style.IsDark && new PaletteLibrary(profile, defaults).Mode == AppAppearance.Dark &&
            window.AppearanceIcon.Data == app.FindResource("MoonIcon"), "Dark mode and icon");

        int installed = style.Library.Themes.Count;
        var path = Path.Combine(profile, "palette.json");
        var samples = new[]
        {
            ThemeLibraryTests.Sample("night", "Deep Ocean", true, "#0E1F2B", "#172F40", "#F0F9FF", "#67DBC9", "#204259"),
            ThemeLibraryTests.Sample("day", "Rose Garden", false, "#FCF1F3", "#FFFFFF", "#441A2C", "#95254B", "#F6DBE3"),
            ThemeLibraryTests.Sample("iris", "Evening Iris", true, "#211C33", "#302744", "#FBF6FF", "#C8B2FF", "#433461"),
            ThemeLibraryTests.Sample("field", "Sage", false, "#EDF4ED", "#FBFEFC", "#1E3328", "#346443", "#DCEBDD")
        };
        File.WriteAllText(path, JsonSerializer.Serialize(new { schemaVersion = 2, themes = samples }));
        Click(window.PaletteButton);
        await Task.Delay(280);
        var picker = window.OwnedWindows.OfType<ThemePicker>().Single();
        Check(picker.Cards.Count == 1 + style.Library.CreatePreviews(true).Count && picker.Cards[0].Preview == null &&
            picker.Cards.Skip(1).All(c => c.Toggle != null && c.Preview!.Current.Dark), "linked dark preview cards");
        if (!native)
        {
            double width = picker.Width;
            picker.Width = 390;
            await Task.Delay(100);
            Check(picker.Columns == 1 && picker.Manage.Bounds.Width > 0, "narrow picker");
            picker.Width = width;
            await Task.Delay(100);
            Check(picker.Columns == 3, "wide picker");
        }
        var first = picker.Cards[1];
        var darkId = first.Preview!.Current.Id;
        var lightId = first.Preview.Alternate!.Id;
        Color SampleAction()
        {
            var label = first.Sample.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "Scan library");
            return Ink(((Border)label.Parent!).Background);
        }
        Check(SampleAction() == first.Preview.Current["primaryAction"], "Dark scan preview");
        if (native) Click(first.Toggle!);
        else
        {
            first.Toggle!.Focus();
            picker.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
            picker.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        }
        Check(SampleAction() == first.Preview.Current["primaryAction"] &&
            SampleAction() != first.Preview.Alternate!["primaryAction"], "Scan preview follows the candidate");
        Check(first.Preview.Current.Id == lightId && style.Library.Selected == null && style.IsDark, "preview only");
        Click(first.Option);
        Check(!style.IsDark && first.Check.IsVisible && style.Library.Selected?.Id == lightId, "apply visible partner");
        Click(first.Toggle!);
        Check(!first.Check.IsVisible && !style.IsDark && new PaletteLibrary(profile, defaults).Selected?.Id == lightId,
            "preview hides check without modifying saved choice");
        Click(first.Option);
        await Task.Delay(300);
        CaptureTheme(picker, target, "themes");
        Click(picker.Done);
        await Task.Delay(100);
        Click(window.AppearanceButton);
        Check(!style.IsDark && style.Library.Selected?.Id == lightId, "switch to linked light");
        Click(window.AppearanceButton);
        Check(style.IsDark && style.Library.Selected?.Id == darkId, "switch to linked dark");
        if (!native)
        {
            var point = window.AppearanceButton.TranslatePoint(new Point(8, 8), window)!.Value;
            foreach (var button in new[] { MouseButton.Right, MouseButton.Left })
            {
                style.Library.Select(lightId);
                var flags = button == MouseButton.Left ? RawInputModifiers.Shift : RawInputModifiers.None;
                window.MouseMove(point, flags);
                window.MouseDown(point, button, flags);
                window.MouseUp(point, button, flags);
                Check(style.Library.Selected == null && style.Library.Mode == AppAppearance.System, "reset " + button);
            }
        }

        style.Library.Switch(AppAppearance.Dark);
        var original = File.ReadAllBytes(defaults);
        File.Delete(defaults);
        Click(window.PaletteButton);
        await Task.Delay(180);
        var empty = window.OwnedWindows.OfType<ThemePicker>().Single();
        Check(empty.Cards.Count == 1 && empty.Cards[0].Preview == null && !File.Exists(defaults) &&
            !File.Exists(style.Library.PalettePath) && style.IsDark, "picker reopen reads missing files independently");
        Click(empty.Done);
        await Task.Delay(100);
        File.WriteAllBytes(defaults, original);
        Click(window.PaletteButton);
        await Task.Delay(200);
        picker = window.OwnedWindows.OfType<ThemePicker>().Single();
        void KeyOn(Button button, Key key) => button.RaiseEvent(new KeyEventArgs
            { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        KeyOn(picker.Cards[0].Option, Key.Down);
        Check(style.Library.Selected?.Id == darkId, "keyboard selects first palette");
        KeyOn(picker.Cards[1].Option, Key.End);
        Check(picker.Cards[^1].Check.IsVisible, "End selects last palette");
        KeyOn(picker.Cards[^1].Option, Key.Home);
        Check(picker.Cards[0].Check.IsVisible, "Home selects System Default");
        Click(picker.Cards[1].Toggle!);
        string preview = picker.Cards[1].Preview!.Current.Id;
        Click(picker.Manage);
        await Task.Delay(160);
        var manager = picker.Manager!;
        Check(manager.Rows.Children.Count == installed, "Manage individual variants");
        await manager.Import(path);
        Check(manager.Status.Text!.StartsWith("Added 4") && manager.Rows.Children.Count == installed + 4, "Add themes");
        Button Remove(string id) => manager.GetVisualDescendants().OfType<Button>().Single(b => Equals(b.Tag, id));
        Click(Remove("iris"));
        Click(manager.Cancel);
        Check(style.Library.Themes.Count == installed + 4, "Cancel removal");
        Click(Remove("iris"));
        Click(manager.Remove);
        Check(style.Library.Themes.Count == installed + 3, "Confirm removal");
        Click(manager.Dismiss);
        await Task.Delay(160);
        Check(picker.Cards[1].Preview!.Current.Id == preview, "preserve manual preview through edits");
        Button Choice(string name) => picker.Cards.Single(c => c.Preview?.Current.Id == name).Option;
        Click(Choice("day"));
        Check(!style.IsDark && style.Library.Selected?.Id == "day", "Light preview");
        Click(Choice("night"));
        await Task.Delay(250);
        Check(Choice("night").Classes.Contains("chosen") && style.IsDark && !style.UseMica &&
            Ink(window.Background) == Color.Parse("#0E1F2B") && Ink(picker.Background) == Ink(window.Background) &&
            Ink(picker.Done.Presenter!.Background) == Color.Parse("#67DBC9"), "Picker applies immediately");
        Click(picker.Cards[0].Option);
        Check(style.Library.Selected == null && app.RequestedThemeVariant == ThemeVariant.Default &&
            style.UseMica && new PaletteLibrary(profile, defaults).Mode == AppAppearance.System, "Reset to desktop");
        Click(Choice("night"));
        Click(picker.Done);
        await Task.Delay(100);
        Check(Ink(window.AddButton.Presenter!.Background) == Color.Parse("#67DBC9"), "Active window accent restored");
        Click(window.AppearanceButton);
        Check(!style.IsDark && style.Library.Mode == AppAppearance.Light && style.Library.Themes.Count == installed + 3, "Leave custom theme");
        foreach (var mode in Enum.GetValues<AppAppearance>())
        {
            style.Library.Switch(mode);
            app.Resources["SystemAccentColor"] = Colors.DarkOrchid;
            await Task.Delay(100);
            Check(Ink(window.AddButton.Presenter!.Background) == Colors.DarkOrchid, "Live Fluent accent " + mode);
            app.Resources.Remove("SystemAccentColor");
        }
        style.Library.Select("night");
        app.SetContrast(new PlatformColorValues { ThemeVariant = PlatformThemeVariant.Light,
            ContrastPreference = ColorContrastPreference.High });
        Check(window.AppearanceButton.IsEnabled && style.HighContrast && !style.IsDark && !window.Classes.Contains("custom"),
            "High contrast priority");
        app.SetContrast(new PlatformColorValues { ThemeVariant = PlatformThemeVariant.Light });
        Check(style.IsDark && Ink(window.Background) == Color.Parse("#0E1F2B") && window.AppearanceButton.IsEnabled,
            "Restore after contrast");
        Check(Appearance.Contrast(Ink(window.Foreground), Ink(window.Background)) >= 4.5, "Readable workspace");
        Console.WriteLine("PASS theme picker, variants, placement, local restoration, accent and high contrast");
    }

    private static async Task TestResults(MainWindow window, string? target)
    {
        Check(Ink(window.FilterBar.Background) == Color.Parse("#172F40") &&
              Ink(window.SearchBox.Background) == Color.Parse("#204259") &&
              Ink(window.StatusFilter.Background) == Ink(window.SearchBox.Background), "Results palette");
        int headerHeight = (int)window.FilterBar.TranslatePoint(default, window)!.Value.Y;
        Check(headerHeight is > 30 and < 60, "Only the header is in the capture");
        CaptureTheme(window, target, "header", headerHeight);
        window.StatusFilter.IsDropDownOpen = true;
        await Task.Delay(220);
        var item = (ComboBoxItem)window.StatusFilter.ContainerFromIndex(1)!;
        Check(Ink(item.Background) == Color.Parse("#172F40") &&
              Appearance.Contrast(Ink(item.Foreground), Ink(item.Background)) >= 4.5, "Readable status popup");
        window.StatusFilter.IsDropDownOpen = false;
        window.Appearance.Library.Select("day");
        await Task.Delay(140);
        Check(Ink(window.FilterBar.Background) == Colors.White && Ink(window.SearchBox.Background) == Color.Parse("#F6DBE3"),
            "Switch custom colors on existing results");
    }
}
