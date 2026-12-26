using System.Text;
using System.Text.Json;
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
            roles = JamTheme.Roles.ToDictionary(role => role, role => role switch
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
        string saved = Path.Combine(profile, "appearance.dat");
        string input = Path.Combine(scratch, "private-source.json");
        var library = new ThemeLibrary(profile);
        Check(!library.HasSavedSelection && library.Selected == "system" && !Directory.Exists(profile), "first use");
        foreach (string mode in new[] { "light", "dark", "system" })
            Check(library.Select(mode) && new ThemeLibrary(profile).Selected == mode, "restore " + mode);

        var night = Sample("night", "Night", true, "#101010", "#222222", "#FFFFFF", "#99FFFF", "#334455");
        var day = Sample("day", "Day", false, "#FFFFFF", "#FAFAFA", "#101010", "#003377", "#DDDDDD");
        string json = JsonSerializer.Serialize(night);
        foreach (string invalid in new[]
        {
            "{", json.Replace("night", "SYSTEM"), json.Replace("Night", " Night"),
            json.Replace("#101010", "#GGGGGG"), json.Replace("primaryText", "absent"),
            json.Replace("\"s3\"", "\"s6\""), json.Replace("\"dark\"", "\"auto\""),
            json.Replace("\"id\":", "\"id\":\"extra\",\"id\":"),
            JsonSerializer.Serialize(new { schemaVersion = 2, themes = new[] { night, night } }),
            new string(' ', 2 * 1024 * 1024 + 1)
        })
        {
            File.WriteAllText(input, invalid);
            var message = library.Import(input);
            Check(library.Themes.Count == 0 && !message.Contains("private-source"), "invalid import");
        }

        var source = JsonSerializer.SerializeToNode(night)!;
        source["description"] = input;
        File.WriteAllText(input, source.ToJsonString(), new UTF8Encoding(true));
        Check(library.Import(input).StartsWith("Added 1") && library.Select("night"), "single theme with BOM");
        File.WriteAllText(input, JsonSerializer.Serialize(new { schemaVersion = 2, themes = new[] { night, day } }));
        Check(library.Import(input).Contains("Skipped 1") && library.Themes.Count == 2, "merge collection");
        File.Delete(input);
        var restored = new ThemeLibrary(profile);
        Check(restored.Current is { Name: "Night", Dark: true } theme && theme.Swatches.Count() == 5 &&
              theme["primaryAction"] == Color.Parse("#99FFFF"), "restore without import file");
        Check(!ThemeStorage.Read(saved).GetRawText().Contains("private-source"), "discard extra metadata and path");
        if (OperatingSystem.IsWindows())
            Check(!Encoding.UTF8.GetString(File.ReadAllBytes(saved)).Contains("Night"), "protected Windows profile");
        else
            Check(File.GetUnixFileMode(saved) == (UnixFileMode.UserRead | UnixFileMode.UserWrite), "owner-only file");
        Check(restored.Remove("day") && restored.Selected == "night" && !restored.Select("day"), "inactive removal");
        Check(!library.Select("light") && library.Warning != null, "stale profile");
        Check(restored.Remove("night") && new ThemeLibrary(profile) is { Selected: "system", Themes.Count: 0 },
            "active removal");
        File.WriteAllText(saved, "damaged");
        var broken = new ThemeLibrary(profile);
        Check(broken.Warning != null && !broken.Select("dark") && File.ReadAllText(saved) == "damaged",
            "protect unreadable settings");
        var blocked = new ThemeLibrary(saved);
        Check(!blocked.Select("dark") && blocked.Selected == "system" && blocked.Warning != null,
            "failed write keeps current selection");
    }
}
