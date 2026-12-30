using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Media;

namespace DubDetective.Tests;

public static class ThemeLibraryTests
{
    internal static object Sample(string id, string name, bool dark, params string[] colors)
    {
        if (colors.Length != 5) throw new ArgumentException("Provide five sample colors.");
        return new
        {
            schemaVersion = 2, id, name, appearance = dark ? "dark" : "light",
            swatches = new { s1 = colors[0], s2 = colors[1], s3 = colors[2], s4 = colors[3], s5 = colors[4] },
            roles = ThemeFile.Roles.ToDictionary(role => role, role => role switch
            {
                "appBackground" or "navigationBackground" or "modalScrim" or
                "onPrimaryAction" or "onPrimaryHover" or "onPrimaryPressed" => "s1",
                "surface" or "elevatedSurface" or "secondaryAction" => "s2",
                "primaryAction" or "primaryHover" or "primaryPressed" or "selectedBorder" or
                "successForeground" or "informationForeground" or
                "focusIndicator" or "navigationFocus" or "graphicAccent" or "linkText" or "linkHover" => "s4",
                "alternateSurface" or "selectedBackground" or "inputBackground" or "decorativeBorder" or "controlBorder" or
                "successBackground" or "errorBackground" or "warningBackground" or "informationBackground" => "s5",
                _ => "s3"
            })
        };
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new InvalidOperationException($"Theme library test failed — {message}");
    }

