// SPDX-FileCopyrightText: 2026 JramJAM
// SPDX-License-Identifier: LicenseRef-MIT-Plus-Commons-Clause-1.0
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace DubDetective;

internal sealed partial class PaletteLibrary
{
    private static bool CanUseName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 250 ||
            name.Any(c => c < ' ' || "<>:\"/\\|?*".Contains(c))) return false;
        if (!OperatingSystem.IsWindows() && Encoding.UTF8.GetByteCount(name) > 250) return false;

        // Windows also reserves device names followed by an extension.
        string stem = name.Split('.', 2)[0].TrimEnd(' ').ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length == 4 && (stem[..3] is "COM" or "LPT") && "123456789¹²³".Contains(stem[3]));
    }

    internal static string DefaultFileName(string name) => CanUseName(name) ? name + ".json" : "theme.json";

    internal string DefaultFileName(AppPalette theme, bool linked) =>
        DefaultFileName(FileStem(theme, linked));

    private string FileStem(AppPalette theme, bool linked) =>
        !linked && Themes.Any(other => other.Dark != theme.Dark && ThemeLinks.Same(other.Name, theme.Name))
            ? $"{theme.Name} {theme.Mode}" : theme.Name;

    private JsonObject ExportDocument(string? id, bool linked)
    {
        var output = new JsonObject();
        foreach (var (key, value) in document)
            if (key is not ("themes" or "jamDefaultThemes")) output[key] = value?.DeepClone();
        var items = document["themes"]!.AsArray();
        JsonNode Copy(AppPalette item) =>
            items.First(t => t!["id"]!.ToString() == item.Id)!.DeepClone();

        if (id == null) output["themes"] = items.DeepClone();
        else
        {
            var theme = Find(id) ?? throw new InvalidDataException("Select a theme again.");
            if (!linked) output["themes"] = new JsonArray(Copy(theme));
            else
            {
                var other = PartnerFor(theme) ?? throw new InvalidDataException("Choose a linked theme.");
                output["themes"] = theme.Dark ? new JsonArray(Copy(other), Copy(theme))
                    : new JsonArray(Copy(theme), Copy(other));
            }
        }
        return output;
    }

    internal string Export(string path, string? id = null, bool linked = false)
    {
        try
        {
            if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
                return "Choose a JSON file.";
            if (Path.Exists(path)) return "File already exists. Choose a new name.";
            ThemeFile.Save(path, ExportDocument(id, linked), null);
            return id == null ? "Collection exported." : linked ? "Light and dark themes exported." : "Theme exported.";
        }
        catch (Exception ex) when (FileError(ex)) { return $"Could not export themes. {ex.Message}"; }
    }

    internal string ExportSeparate(string folder, string id)
    {
        if (Find(id) is not { } first || PartnerFor(first) is not { } second) return "Choose a linked theme.";
        var staged = new List<(string Temp, string Target)>();
        int published = 0;
        try
        {
            FileAccessPolicy.RejectLink(folder);
            foreach (var theme in new[] { first, second })
            {
                var name = FileStem(theme, false);
                if (!CanUseName(name)) return "Invalid file name. Export the variants individually.";
                var target = Path.Combine(folder, name + ".json");
                if (Path.Exists(target)) return "File already exists. Choose a different folder.";
                var temp = Path.Combine(folder, Path.GetRandomFileName());
                ThemeFile.Save(temp, ExportDocument(theme.Id, false), null);
                staged.Add((temp, target));
            }
            foreach (var (temp, target) in staged)
            {
                File.Move(temp, target);
                published++;
            }
            return "Light and dark themes exported separately.";
        }
        catch (Exception ex) when (FileError(ex)) { return $"Exported {published} of 2 files. {ex.Message}"; }
        finally
        {
            foreach (var (temp, _) in staged.Skip(published))
                try { File.Delete(temp); }
                catch (Exception ex) when (FileError(ex)) { /* Keep the unpublished copy if access changed. */ }
        }
    }
}
