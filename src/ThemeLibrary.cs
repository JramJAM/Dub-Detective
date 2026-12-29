// SPDX-FileCopyrightText: 2026 JramJAM
// SPDX-License-Identifier: LicenseRef-MIT-Plus-Commons-Clause-1.0
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace DubDetective;

internal static class AppearanceTransition
{
    internal const int DurationMs = 200;
}

// A read-only view over a validated local copy, never an editable theme draft.
internal sealed class AppPalette(JsonObject theme)
{
    internal string Id { get; } = theme["id"]!.GetValue<string>();
    internal string? PairedThemeId { get; } = theme["pairedThemeId"]?.GetValue<string>();
    internal string Name { get; } = theme["name"]!.GetValue<string>();
    internal string Description { get; } = theme["description"]?.GetValue<string>() ?? "";
    internal bool Dark { get; } = theme["appearance"]!.GetValue<string>() == "dark";
    internal string Mode => Dark ? "Dark" : "Light";
    internal double ScrimOpacity { get; } = double.Parse(theme["scrimOpacity"]?.ToString() ??
        "0.48", CultureInfo.InvariantCulture);
    internal Avalonia.Media.Color this[string role] => Avalonia.Media.Color.Parse(Color(role));
    internal IEnumerable<Avalonia.Media.Color> Swatches => ThemeFile.Swatches.Select(k => Avalonia.Media.Color.Parse(Swatch(k)));
    internal string Swatch(string key) => theme["swatches"]![key]!.GetValue<string>();
    internal string Color(string role) => Swatch(theme["roles"]![role]!.GetValue<string>());
}

// Each open picker owns these previews. Only selecting a card changes the library.
internal sealed class PalettePreview(AppPalette current, AppPalette? alternate, int libraryIndex)
{
    private bool? appDark;
    private int LibraryIndex { get; } = libraryIndex;
    internal AppPalette Current => current;
    internal AppPalette? Alternate => alternate;
    internal bool ChangesName => alternate != null && current.Name != alternate.Name;
    internal string ToggleHelp => alternate == null ? "" :
        $"Preview {alternate.Name} ({alternate.Mode}). Select the card to apply it.";

    internal void Toggle()
    {
        if (alternate != null) (current, alternate) = (alternate, current);
    }

    // Repeated notifications in the same mode must leave a manual preview alone.
    internal bool FollowMode(bool dark)
    {
        if (appDark == dark) return false;
        appDark = dark;
        if (alternate == null || current.Dark == dark) return false;
        Toggle();
        return true;
    }

    internal bool HasOverride(bool dark) => appDark == dark && alternate != null && current.Dark != dark;

    // The System Default card has no preview. Equal names keep their library
    // order even after switching between partners with different names.
    internal static int Compare(PalettePreview? left, PalettePreview? right)
    {
        if (left == right) return 0;
        if (left == null) return -1;
        if (right == null) return 1;
        int byName = StringComparer.CurrentCultureIgnoreCase.Compare(left.Current.Name, right.Current.Name);
        return byName != 0 ? byName : left.LibraryIndex.CompareTo(right.LibraryIndex);
    }
}

internal enum AppAppearance { System, Light, Dark }

