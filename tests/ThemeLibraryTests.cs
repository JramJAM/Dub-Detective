using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;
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
        var bundled = ThemeFile.Read(PaletteLibrary.DefaultPath, out var asset);
        Check(Convert.ToHexStringLower(SHA256.HashData(asset)) ==
            "df238752347d2ee49eba945cb3367971075f4983d7bc2478371c96f78cb1cc0f", "canonical JAM Themes bytes");
        var fresh = new PaletteLibrary(profile);
        Check(fresh is { Selected: null, Mode: AppAppearance.System, Warning: null, Themes.Count: 26 } &&
            fresh.CreatePreviews(false) is { Count: 13 } cards &&
            cards.All(p => !p.Current.Dark && p.Alternate?.Dark == true), "first use");
        foreach (var mode in Enum.GetValues<AppAppearance>())
        {
            fresh.Switch(mode);
            Check(new PaletteLibrary(profile).Mode == mode, "restore " + mode);
        }

        var stale = new PaletteLibrary(profile);
        fresh.Switch(AppAppearance.Light);
        stale.Switch(AppAppearance.Dark);
        Check(stale.Warning != null && new PaletteLibrary(profile).Mode == AppAppearance.Light,
            "stale preference does not overwrite another window");
        var second = new PaletteLibrary(profile);
        fresh.Remove(fresh.Themes[0].Id);
        second.Select(second.Themes[0].Id);
        Check(second.Warning != null && new PaletteLibrary(profile).Selected == null, "stale selection of removed variant");
        fresh.Import(PaletteLibrary.DefaultPath);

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
            Check(fresh.Import(input).StartsWith("Could not") && fresh.Themes.Count == 26, "invalid import");
        }

        var legacy = Path.Combine(scratch, "upgrade");
        var previous = Path.Combine(legacy, "appearance.dat");
        var other = Path.Combine(legacy, "color-themes.json");
        ThemeStorage.Write(previous, JsonSerializer.SerializeToElement(new
        {
            selected = "night", schemaVersion = 2, revision = Guid.NewGuid(), themes = new[] { night, day }
        }));
        File.WriteAllText(other, JsonSerializer.Serialize(new { themes = new[] { night, day } }));
        var prior = File.ReadAllBytes(previous);
        var legacyJson = File.ReadAllBytes(other);
        var library = new PaletteLibrary(legacy);
        var saved = library.PalettePath;
        Check(library.Selected == null && library.Mode == AppAppearance.System &&
            JsonNode.DeepEquals(Read(saved)["themes"], bundled["themes"]), "replace legacy library exactly once");

        var active = Read(saved);
        active["extension"] = new JsonObject { ["Source"] = "keep" };
        File.WriteAllText(saved, active.ToJsonString());
        library = new PaletteLibrary(legacy);
        string removed = library.Themes[0].Id;
        library.Remove(removed);
        var source = JsonSerializer.SerializeToNode(night)!;
        source["description"] = "Synthetic night";
        source["sourceOrder"] = 9;
        source["treatments"] = new JsonObject { ["hover"] = "legacy", ["scrimOpacity"] = 0, ["extra"] = 9 };
        source["extension"] = new JsonObject { ["Source"] = "nested" };
        File.WriteAllText(input, source.ToJsonString(), new UTF8Encoding(true));
        var untouched = File.ReadAllBytes(input);
        Check(library.Import(input).StartsWith("Added 1") && File.ReadAllBytes(input).SequenceEqual(untouched),
            "standalone BOM import leaves original untouched");
        library.Select("NIGHT");
        File.WriteAllText(input, JsonSerializer.Serialize(new { Source = "old", themes = new[] { night, day } })
            .Replace("night", "NIGHT"));
        Check(library.Import(input).Contains("Skipped 1") && library.Themes.Count == 27, "case-insensitive merge");
        File.Delete(input);
        var restored = new PaletteLibrary(legacy);
        Check(restored.Selected is { Name: "Night", Dark: true, ScrimOpacity: 0 } theme &&
            theme.Swatches.Count() == 5 && theme["primaryAction"] == Color.Parse("#99FFFF") &&
            restored.Themes.All(t => t.Id != removed) && restored.Themes.Count == 27 &&
            prior.SequenceEqual(File.ReadAllBytes(previous)) && legacyJson.SequenceEqual(File.ReadAllBytes(other)),
            "second launch preserves additions, removals, selection and untouched legacy files");
        if (!OperatingSystem.IsWindows())
            Check(File.GetUnixFileMode(saved) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "private library");
        var full = Path.Combine(scratch, "full.json");
        var pair = Path.Combine(scratch, "pair.json");
        var single = Path.Combine(scratch, "single.json");
        restored.Export(full);
        var exported = Read(full);
        var item = exported["themes"]!.AsArray()[^2]!;
        Check(JsonNode.DeepEquals(exported["themes"], Read(saved)["themes"]) &&
            exported["extension"]!["Source"]!.ToString() == "keep" && !exported.ContainsKey("jamDefaultThemes") &&
            item["extension"]!["Source"]!.ToString() == "nested" && item["schemaVersion"] == null &&
            item["sourceOrder"] == null && item["treatments"]!["hover"] == null &&
            item["treatments"]!["extra"]!.ToString() == "9" && item["scrimOpacity"]!.ToString() == "0",
            "collection order, migration and extension metadata");
        var dark = restored.Themes.Single(t => t.Name == "Sky" && t.Dark);
        restored.Export(pair, dark.Id, true);
        restored.Export(single, dark.Id);
        Check(Read(pair)["themes"]!.AsArray() is { Count: 2 } both && both[0]!["appearance"]!.ToString() == "light" &&
            both[1]!["id"]!.ToString() == dark.Id && Read(single)["themes"]!.AsArray() is { Count: 1 } one &&
            one[0]!["pairedThemeId"]!.ToString() == dark.PairedThemeId, "linked and single exports");
        Check(restored.Export(single).Contains("already exists") && Read(single)["themes"]!.AsArray().Count == 1,
            "never overwrite an existing file");
        restored.ExportSeparate(scratch, dark.Id);
        var split = new PaletteLibrary(Path.Combine(scratch, "split"));
        split.Remove(dark.Id);
        split.Remove(dark.PairedThemeId!);
        split.Import(Path.Combine(scratch, "Sky Dark.json"));
        Check(split.CreatePreviews(false).Single(c => c.Current.Id == dark.Id).Alternate == null, "missing partner");
        split.Import(Path.Combine(scratch, "Sky Light.json"));
        Check(split.CreatePreviews(true).Single(c => c.Current.Id == dark.Id).Alternate?.Id == dark.PairedThemeId,
            "recombine separate exports");
        Check(restored.Remove("day").StartsWith("Theme removed") && restored.Selected?.Id == "night", "inactive removal");
        Check(library.Remove("night").StartsWith("Could not") && library.Selected?.Id == "night", "stale write");
        restored.Remove("night");
        Check(new PaletteLibrary(legacy) is { Selected: null, Mode: AppAppearance.System }, "active removal");

        source["id"] = "System";
        File.WriteAllText(input, source.ToJsonString());
        restored.Import(input);
        restored.Select("system");
        Check(new PaletteLibrary(legacy).Selected?.Id == "System", "custom ID distinct from built-in System");
        File.WriteAllText(saved, "damaged");
        var broken = new PaletteLibrary(legacy);
        Check(broken.Warning != null && broken.Selected == null && broken.Themes.Count == 0 &&
            !broken.Import(input).StartsWith("Added") && File.ReadAllText(saved) == "damaged", "protect unreadable library");
        Check(asset.SequenceEqual(File.ReadAllBytes(PaletteLibrary.DefaultPath)), "bundle unchanged");
    }

    private static void CheckLinks(string scratch, object day, object night)
    {
        var folder = Path.Combine(scratch, "variants");
        ThemeStorage.Write(Path.Combine(folder, "appearance.dat"), JsonSerializer.SerializeToElement(new { selected = "dark" }));
        var library = new PaletteLibrary(folder);
        Check(library.Mode == AppAppearance.Dark && new PaletteLibrary(folder).Mode == AppAppearance.Dark,
            "legacy manual mode survives the replacement");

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
        Check(previews.Count == 18 && previews[0].Current.Id == "a" && previews[0].Alternate?.Id == "b" &&
            previews.Count(c => c.Alternate == null) == 4, "group reciprocal opposite modes only");
        previews[0].Toggle();
        var refreshed = library.CreatePreviews(false, previews);
        Check(refreshed[^1].Current.Id == "b" && refreshed[^1].HasOverride(false) &&
            library.CreatePreviews(false)[0].Current.Id == "a", "sort by preview name and reset on reopen");
        library.Select("c");
        library.ToggleAppearance(false, false);
        Check(library.Selected == null && library.Mode == AppAppearance.Dark, "one-way link falls back to manual mode");
        library.Select("a");
        library.ToggleAppearance(false, false);
        Check(new PaletteLibrary(folder).Selected?.Id == "b", "case-insensitive partner survives restart");
    }

    private static JsonObject Read(string path)
    {
        var root = JsonNode.Parse(File.ReadAllBytes(path),
            documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false })!.AsObject();
        Check(root["Source"]?.ToString() == "https://github.com/JramJAM", "one case-sensitive writer attribution");
        return root;
    }
}
