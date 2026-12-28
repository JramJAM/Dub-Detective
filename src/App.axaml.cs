using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using System.Runtime.InteropServices;

namespace DubDetective;

public partial class App : Application
{
    private ResourceDictionary? palette;
    private ThemeVariant? preferred;
    internal bool Contrast { get; private set; }
    internal event Action? AppearanceChanged;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (PlatformSettings is { } prefs)
        {
            SetContrast(prefs.GetColorValues());
            prefs.ColorValuesChanged += (_, colors) => SetContrast(colors);
        }
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }

    [DllImport("user32.dll")]
    private static extern uint GetSysColor(int index);

    private static IBrush SystemColor(int index, IBrush fallback)
    {
        if (!OperatingSystem.IsWindows()) return fallback;
        uint rgb = GetSysColor(index);
        return new SolidColorBrush(Color.FromRgb((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16)));
    }

    internal void SetContrast(PlatformColorValues colors)
    {
        bool high = colors.ContrastPreference == ColorContrastPreference.High;
        if (!high && !Contrast) return;
        if (!Contrast) preferred = RequestedThemeVariant;
        Contrast = high;
        bool dark = colors.ThemeVariant == PlatformThemeVariant.Dark;
        RequestedThemeVariant = high ? dark ? ThemeVariant.Dark : ThemeVariant.Light : preferred;
        var paper = SystemColor(5, dark ? Brushes.Black : Brushes.White);
        var ink = SystemColor(8, dark ? Brushes.White : Brushes.Black);
        foreach (var key in new[] { "Workspace", "Surface", "Inset", "Muted", "Divider", "Issue", "Review",
                     "Error", "Clear", "DetailAccent", "SelectedRow", "SystemControlForegroundBaseHighBrush", "SystemControlHighlightAccentBrush",
                     "AccentButtonBackground", "AccentButtonForeground" })
        {
            if (!high) Resources.Remove(key);
            else Resources[key] = key is "Workspace" or "Surface" or "Inset" or "SelectedRow" or "AccentButtonForeground" ? paper : ink;
        }
        AppearanceChanged?.Invoke();
    }

    internal void SetAppearance(ThemeVariant choice)
    {
        if (Contrast) preferred = choice;
        else RequestedThemeVariant = choice;
    }

    internal void SetPalette(ResourceDictionary? next)
    {
        if (palette != null) Resources.MergedDictionaries.Remove(palette);
        palette = next;
        if (palette != null) Resources.MergedDictionaries.Add(palette);
    }
}
