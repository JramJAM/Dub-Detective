using System.Text;

namespace DubDetective;

internal sealed record Filter(string Name, Func<ResultRow, bool> Matches, int Count);

internal sealed class ResultRow(FileResult result)
{
    internal FileResult Result { get; } = result;
    public int Number { get; set; }
    public string FullPath => Result.File.Path;
    public string Name => Path.GetFileName(FullPath) is { Length: > 0 } name ? name : FullPath;
    public string Folder => Path.GetFileName(Path.GetDirectoryName(FullPath)) is { Length: > 0 } folder
        ? folder : Path.GetPathRoot(FullPath) ?? "";
    public string MainAudio { get; } = TrackLanguage(result.File, "audio");
    public string Subtitles { get; } = TrackLanguage(result.File, "subtitle");
    public string SubFlags { get; } = SubtitleFlags(result.File);
    public string Status { get; } = result.Findings.Count == 0 ? "Clear" : result.Findings.Max(f => f.Severity).ToString();
    public bool IsIssue => Status == "Issue";
    public bool IsReview => Status == "Review";
    public bool IsError => Status == "Error";
    public bool IsClear => Status == "Clear";
    public string Summary => IsClear
        ? TrackSummary
        : Result.Findings[0].Title + (Result.Findings.Count > 1 ? $"   +{Result.Findings.Count - 1}" : "");
    private string TrackSummary => $"{Result.File.Tracks.Count(t => t.Type == "audio")} audio  ·  " +
        $"{Result.File.Tracks.Count(t => t.Type == "subtitle")} subtitle tracks";
    public bool Has(Category category) => Result.Findings.Any(f => f.Category == category);

    private static string TrackLanguage(MediaFile file, string type)
    {
        if (file.Error != null) return "—";
        Track? first = null;
        int count = 0;
        foreach (var track in file.Tracks)
        {
            if (track.Type != type) continue;
            count++;
            // The extra count includes alternate mixes, but they cannot represent the main audio.
            if (first == null && (type != "audio" || !Analysis.IsSpecialAudio(track))) first = track;
        }
        if (first == null) return "None";
        return Analysis.DisplayLanguage(first) + (count > 1 ? $" +{count - 1}" : "");
    }

    private static string SubtitleFlags(MediaFile file)
    {
        if (file.Error != null) return "—";
        var flags = file.Tracks.Where(t => t.Type == "subtitle")
            .SelectMany(t => FlagNames(t, includeExternal: true)).Distinct();
        return string.Join(" · ", flags) is { Length: > 0 } summary ? summary : "—";
    }

    public bool Matches(string search)
    {
        bool HasText(string s) => s.Contains(search, StringComparison.OrdinalIgnoreCase);
        return search.Length == 0 || HasText(FullPath) || HasText(SubFlags) ||
            Result.Findings.Any(f => HasText(f.Title) || HasText(f.Evidence)) ||
            Result.File.Tracks.Any(t => HasText(t.Title) || HasText(t.Language) || HasText(t.Codec) ||
                HasText(Analysis.LanguageName(t.Language)) || HasText(t.ExternalPath ?? "") || HasText(Flags(t)));
    }

    public static string Flags(Track t) => string.Join(" · ", FlagNames(t, includeExternal: false));

    private static IEnumerable<string> FlagNames(Track t, bool includeExternal)
    {
        if (includeExternal && t.ExternalPath != null) yield return "External";
        if (t.Default) yield return "Default";
        if (t.Forced) yield return "Forced";
        if (Analysis.IsCommentary(t)) yield return "Commentary";
        if (t.HearingImpaired) yield return "Hearing impaired";
        if (t.VisualImpaired) yield return "Audio description";
    }

    public static string Format(Track t)
    {
        var parts = new List<string> { t.ExternalPath == null ? $"#{t.Index}" : "External",
            Analysis.LanguageName(t.Language), t.Language, t.Codec.ToUpperInvariant() };
        if (t.Channels > 0) parts.Add($"{t.Channels} ch");
        return string.Join("  ·  ", parts.Where(p => p.Length > 0));
    }
}

internal static class ReportWriter
{
    public static void Save(string path, IReadOnlyList<ResultRow> rows, bool partial)
    {
        if (!Path.GetExtension(path).Equals(".csv", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a filename ending in .csv.");
        // Never open an existing file for writing. Replacing the directory entry
        // also keeps a hard link or symlink to media from being followed.
        string scratch = Path.Combine(Path.GetDirectoryName(path)!, $".dub-{Guid.NewGuid():N}.tmp");
        using var file = new FileStream(scratch, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (var writer = new StreamWriter(file, new UTF8Encoding(true)))
            {
                writer.WriteLine("Scan,Path,Status,Category,Finding,Evidence,Tracks");
                foreach (var row in rows)
                {
                    var tracks = string.Join(" | ", row.Result.File.Tracks.Select(t =>
                        $"{t.Type} {ResultRow.Format(t)} {ResultRow.Flags(t)} {t.ExternalPath ?? t.Title}".Trim()));
                    foreach (var finding in row.Result.Findings.DefaultIfEmpty())
                        writer.WriteLine(string.Join(",", new[] { partial ? "Partial" : "Complete", row.FullPath,
                            finding?.Severity.ToString() ?? "Clear", finding?.Category.ToString() ?? "",
                            finding?.Title ?? "", finding?.Evidence ?? "", tracks }.Select(Cell)));
                }
            }
            File.Move(scratch, path, overwrite: true);
        }
        finally
        {
            file.Dispose();
            File.Delete(scratch);
        }
    }

    private static string Cell(string value)
    {
        var trimmed = value.AsSpan().TrimStart();
        if (trimmed.Length > 0 && trimmed[0] is '=' or '+' or '-' or '@') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
