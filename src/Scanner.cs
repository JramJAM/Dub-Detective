using System.Diagnostics;

namespace DubDetective;

public static class Scanner
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly HashSet<string> Video = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mk3d", ".webm", ".mp4", ".m4v", ".mov", ".qt", ".3gp", ".3g2",
        ".avi", ".divx", ".wmv", ".asf", ".mpg", ".mpeg", ".mpe", ".vob", ".ts",
        ".mts", ".m2ts", ".m2t", ".flv", ".f4v", ".ogv", ".mxf", ".rm", ".rmvb"
    };

    private static readonly HashSet<string> Subtitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".vtt", ".ass", ".ssa", ".idx", ".sub", ".sup", ".smi", ".ttml", ".dfxp"
    };

    public static Task<IReadOnlyList<MediaFile>> ScanAsync(
        IReadOnlyList<string> folders, string probePath, IProgress<ScanProgress> progress, CancellationToken token)
        => ScanCoreAsync(folders, (path, ct) => Probe.ReadAsync(path, probePath, ct), progress, token);

    internal static async Task<IReadOnlyList<MediaFile>> ScanCoreAsync(
        IReadOnlyList<string> folders, Func<string, CancellationToken, Task<MediaFile>> read,
        IProgress<ScanProgress> progress, CancellationToken token)
    {
        var videos = new List<string>();
        var sidecars = new Dictionary<string, List<Track>>(Paths);
        var results = new List<MediaFile>();
        var pending = new Stack<string>(folders.Reverse());
        var seen = new HashSet<string>(Paths);
        var timer = Stopwatch.StartNew();

        while (pending.TryPop(out var folder) && !token.IsCancellationRequested)
        {
            try
            {
                var dir = new DirectoryInfo(folder);
                if (!seen.Add(Path.TrimEndingDirectorySeparator(dir.FullName))) continue;
                if (timer.ElapsedMilliseconds >= 100 || seen.Count == 1)
                {
                    progress.Report(new(videos.Count, 0, dir.FullName));
                    timer.Restart();
                }
                // Do not follow junctions, symlinks or other reparse points beneath a selected root.
                var localVideos = new Dictionary<string, List<string>>(Paths);
                var localSubs = new List<string>();
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    if (token.IsCancellationRequested) break;
                    if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    if (entry is DirectoryInfo) pending.Push(entry.FullName);
                    else if (Video.Contains(entry.Extension))
                    {
                        videos.Add(entry.FullName);
                        var stem = Path.GetFileNameWithoutExtension(entry.Name);
                        if (!localVideos.TryGetValue(stem, out var group)) localVideos.Add(stem, group = []);
                        group.Add(entry.FullName);
                    }
                    else if (Subtitles.Contains(entry.Extension)) localSubs.Add(entry.FullName);
                    if (timer.ElapsedMilliseconds >= 100)
                    {
                        progress.Report(new(videos.Count, 0, dir.FullName));
                        timer.Restart();
                    }
                }
                if (localVideos.Count > 0) MatchSidecars(localSubs, localVideos, sidecars, token);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                results.Add(new(folder, [], $"Cannot read folder. {e.Message}"));
            }
        }

        if (videos.Count > 0 && !token.IsCancellationRequested)
        {
            var done = 0;
            var gate = new object();
            progress.Report(new(0, videos.Count, videos[0]));
            timer.Restart();
            var options = new ParallelOptions { MaxDegreeOfParallelism = 2, CancellationToken = token };
            try
            {
                await Parallel.ForEachAsync(videos, options, async (path, ct) =>
                {
                    ct.ThrowIfCancellationRequested();
                    var file = await read(path, ct).ConfigureAwait(false);
                    if (sidecars.TryGetValue(path, out var extra))
                        file = file with { Tracks = [.. file.Tracks, .. extra] };
                    lock (gate)
                    {
                        results.Add(file);
                        done++;
                        if (timer.ElapsedMilliseconds >= 100 || done == videos.Count)
                        {
                            progress.Report(new(done, videos.Count, path));
                            timer.Restart();
                        }
                    }
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Completed reads remain available for review and export.
            }
        }
        results.Sort((a, b) => Paths.Compare(a.Path, b.Path));
        return results;
    }

    private static void MatchSidecars(List<string> files, Dictionary<string, List<string>> videos,
        Dictionary<string, List<Track>> sidecars, CancellationToken token)
    {
        var indexes = new HashSet<string>(
            files.Where(f => Path.GetExtension(f).Equals(".idx", StringComparison.OrdinalIgnoreCase))
                 .Select(f => Path.GetFileNameWithoutExtension(f)), Paths);
        files.Sort(Paths);
        foreach (var path in files)
        {
            if (token.IsCancellationRequested) return;
            var name = Path.GetFileNameWithoutExtension(path);
            var ext = Path.GetExtension(path)[1..].ToLowerInvariant();
            if (ext == "sub" && indexes.Contains(name)) continue;

            // Longest stem wins, e.g. Film.Extended.en.srt belongs to Film.Extended.mkv.
            for (var end = name.Length; end > 0; end--)
            {
                if (end != name.Length && name[end] is not ('.' or ' ' or '-' or '_')) continue;
                if (!videos.TryGetValue(name[..end], out var matches)) continue;
                var title = name[end..].Trim('.', ' ', '-', '_');
                var parts = title.ToLowerInvariant().Split(['.', ' ', '_', '-', '(', ')', '[', ']'],
                    StringSplitOptions.RemoveEmptyEntries);
                // A different episode or sequel is not a subtitle for this shorter name.
                if (parts.Length > 0 && parts[0].Any(char.IsAsciiDigit)) break;
                static bool IsLanguage(string token) => token is not ("cc" or "sdh" or "ad" or "forced" or "default")
                    && Analysis.LanguageName(token) != "Unknown";
                if (end < name.Length && name[end] != '.' && (parts.Length == 0 ||
                    (!IsLanguage(parts[0]) && parts[0] is not ("forced" or "force" or "default" or "sdh" or "cc"))))
                    break;
                var language = parts.FirstOrDefault(IsLanguage) ?? "und";
                bool forced = parts.Contains("forced") || parts.Contains("force");
                bool sdh = parts.Contains("sdh") || parts.Contains("cc")
                    || (language != "hi" && parts.Contains("hi"))
                    || (parts.Contains("hearing") && parts.Contains("impaired"));
                bool standard = parts.Contains("default");
                foreach (var video in matches)
                {
                    if (!sidecars.TryGetValue(video, out var tracks)) sidecars.Add(video, tracks = []);
                    tracks.Add(new(-1 - tracks.Count, "subtitle", ext == "idx" ? "vobsub" : ext,
                        language, title, standard, forced, HearingImpaired: sdh, ExternalPath: path));
                }
                break;
            }
        }
    }
}
