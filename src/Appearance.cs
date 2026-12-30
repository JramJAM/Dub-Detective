using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Styling;

namespace DubDetective;

internal sealed class Appearance : IDisposable
{
    private readonly App app = (App)Application.Current!;
    internal PaletteLibrary Library { get; }
    public event Action? Changed;
    public bool HighContrast => app.Contrast;
    public bool IsDark => app.ActualThemeVariant == ThemeVariant.Dark;
    public bool UseMica => !HighContrast && Library.Selected == null;
    public string? Warning => Library.Warning;

    private readonly Window main;
    private readonly ThemeFade fade = new();
    private bool changing;

    public Appearance(Window main, string directory, string? defaultPath)
    {
        this.main = main;
        Library = new PaletteLibrary(directory, defaultPath);
        Library.AppearanceChanging += BeginChange;
        Library.Changed += LibraryChanged;
        app.ActualThemeVariantChanged += VariantChanged;
        app.AppearanceChanged += ContrastChanged;
        if (Library.Selected != null || Library.Mode != AppAppearance.System) Apply();
    }

    private void BeginChange()
    {
        changing = true;
        if (!HighContrast) fade.Start(main);
    }

    private void LibraryChanged()
    {
        if (changing) Apply();
        else Changed?.Invoke();
    }

    public async Task ShowDialogAsync(Window owner, Window dialog)
    {
        var layer = OverlayLayer.GetOverlayLayer(owner);
        var scrim = new Border { IsHitTestVisible = false };
        void Dim()
        {
            scrim.Width = owner.Bounds.Width;
            scrim.Height = owner.Bounds.Height;
            var palette = HighContrast ? null : Library.Selected;
            scrim.Background = palette == null ? null : new SolidColorBrush(palette["modalScrim"], palette.ScrimOpacity);
        }
        void Resize(object? sender, SizeChangedEventArgs e) => Dim();
        Dim();
        layer?.Children.Add(scrim);
        owner.SizeChanged += Resize;
        Changed += Dim;
        try { await dialog.ShowDialog(owner); }
        finally
        {
            Changed -= Dim;
            owner.SizeChanged -= Resize;
            layer?.Children.Remove(scrim);
        }
    }

    private void VariantChanged(object? sender, EventArgs e)
    {
        if (!changing) Changed?.Invoke();
    }

    private void ContrastChanged()
    {
        fade.Stop();
        Apply();
    }

    private void Apply()
    {
        changing = true;
        var theme = Library.Selected;
        app.SetAppearance(theme != null ? theme.Dark ? ThemeVariant.Dark : ThemeVariant.Light : Library.Mode switch
        {
            AppAppearance.Light => ThemeVariant.Light,
            AppAppearance.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        });
        app.SetPalette(HighContrast || theme == null ? null : BrushesFor(theme));
        changing = false;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        fade.Stop();
        Library.AppearanceChanging -= BeginChange;
        Library.Changed -= LibraryChanged;
        app.ActualThemeVariantChanged -= VariantChanged;
        app.AppearanceChanged -= ContrastChanged;
        app.SetPalette(null);
    }