    public static void Run(string scratch)
    {
        string profile = Path.Combine(scratch, "appearance-test");
        string input = Path.Combine(scratch, "private-source.json");
        string defaults = Path.Combine(scratch, "JAM Themes.json");
        string old = Path.Combine(profile, "palettes-v1", "color-themes.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old)!);
        var oldCollection = Catalog("legacy", 2);
        File.WriteAllText(old, oldCollection);
        PaletteLibrary Open() => new(profile, defaults);
        var fresh = Open();
        Check(fresh.PalettePath == Path.Combine(profile, "User Themes.json") &&
            fresh is { Selected: null, Mode: AppAppearance.System, Themes.Count: 0 } &&
            !File.Exists(defaults) && !File.Exists(fresh.PalettePath), "ignore combined library without seeding either file");
        foreach (var mode in Enum.GetValues<AppAppearance>())
        {
            fresh.Switch(mode);
            Check(Open().Mode == mode, "restore " + mode);
        }
        var stale = Open();
        fresh.Switch(AppAppearance.Light);
        stale.Switch(AppAppearance.Dark);
        Check(stale.Warning != null && Open().Mode == AppAppearance.Light,
            "stale preference does not overwrite another window");
        fresh.Switch(AppAppearance.System);

        var night = Sample("night", "Night", true, "#101010", "#222222", "#FFFFFF", "#99FFFF", "#334455");
        var day = Sample("day", "Day", false, "#FFFFFF", "#FAFAFA", "#101010", "#003377", "#DDDDDD");
        CheckLinks(scratch, day, night);
        string json = JsonSerializer.Serialize(night);
        foreach (string invalid in new[]
        {
            "{", json.Replace("night", " night"), json.Replace("Night", "  "),
            json.Replace("#101010", "#GGGGGG"), json.Replace("primaryText", "absent"),
            json.Replace("\"s3\"", "\"s6\""), json.Replace("\"dark\"", "\"auto\""),
            json.Replace("\"id\":", "\"id\":\"extra\",\"id\":"),
            json.Replace("\"id\":", "\"scrimOpacity\":1.00000000000000001,\"id\":"),
            json.Replace("\"id\":", "\"pairedThemeId\":null,\"id\":"),
            json.Replace("\"schemaVersion\":2", "\"schemaVersion\":3"),
            JsonSerializer.Serialize(new { schemaVersion = 2, themes = new[] { night, night } }),
            new string(' ', ThemeFile.MaxBytes + 1)
        })
        {
            File.WriteAllText(input, invalid);
            Check(fresh.Import(input).StartsWith("Could not") && fresh.Themes.Count == 0 &&
                !File.Exists(fresh.PalettePath), "invalid import");
        }

        var ten = Catalog("jam", 10);
        File.WriteAllText(defaults, ten);
        fresh.Reload();
        Check(fresh.Themes.Count == 10 && fresh.Import(defaults).StartsWith("Skipped") &&
            !File.Exists(fresh.PalettePath), "unchanged defaults never copied to personal collection");
        File.WriteAllText(input, Catalog("mine", 3));
        Check(fresh.Import(input).StartsWith("Added 3") && fresh.Themes.Count == 13 &&
            fresh.CreatePreviews(false).Count(c => c.Current.Name == "Sample 1") == 2 &&
            File.ReadAllText(defaults) == ten && Read(fresh.PalettePath)["themes"]!.AsArray().Count == 3,
            "first successful import only writes personal themes");
        if (!OperatingSystem.IsWindows())
            Check(File.GetUnixFileMode(fresh.PalettePath) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "private library");
        var personal = File.ReadAllBytes(fresh.PalettePath);
        fresh.Select("mine1");
        var second = Open();
        fresh.Remove("jam1");
        fresh.Remove("jam2");
        second.Select("jam1");
        Check(second.Warning != null && Open().Selected?.Id == "mine1", "stale selection of removed variant");
        var edited = Read(defaults);
        Check(edited["themes"]!.AsArray().Count == 8 && edited["catalog"]!.ToString() == "jam" &&
            Open().Themes.Count == 11, "delete only from installed file and retain its metadata");
        File.WriteAllText(defaults, Catalog("new", 4));
        fresh.Reload();
        Check(fresh.Themes.Count == 7 && fresh.Themes.All(t => !t.Id.StartsWith("jam")) &&
            fresh.Selected?.Id == "mine1", "replacement changes defaults independently");
        File.WriteAllText(defaults, ten);
        fresh.Reload();
        Check(fresh.Themes.Count == 13 && fresh.Themes.Any(t => t.Id == "jam1"), "restore all installed themes");
        foreach (string? contents in new[] { Catalog("empty", 0), "damaged", null })
        {
            if (contents == null) File.Delete(defaults);
            else File.WriteAllText(defaults, contents);
            fresh.Reload();
            Check(fresh.Themes.Count == 3 && fresh.Selected?.Id == "mine1" && Open().Selected?.Id == "mine1" &&
                personal.SequenceEqual(File.ReadAllBytes(fresh.PalettePath)), "personal themes independent of installed file");
        }
        File.WriteAllText(input, JsonSerializer.Serialize(night));
        Check(fresh.Import(input).StartsWith("Added 1") && !File.Exists(defaults), "import without installed file");
        File.WriteAllText(defaults, ten);
        File.WriteAllText(fresh.PalettePath, "damaged");
        fresh.Reload();
        Check(fresh is { Selected: null, Mode: AppAppearance.System, Themes.Count: 10, Warning: not null } &&
            !fresh.Import(input).StartsWith("Added") && File.ReadAllText(fresh.PalettePath) == "damaged",
            "protect damaged personal file and keep defaults available");
        Check(File.ReadAllText(old) == oldCollection, "legacy storage remains untouched");
        CheckOwnership(scratch);
        CheckExports(scratch, day, night);
        CheckWriters(scratch);
    }

    private static void CheckWriters(string scratch)
    {
        var folder = Directory.CreateDirectory(Path.Combine(scratch, "writers")).FullName;
        string defaults = Path.Combine(folder, "JAM Themes.json");
        string input = Path.Combine(folder, "import.json");
        File.WriteAllText(input, Catalog("user", 1));
        var library = new PaletteLibrary(folder, defaults);
        library.Export(library.PalettePath);
        library.Export(defaults);
        Check(!File.Exists(library.PalettePath) && !File.Exists(defaults), "export cannot create a working collection");
        File.WriteAllText(defaults, "broken");
        library.Reload();
        Check(library.Import(input).StartsWith("Added 1") && File.ReadAllText(defaults) == "broken",
            "damaged defaults do not block personal edits");
        File.WriteAllText(defaults, Catalog("jam", 2));
        library.Reload();
        var other = new PaletteLibrary(folder, defaults);
        var results = Task.WhenAll(Task.Run(() => library.Remove("jam1")),
            Task.Run(() => other.Remove("jam2"))).GetAwaiter().GetResult();
        Check(results.Count(r => r.StartsWith("Theme removed")) == 1 &&
            Read(defaults)["themes"]!.AsArray().Count == 1, "two writers cannot overwrite each other's edits");

        library.Reload();
        library.Select(library.Themes.Single(t => t.Id.StartsWith("jam")).Id);
        File.Delete(defaults);
        library.Reload();
        Check(library.Selected == null && library.Mode == AppAppearance.System && !File.Exists(defaults),
            "missing active default resets to System Default without regenerating a file");
        File.WriteAllText(defaults, Catalog("jam", 2));
        library.Reload();
        Check(library.Selected == null, "restoring the file does not resurrect a missing selection");
    }

    private static string Catalog(string prefix, int count) => JsonSerializer.Serialize(new
    {
        Source = "old", catalog = prefix,
        themes = Enumerable.Range(1, count).Select(i => Sample(prefix + i, $"Sample {i}", false,
            "#FFFFFF", "#FAFAFA", "#101010", "#003377", "#DDDDDD"))
    });

    private static void CheckOwnership(string scratch)
    {
        string folder = Directory.CreateDirectory(Path.Combine(scratch, "ownership")).FullName;
        var defaults = Path.Combine(folder, "JAM Themes.json");
        var input = Path.Combine(folder, "input.json");
        var original = Catalog("jam", 1);
        File.WriteAllText(defaults, original);
        PaletteLibrary Open() => new(folder, defaults);
        var stale = Open();
        var library = Open();
        File.WriteAllText(input, Catalog("JAM", 1).Replace("Sample 1", "Personal"));
        library.Import(input);
        Check(library.Themes.Single().Name == "Personal" && stale.Remove("jam1").StartsWith("Could not") &&
            File.ReadAllText(defaults) == original, "personal ID overrides default and blocks stale deletion");
        library.Select("jam1");
        Check(Open().Selected?.Name == "Personal", "case-insensitive selection");
        stale = Open();
        library.Remove("JAM1");
        Check(library.Themes.Single().Name == "Sample 1" && Open().Selected == null &&
            Read(library.PalettePath)["themes"]!.AsArray().Count == 0 && File.ReadAllText(defaults) == original &&
            stale.Remove("JAM1").StartsWith("Could not"), "removing override reveals installed record");
        library.Select("jam1");
        File.WriteAllText(defaults, original.Replace("Sample 1", "Updated").Replace("#003377", "#123456"));
        library.Reload();
        Check(library.Selected is { Name: "Updated" } current && current["primaryAction"] == Color.Parse("#123456"),
            "reopen reloads active colors and name");
        var attributes = File.GetAttributes(defaults);
        try
        {
            File.SetAttributes(defaults, attributes | FileAttributes.ReadOnly);
            Check(library.Remove("jam1").StartsWith("Could not") && library.Themes.Count == 1 &&
                library.Selected?.Id == "jam1", "read-only default cannot be hidden or removed");
        }
        finally { File.SetAttributes(defaults, attributes); }
        library.Remove("jam1");
        Check(Read(defaults)["themes"]!.AsArray().Count == 0 &&
            Open() is { Selected: null, Mode: AppAppearance.System, Themes.Count: 0 }, "empty collections stay empty");
    }

    private static void CheckExports(string scratch, object day, object night)
    {
        var folder = Directory.CreateDirectory(Path.Combine(scratch, "exports")).FullName;
        var defaults = Path.Combine(folder, "JAM Themes.json");
        var input = Path.Combine(folder, "input.json");
        var light = JsonSerializer.SerializeToNode(day)!;
        light["pairedThemeId"] = "night";
        light["name"] = "Sky";
        File.WriteAllText(defaults, JsonSerializer.Serialize(new { installed = true, themes = new[] { light } }));
        var library = new PaletteLibrary(folder, defaults);
        var source = JsonSerializer.SerializeToNode(night)!;
        source["pairedThemeId"] = "day";
        source["name"] = "Sky";
        source["description"] = "Synthetic night";
        source["sourceOrder"] = 9;
        source["treatments"] = new JsonObject { ["hover"] = "legacy", ["scrimOpacity"] = 0, ["extra"] = 9 };
        source["extension"] = new JsonObject { ["Source"] = "nested" };
        File.WriteAllText(input, source.ToJsonString(), new UTF8Encoding(true));
        var untouched = File.ReadAllBytes(input);
        Check(library.Import(input).StartsWith("Added 1") && File.ReadAllBytes(input).SequenceEqual(untouched),
            "standalone BOM import leaves original untouched");
        var active = Read(library.PalettePath);
        active["extension"] = new JsonObject { ["Source"] = "keep" };
        File.WriteAllText(library.PalettePath, active.ToJsonString());
        library.Reload();
        library.Select("NIGHT");
        File.WriteAllText(input, JsonSerializer.Serialize(new { themes = new[] { night, day } })
            .Replace("night", "NIGHT").Replace("day", "System"));
        Check(library.Import(input).Contains("Skipped 1") && library.Themes.Count == 3, "case-insensitive personal merge");
        var restored = new PaletteLibrary(folder, defaults);
        Check(restored.Selected is { Name: "Sky", Dark: true, ScrimOpacity: 0 } theme &&
            theme.Swatches.Count() == 5 && theme["primaryAction"] == Color.Parse("#99FFFF"), "restore selected theme");
        var full = Path.Combine(folder, "full.json");
        var pair = Path.Combine(folder, "pair.json");
        var single = Path.Combine(folder, "single.json");
        restored.Export(full);
        var exported = Read(full);
        var items = exported["themes"]!.AsArray();
        var item = items.Single(t => t!["id"]!.ToString() == "night")!;
        Check(items.Count == 3 && exported.ContainsKey("installed") &&
            exported["extension"]!["Source"]!.ToString() == "keep" && !exported.ContainsKey("jamDefaultThemes") &&
            item["extension"]!["Source"]!.ToString() == "nested" && item["schemaVersion"] == null &&
            item["sourceOrder"] == null && item["treatments"]!["hover"] == null &&
            item["treatments"]!["extra"]!.ToString() == "9" && item["scrimOpacity"]!.ToString() == "0",
            "merged collection and extension metadata");
        restored.Export(pair, "night", true);
        restored.Export(single, "night");
        var linked = Read(pair);
        var personal = Read(single);
        Check(linked.ContainsKey("installed") && linked.ContainsKey("extension") &&
            linked["themes"]!.AsArray() is { Count: 2 } both && both[0]!["id"]!.ToString() == "day" &&
            both[1]!["id"]!.ToString() == "night" && personal["themes"]!.AsArray() is { Count: 1 } one &&
            one[0]!["pairedThemeId"]!.ToString() == "day" && !personal.ContainsKey("installed") &&
            personal.ContainsKey("extension"), "cross-source pair and single exports");
        Check(restored.Export(single).Contains("already exists") && Read(single)["themes"]!.AsArray().Count == 1,
            "never overwrite an existing file");
        restored.ExportSeparate(folder, "night");
        var lightPath = Path.Combine(folder, "Sky Light.json");
        var darkPath = Path.Combine(folder, "Sky Dark.json");
        Check(Read(lightPath).ContainsKey("installed") && !Read(lightPath).ContainsKey("extension") &&
            JsonNode.DeepEquals(Read(darkPath), personal), "split export preserves owner metadata");
        var split = new PaletteLibrary(Path.Combine(folder, "split"), Path.Combine(folder, "missing.json"));
        split.Import(darkPath);
        Check(split.CreatePreviews(false).Single().Alternate == null, "missing partner");
        split.Import(lightPath);
        Check(split.CreatePreviews(true).Single().Alternate?.Id == "day", "recombine separate exports");
        restored.Select("system");
        Check(new PaletteLibrary(folder, defaults).Selected?.Id == "System", "custom ID distinct from built-in System");
    }

    private static void CheckLinks(string scratch, object day, object night)
    {
        var folder = Directory.CreateDirectory(Path.Combine(scratch, "variants")).FullName;
        var defaults = Path.Combine(folder, "JAM Themes.json");
        var library = new PaletteLibrary(folder, defaults);

        JsonNode Variant(object sample, string id, string name, string? partner = null)
        {
            var copy = JsonSerializer.SerializeToNode(sample)!;
            copy["id"] = id;
            copy["name"] = name;
            if (partner != null) copy["pairedThemeId"] = partner;
            return copy;
        }
        var collection = new JsonArray(
            Variant(day, "a", "A Summer Day", "B"), Variant(night, "b", "Winter Night", "A"),
            Variant(day, "c", "No match", "d"), Variant(night, "d", "No link"),
            Variant(day, "e", "Same mode", "f"), Variant(day, "f", "Same mode", "e"));
        var source = Path.Combine(folder, "source.json");
        File.WriteAllText(source, new JsonObject { ["themes"] = collection }.ToJsonString());
        library.Import(source);
        var previews = library.CreatePreviews(false);
        Check(previews.Count == 5 && previews[0].Current.Id == "a" && previews[0].Alternate?.Id == "b" &&
            previews.Count(c => c.Alternate == null) == 4, "group reciprocal opposite modes only");
        previews[0].Toggle();
        var refreshed = library.CreatePreviews(false, previews);
        Check(refreshed[^1].Current.Id == "b" && refreshed[^1].HasOverride(false) && library.Selected == null &&
            library.CreatePreviews(false)[0].Current.Id == "a", "sort by preview name and reset on reopen");
        library.Select("c");
        library.ToggleAppearance(false, false);
        Check(library.Selected == null && library.Mode == AppAppearance.Dark, "one-way link falls back to manual mode");
        library.Select("a");
        library.ToggleAppearance(false, false);
        Check(new PaletteLibrary(folder, defaults).Selected?.Id == "b", "case-insensitive partner survives restart");
    }

    private static JsonObject Read(string path)
    {
        var root = JsonNode.Parse(File.ReadAllBytes(path),
            documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })!.AsObject();
        Check(root["Source"]?.ToString() == "https://github.com/JramJAM", "one case-sensitive writer attribution");
        return root;
    }
}