internal sealed partial class PaletteLibrary
{
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "app", "assets", "JAM Themes.json");
    internal string PalettePath { get; }
    private readonly string preference;
    private JsonObject document = new() { ["themes"] = new JsonArray() };
    private byte[]? original, savedPreference;
    private string? unavailable, preferenceWarning, defaultsWarning;
    internal IReadOnlyList<AppPalette> Themes { get; private set; } = [];
    internal AppPalette? Selected { get; private set; }
    internal AppAppearance Mode { get; private set; }
    internal string? Warning => unavailable ?? preferenceWarning ?? defaultsWarning;
    internal string CurrentName => Selected?.Name ?? Mode switch
    {
        AppAppearance.Light => "Light mode",
        AppAppearance.Dark => "Dark mode",
        _ => "System Default"
    };
    // Capture the current display before Changed restyles any windows.
    // Library-only changes (such as imports) should not start a transition.
    internal event Action? AppearanceChanging;
    internal event Action? Changed;

    // The directory is the migration boundary. Neither the old appearance.dat
    // (which also stored imported themes) nor legacy JSON is ever overwritten.
    internal PaletteLibrary(string directory)
    {
        string folder = Path.Combine(directory, "palettes-v1");
        PalettePath = Path.Combine(folder, "color-themes.json");
        preference = Path.Combine(folder, "appearance.dat");
        try
        {
            FileAccessPolicy.RejectLink(directory);
            FileAccessPolicy.RejectLink(folder);
            if (Path.Exists(PalettePath)) document = ThemeFile.Read(PalettePath, out original);
        }
        catch (Exception ex) when (FileError(ex))
        {
            unavailable = "Cannot read saved color themes. Check color-themes.json in the settings folder and restart.";
            return;
        }
        try
        {
            LoadDefaults();
            if (original == null)
            {
                // Carry forward only a built-in mode on the first upgrade.
                if (!Path.Exists(preference))
                {
                    Mode = ThemeStorage.LegacyMode(Path.Combine(directory, "appearance.dat"));
                    if (Mode != AppAppearance.System) Remember();
                }
                if (OperatingSystem.IsWindows()) Directory.CreateDirectory(folder);
                else Directory.CreateDirectory(folder, FileAccessPolicy.PrivateFile | UnixFileMode.UserExecute);
                original = ThemeFile.Save(PalettePath, document, null);
            }
        }
        catch (Exception ex) when (FileError(ex))
        {
            defaultsWarning = "Cannot initialize JAM Themes. Check the app assets and your settings folder.";
        }
        Refresh();
        if (!Path.Exists(preference)) return;
        try
        {
            var saved = ThemeStorage.Read(preference, out savedPreference);
            if (saved.TryGetProperty("theme", out var id))
            {
                Selected = Find(id.GetString() ?? "");
                if (Selected == null) throw new InvalidDataException();
            }
            else Mode = saved.GetProperty("mode").GetString() switch
            {
                "System" => AppAppearance.System, "Dark" => AppAppearance.Dark, "Light" => AppAppearance.Light,
                _ => throw new InvalidDataException()
            };
        }
        catch (Exception ex) when (FileError(ex) || ex is InvalidOperationException or KeyNotFoundException
            or System.Security.Cryptography.CryptographicException)
        {
            preferenceWarning = "The selected appearance is unavailable. Using System Default.";
        }
    }

    private void Remember()
    {
        try
        {
            if (Selected != null && (original == null || !ThemeStorage.Matches(PalettePath, original)))
                throw new IOException("The theme library has changed in another window.");
            savedPreference = ThemeStorage.Write(preference, Selected == null
                ? JsonSerializer.SerializeToElement(new { mode = Mode.ToString() })
                : JsonSerializer.SerializeToElement(new { theme = Selected.Id }), savedPreference);
            preferenceWarning = null;
        }
        catch (Exception ex) when (FileError(ex) || ex is System.Security.Cryptography.CryptographicException)
        {
            preferenceWarning = "Could not remember the appearance. It applies only to this session.";
        }
    }

    private void LoadDefaults()
    {
        var bundled = ThemeFile.Read(DefaultPath, out _)["themes"]!.AsArray();
        var installed = document["themes"]!.AsArray();
        var ids = installed.Select(t => t!["id"]!.ToString()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (document["jamDefaultThemes"] is JsonArray previous)
            foreach (var id in previous.OfType<JsonValue>())
                if (id.TryGetValue<string>(out var value)) seen.Add(value);

        // Offer each bundled ID once. Edits, removals and partial pairs survive upgrades.
        foreach (var theme in bundled)
        {
            string id = theme!["id"]!.ToString();
            if (seen.Add(id) && !ids.Contains(id)) installed.Add(theme.DeepClone());
        }
        document["jamDefaultThemes"] = new JsonArray(seen.Order(StringComparer.OrdinalIgnoreCase)
            .Select(id => JsonValue.Create(id)).ToArray());
    }

    private static bool FileError(Exception ex) => ex is IOException or InvalidDataException or
        UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException;

    private void Refresh()
    {
        var active = Selected?.Id;
        Themes = document["themes"]!.AsArray().Select(node => new AppPalette(node!.AsObject())).ToArray();
        Selected = active == null ? null : Find(active);
    }

    private AppPalette? Find(string id) => Themes.FirstOrDefault(theme =>
        string.Equals(theme.Id, id, StringComparison.OrdinalIgnoreCase));

    internal string SelectionLabel => Selected is { } active && Partner != null
        ? $"{active.Name} ({active.Mode})" : CurrentName;

    internal IReadOnlyList<PalettePreview> CreatePreviews(bool dark, IEnumerable<PalettePreview?>? previous = null)
    {
        // Keep manual previews when adding or removing unrelated themes in this picker.
        var overrides = previous?.OfType<PalettePreview>().Where(p => p.HasOverride(dark))
            .Select(p => p.Current.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cards = new List<PalettePreview>();
        foreach (var (first, partner) in ThemeLinks.Groups(document["themes"]!.AsArray()))
        {
            var card = new PalettePreview(Themes[first], partner is int i ? Themes[i] : null, first);
            card.FollowMode(dark);
            if (card.Alternate != null && overrides?.Contains(card.Alternate.Id) == true) card.Toggle();
            cards.Add(card);
        }
        cards.Sort(PalettePreview.Compare);
        return cards;
    }

    private AppPalette? Partner => Selected == null ? null : PartnerFor(Selected);

    internal AppPalette? PartnerFor(AppPalette current) =>
        current.PairedThemeId is string id && Find(id) is { } other && other.Dark != current.Dark &&
        ThemeLinks.Same(other.PairedThemeId, current.Id) ? other : null;

    internal void ToggleAppearance(bool dark, bool reset)
    {
        if (reset) Switch(AppAppearance.System);
        else if (Partner is { } other) Choose(other, AppAppearance.System);
        else Switch(dark ? AppAppearance.Light : AppAppearance.Dark);
    }

    internal string ToggleHelp(bool dark)
    {
        string target = Partner is { } partner ? $"{partner.Name} ({partner.Mode})" : dark ? "light mode" : "dark mode";
        return $"Click to switch to {target}. Right-click or Shift-click to restore System Default.";
    }

    internal void Switch(AppAppearance mode) => Choose(null, mode);

    internal void Select(string id)
    {
        if (Find(id) is AppPalette palette) Choose(palette, AppAppearance.System);
    }

    private void Choose(AppPalette? selected, AppAppearance mode, bool replaced = false)
    {
        bool changed = replaced || Selected != selected || Mode != mode;
        Selected = selected;
        Mode = mode;
        Remember();
        if (changed) AppearanceChanging?.Invoke();
        Changed?.Invoke();
    }

    // Import just the theme records. Collection-level metadata belongs to the
    // source collection, and must not conflict across independent sources.
    private static JsonArray ReadImport(string path)
    {
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Choose a JSON file.");
        return ThemeFile.Read(path, out _, allowSingle: true)["themes"]!.AsArray();
    }

    internal string Import(string path)
    {
        try { return Add(ReadImport(path)); }
        catch (Exception ex) when (FileError(ex)) { return $"Could not add themes. {ex.Message}"; }
    }

    internal async Task<string> ImportAsync(string path)
    {
        try { return Add(await Task.Run(() => ReadImport(path))); }
        catch (Exception ex) when (FileError(ex)) { return $"Could not add themes. {ex.Message}"; }
    }

    private string Add(JsonArray incoming)
    {
        if (unavailable != null) return unavailable;
        if (incoming.Count == 0) return "This collection has no themes.";
        var next = document.DeepClone().AsObject();
        var items = next["themes"]!.AsArray();
        var known = Themes.Select(x => x.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in incoming)
            if (known.Add(item!["id"]!.GetValue<string>())) items.Add(item.DeepClone());
        int added = items.Count - Themes.Count;
        int skipped = incoming.Count - added;
        if (added == 0) return $"Skipped {skipped}. All theme IDs are already in your library.";
        Save(next);
        Changed?.Invoke();
        return (added == 1 ? "Added 1 theme." : $"Added {added} themes.") +
            (skipped == 0 ? "" : $" Skipped {skipped} existing {(skipped == 1 ? "ID" : "IDs")}.");
    }

    internal string Remove(string id)
    {
        if (unavailable != null) return unavailable;
        var match = Find(id);
        if (match == null) return "Choose a theme in your library.";
        bool active = match == Selected;
        var next = document.DeepClone().AsObject();
        next["themes"]!.AsArray().RemoveAt(Themes.TakeWhile(x => x != match).Count());
        try { Save(next); }
        catch (Exception ex) when (FileError(ex)) { return $"Could not remove theme. {ex.Message}"; }
        if (active) Choose(null, AppAppearance.System, replaced: true);
        else Changed?.Invoke();
        return active ? "Theme removed. System Default selected." : "Theme removed.";
    }

    private void Save(JsonObject next)
    {
        original = ThemeFile.Save(PalettePath, next, original);
        document = next;
        Refresh();
    }
}

internal static class ThemeLinks
{
    internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // Share the collection order and pairing rules between the sidebar and picker.
    // A one-way, absent or same-mode partner never hides an entry.
    internal static IEnumerable<(int First, int? Partner)> Groups(JsonArray themes)
    {
        var indices = themes.Index().ToDictionary(entry => entry.Item!["id"]!.ToString(),
            entry => entry.Index, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < themes.Count; i++)
        {
            var theme = themes[i]!;
            if (theme["pairedThemeId"]?.ToString() is string target &&
                indices.TryGetValue(target, out int other) &&
                Same(themes[other]!["pairedThemeId"]?.ToString(), theme["id"]!.ToString()) &&
                themes[other]!["appearance"]!.ToString() != theme["appearance"]!.ToString())
            {
                if (i < other) yield return (i, other);
            }
            else yield return (i, null);
        }
    }
}