    private static double Luminance(Color color)
    {
        static double Linear(byte value)
        {
            double c = value / 255d;
            return c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        }
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    internal static double Contrast(Color a, Color b)
    {
        double ratio = (Luminance(a) + .05) / (Luminance(b) + .05);
        return Math.Max(ratio, 1 / ratio);
    }

    // A Theme Builder export can assign the same swatch to the label and
    // background. Keep the imported mappings intact and adapt only rendering.
    internal static Color Readable(AppPalette theme, string role, Color fill)
    {
        if (Contrast(theme[role], fill) >= 4.5) return theme[role];
        Color best = theme.Swatches.MaxBy(color => Contrast(color, fill));
        if (Contrast(best, fill) >= 4.5) return best;
        return Contrast(Colors.Black, fill) >= 4.5 ? Colors.Black : Colors.White;
    }

    private static ResourceDictionary BrushesFor(AppPalette t)
    {
        var resources = new ResourceDictionary();
        void Set(Color color, params string[] keys)
        {
            var brush = new SolidColorBrush(color);
            foreach (string key in keys) resources[key] = brush;
        }

        Color surface = t["surface"];
        Color ink = Readable(t, "primaryText", surface);
        Color Paper(string role) => Contrast(t[role], ink) >= 4.5 ? t[role] : surface;
        Color page = Paper("appBackground"), canvas = Paper("alternateSurface"), selection = Paper("selectedBackground");
        Color Detail(string role, double threshold = 4.5) =>
            new[] { surface, canvas, page, selection }.All(c => Contrast(t[role], c) >= threshold) ? t[role] : ink;
        Color focus = Detail("focusIndicator", 3);
        Color accent = Detail("selectedBorder", 3);
        Set(page, "Workspace", "SystemRegionBrush");
        Set(surface, "Surface", "SystemControlBackgroundAltHighBrush");
        Set(canvas, "Inset");
        Set(selection, "SelectedRow");
        Set(Readable(t, "selectedForeground", selection), "SelectedText");
        Set(ink, "SystemControlForegroundBaseHighBrush", "SystemControlPageTextBaseHighBrush");
        Set(Detail("secondaryText"), "Muted", "SystemControlDescriptionTextForegroundBrush");
        Set(t["decorativeBorder"], "Divider");
        Set(Detail("warningForeground"), "Review");
        Set(Detail("errorForeground"), "Error", "Issue");
        Set(Detail("successForeground"), "Clear");
        Set(Detail("selectedBorder"), "DetailAccent");
        Set(accent, "SystemControlHighlightAccentBrush", "SystemControlForegroundAccentBrush",
            "SystemControlBackgroundAccentBrush");
        Set(focus, "SystemControlFocusVisualPrimaryBrush");
        Set(surface, "SystemControlFocusVisualSecondaryBrush");

        void Pair(string prefix, string state, string fillRole, string textRole, Color border)
        {
            Color fill = t[fillRole];
            Set(fill, prefix + "Background" + state);
            Set(Readable(t, textRole, fill), prefix + "Foreground" + state);
            Set(border, prefix + "BorderBrush" + state);
        }
        foreach (string control in new[] { "Button", "AccentButton" })
        {
            if (control == "AccentButton")
                Pair(control, "", "primaryAction", "onPrimaryAction", t["primaryAction"]);
            else Pair(control, "", "secondaryAction", "onSecondaryAction", t["controlBorder"]);
            Pair(control, "PointerOver", "primaryHover", "onPrimaryHover", focus);
            Pair(control, "Pressed", "primaryPressed", "onPrimaryPressed", focus);
            Pair(control, "Disabled", "surface", "disabledText", t["decorativeBorder"]);
        }
        foreach (string state in new[] { "", "PointerOver", "Pressed" })
        {
            Pair("ComboBox", state, "inputBackground", "inputText", state == "" ? t["inputBorder"] : focus);
            Pair("ComboBoxItem", "Selected" + state, "selectedBackground", "selectedForeground", accent);
            Pair("ComboBoxItem", state, state == "" ? "elevatedSurface" : "primaryHover",
                state == "" ? "primaryText" : "onPrimaryHover", t["controlBorder"]);
            Pair("MenuFlyoutItem", state, state == "" ? "elevatedSurface" : "primaryHover",
                state == "" ? "primaryText" : "onPrimaryHover", t["controlBorder"]);
        }
        foreach (string state in new[] { "", "PointerOver", "Focused", "Disabled" })
        {
            Pair("TextControl", state, "inputBackground", "inputText", state == "" ? t["inputBorder"] : focus);
            Set(Readable(t, "placeholder", t["inputBackground"]), "TextControlPlaceholderForeground" + state);
        }
        Set(Readable(t, "inputText", t["inputBackground"]), "ComboBoxDropDownGlyphForeground",
            "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxForegroundFocused", "TextControlButtonForeground");
        Set(t["inputBackground"], "ComboBoxBackgroundUnfocused");
        Set(t["elevatedSurface"], "ComboBoxDropDownBackground", "ToolTipBackground", "MenuFlyoutPresenterBackground");
        Set(Readable(t, "primaryText", t["elevatedSurface"]), "ToolTipForeground");
        Set(t["controlBorder"], "ComboBoxDropDownBorderBrush", "ToolTipBorderBrush", "MenuFlyoutPresenterBorderBrush");
        Set(Detail("secondaryText", 3), "ScrollBarForeground", "ScrollBarPanningThumbBackground");
        Set(accent, "ScrollBarThumbFillPointerOver", "ScrollBarThumbFillPressed");
        return resources;
    }
}
