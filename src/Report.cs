using Avalonia.Media;
using System.Text;

namespace DubDetective;

internal sealed record Filter(string Name, Geometry Icon, Func<ResultRow, bool> Matches, int Count);

internal sealed class ResultRow(FileResult result)
{
    internal FileResult Result { get; } = result;
    public string FullPath => Result.File.Path;
    public string Name => Path.GetFileName(FullPath) is { Length: > 0 } name ? name : FullPath;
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

    public bool Matches(string search)
    {
        bool HasText(string s) => s.Contains(search, StringComparison.OrdinalIgnoreCase);
        return search.Length == 0 || HasText(FullPath) ||
            Result.Findings.Any(f => HasText(f.Title) || HasText(f.Evidence)) ||
            Result.File.Tracks.Any(t => HasText(t.Title) || HasText(t.Language) || HasText(t.Codec) ||
                HasText(Analysis.LanguageName(t.Language)) || HasText(t.ExternalPath ?? "") || HasText(Flags(t)));
    }

    public static string Flags(Track t)
    {
        List<string> flags = [];
        if (t.Default) flags.Add("Default");
        if (t.Forced) flags.Add("Forced");
        if (Analysis.IsCommentary(t)) flags.Add("Commentary");
        if (t.HearingImpaired) flags.Add("Hearing impaired");
        if (t.VisualImpaired) flags.Add("Audio description");
        return string.Join(" · ", flags);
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
