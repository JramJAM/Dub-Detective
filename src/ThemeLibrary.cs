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
    internal JsonObject Record => theme;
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
    internal string PalettePath => personal.Path;
    private readonly Collection defaults, personal;
    private readonly string preference;
    private readonly Dictionary<string, Collection> owners = new(StringComparer.OrdinalIgnoreCase);
    private byte[]? savedPreference;
    private string? preferenceWarning;
    internal IReadOnlyList<AppPalette> Themes { get; private set; } = [];
    internal AppPalette? Selected { get; private set; }
    internal AppAppearance Mode { get; private set; }
    internal string? Warning
    {
        get
        {
            var warnings = new[] { defaults.Error, personal.Error, preferenceWarning };
            return warnings.All(w => w == null) ? null : string.Join(" ", warnings.Where(w => w != null));
        }
    }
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

    internal PaletteLibrary(string directory, string? defaultPath = null)
    {
        defaults = new Collection(defaultPath ?? DefaultPath);
        personal = new Collection(Path.Combine(directory, "User Themes.json"));
        // Only the independent mode/ID preference remains active. Never read a prior combined library.
        preference = Path.Combine(directory, "palettes-v1", "appearance.dat");
        Reload();
    }

    internal void Reload()
    {
        var previous = Selected;
        var mode = Mode;
        defaults.Read();
        personal.Read();
        Merge();
        Selected = null;
        Mode = AppAppearance.System;
        savedPreference = null;
        preferenceWarning = null;
        RestorePreference();
        if (mode != Mode || !JsonNode.DeepEquals(previous?.Record, Selected?.Record))
            AppearanceChanging?.Invoke();
        Changed?.Invoke();
    }

    private void RestorePreference()
    {
        if (!Path.Exists(preference)) return;
        try
        {
            FileAccessPolicy.RejectLink(Path.GetDirectoryName(preference)!);
            var saved = ThemeStorage.Read(preference, out savedPreference);
            if (saved.TryGetProperty("theme", out var id))
            {
                Selected = Find(id.GetString() ?? "");
                if (Selected == null)
                {
                    // An unreadable file may be repaired. Do not erase its saved choice.
                    if (defaults.Error == null && personal.Error == null) Remember();
                    preferenceWarning ??= "The selected color theme is unavailable. Using System Default.";
                }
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
            ThemeStorage.WithWriteLock(() =>
            {
                if (Selected != null)
                {
                    var owner = owners[Selected.Id];
                    if (owner == defaults) personal.CheckCurrent();
                    owner.CheckCurrent();
                }
                savedPreference = ThemeStorage.Write(preference, Selected == null
                    ? JsonSerializer.SerializeToElement(new { mode = Mode.ToString() })
                    : JsonSerializer.SerializeToElement(new { theme = Selected.Id }), savedPreference);
            });
            preferenceWarning = null;
        }
        catch (Exception ex) when (FileError(ex) || ex is System.Security.Cryptography.CryptographicException)
        {
            preferenceWarning = "Could not remember the appearance. It applies only to this session.";
        }
    }

    // A merged view holds references only. Each file keeps its own order, metadata and write guard.
    private void Merge()
    {
        owners.Clear();
        var visible = new Dictionary<string, AppPalette>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { defaults, personal })
            foreach (var record in source.Items)
            {
                var palette = new AppPalette(record!.AsObject());
                owners[palette.Id] = source;
                visible[palette.Id] = palette;
            }
        Themes = visible.Values.ToArray();
    }

    internal string OwnerName(string id) => Path.GetFileName(owners[id].Path);

    private static bool FileError(Exception ex) => ex is IOException or InvalidDataException or
        UnauthorizedAccessException or ArgumentException or NotSupportedException or JsonException;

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
        foreach (var (first, partner) in ThemeLinks.Groups(Themes))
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
        if (personal.Error != null) return personal.Error;
        if (incoming.Count == 0) return "This collection has no themes.";
        var next = personal.Document.DeepClone().AsObject();
        var items = next["themes"]!.AsArray();
        int before = items.Count;
        var current = Themes.ToDictionary(t => t.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var item in incoming)
        {
            string id = item!["id"]!.GetValue<string>();
            if (current.TryGetValue(id, out var existing) &&
                (owners[id] == personal || JsonNode.DeepEquals(existing.Record, item))) continue;
            items.Add(item.DeepClone());
        }
        int added = items.Count - before;
        int skipped = incoming.Count - added;
        if (added == 0) return $"Skipped {skipped}. All themes are already in your library.";
        personal.Save(next);
        var active = Selected;
        Merge();
        if (active != null)
        {
            Selected = Find(active.Id);
            if (!JsonNode.DeepEquals(active.Record, Selected?.Record)) AppearanceChanging?.Invoke();
        }
        Changed?.Invoke();
        return (added == 1 ? "Added 1 theme." : $"Added {added} themes.") +
            (skipped == 0 ? "" : $" Skipped {skipped} existing {(skipped == 1 ? "ID" : "IDs")}.");
    }

    internal string Remove(string id)
    {
        var match = Find(id);
        if (match == null) return "Choose a theme in your library.";
        var owner = owners[id];
        bool active = match == Selected;
        var next = owner.Document.DeepClone().AsObject();
        next["themes"]!.AsArray().RemoveAt(owner.Items.IndexOf(match.Record));
        try { owner.Save(next, owner == defaults ? personal : null); }
        catch (Exception ex) when (FileError(ex)) { return $"Could not remove theme. {ex.Message}"; }
        var previous = Selected;
        Merge();
        if (active) Choose(null, AppAppearance.System, replaced: true);
        else
        {
            Selected = previous == null ? null : Find(previous.Id);
            Changed?.Invoke();
        }
        return active ? "Theme removed. System Default selected." : "Theme removed.";
    }

    private sealed class Collection(string path)
    {
        internal string Path { get; } = path;
        internal JsonObject Document { get; private set; } = Empty();
        internal JsonArray Items => Document["themes"]!.AsArray();
        internal string? Error { get; private set; }
        private byte[]? original;
        private string Name => System.IO.Path.GetFileName(Path);
        private string DirectoryName => System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path))!;
        private static JsonObject Empty() => new() { ["themes"] = new JsonArray() };

        internal void Read()
        {
            Document = Empty();
            original = null;
            Error = null;
            try
            {
                FileAccessPolicy.RejectLink(DirectoryName);
                FileAccessPolicy.RejectLink(Path);
                if (System.IO.Path.Exists(Path)) Document = ThemeFile.Read(Path, out original);
            }
            catch (Exception ex) when (FileError(ex))
            {
                Error = $"Cannot read {Name}. Repair it and reopen Color themes.";
            }
        }

        internal void CheckCurrent()
        {
            if (Error != null)
            {
                // A damaged sibling is independent, but a repaired one can change ownership.
                var sibling = new Collection(Path);
                sibling.Read();
                if (sibling.Error != null) return;
            }
            else if (original == null ? !System.IO.Path.Exists(Path) : ThemeStorage.Matches(Path, original)) return;
            throw new IOException($"{Name} changed. Close and reopen Color themes before editing.");
        }

        internal void Save(JsonObject next, Collection? sibling = null)
        {
            if (Error != null) throw new IOException(Error);
            try
            {
                ThemeStorage.WithWriteLock(() =>
                {
                    // Before deleting a default, ensure another window did not override it.
                    sibling?.CheckCurrent();
                    FileAccessPolicy.RejectLink(DirectoryName);
                    if (original == null)
                    {
                        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(DirectoryName);
                        else Directory.CreateDirectory(DirectoryName, FileAccessPolicy.PrivateFile | UnixFileMode.UserExecute);
                    }
                    original = ThemeFile.Save(Path, next, original);
                    Document = next;
                });
            }
            catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException ||
                (original == null && System.IO.Path.Exists(Path)))
            {
                throw new IOException($"{Name} changed. Close and reopen Color themes before editing.", ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw new IOException($"Cannot write {Name}. Check file and folder permissions, then reopen Color themes.", ex);
            }
        }
    }
}

internal static class ThemeLinks
{
    internal static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // One-way, absent and same-mode links never hide a variant.
    internal static IEnumerable<(int First, int? Partner)> Groups(IReadOnlyList<AppPalette> themes)
    {
        var indices = themes.Index().ToDictionary(entry => entry.Item.Id,
            entry => entry.Index, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < themes.Count; i++)
        {
            var theme = themes[i];
            if (theme.PairedThemeId is string target && indices.TryGetValue(target, out int other) &&
                Same(themes[other].PairedThemeId, theme.Id) && themes[other].Dark != theme.Dark)
            {
                if (i < other) yield return (i, other);
            }
            else yield return (i, null);
        }
    }
}
