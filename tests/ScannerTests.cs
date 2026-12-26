namespace DubDetective.Tests;

public static class ScannerTests
{
    private sealed class Recorder : IProgress<ScanProgress>
    {
        public List<ScanProgress> Updates { get; } = [];
        public void Report(ScanProgress value) => Updates.Add(value);
    }

    private static void Check(bool condition, string why)
    {
        if (!condition) throw new InvalidOperationException(why);
    }

    public static async Task Run()
    {
        var parsed = Probe.Parse("test.mkv", """
            {"streams":[
              {"index":0,"codec_type":"video"},
              {"index":1,"codec_type":"audio","codec_name":"aac","channels":6,
               "tags":{"language":"eng","title":" Commentary "},
               "disposition":{"default":1,"comment":1,"visual_impaired":1}},
              {"index":2,"codec_type":"subtitle","codec_name":"subrip",
               "tags":{"handler_name":"Caption track"},"disposition":{"forced":1,"hearing_impaired":1}},
              {"index":3,"codec_type":"attachment"}
            ]}
            """);
        Check(parsed.Error == null && parsed.Tracks.Count == 2, "Incorrect stream selection.");
        Check(parsed.Tracks[0] == new Track(1, "audio", "aac", "eng", "Commentary", true,
            Commentary: true, VisualImpaired: true, Channels: 6), "Audio metadata lost.");
        Check(parsed.Tracks[1] == new Track(2, "subtitle", "subrip", "und", "Caption track",
            Forced: true, HearingImpaired: true), "Subtitle metadata lost.");
        Check(Probe.Parse("blank.mkv", "{}").Error != null, "Missing stream list accepted.");
        Check(Probe.Parse("cover.mp4", """
            {"streams":[{"codec_type":"video","disposition":{"attached_pic":1}}]}
            """).Error != null, "Cover art mistaken for video.");

        var root = Directory.CreateTempSubdirectory("dub-scanner-").FullName;
        try
        {
            var season = Directory.CreateDirectory(Path.Combine(root, "S01")).FullName;
            string[] names = [
                "Film.MKV", "Film.Extended.mp4", "Film.Extended.en-US.forced.SRT", "Film.English.SDH.default.ass",
                "Film.spa.idx", "Film.spa.sub", "Film.hi.srt", "Film.en.HI.srt", "Film.srt",
                "Filming.fr.srt", "Film2.en.srt", "Film 2.en.srt", "Film.S01E01.en.srt", "Film Other.en.srt",
                "Other.en.vtt", "notes.txt", "music.mp3", "list.m3u8"
            ];
            foreach (var name in names) File.WriteAllText(Path.Combine(season, name), "fixture");
            File.WriteAllText(Path.Combine(root, "-A & B.m2ts"), "fixture");
            File.WriteAllText(Path.Combine(root, "Film.pt-BR.srt"), "fixture");
            var missing = Path.Combine(root, "missing");
            var progress = new Recorder();
            var files = await Scanner.ScanCoreAsync([root, season, season + Path.DirectorySeparatorChar, missing],
                (path, _) => Task.FromResult(new MediaFile(path, [])), progress, CancellationToken.None);
            Check(files.Count == 4 && files.Single(f => f.Error != null).Path == missing,
                "Overlapping roots, recursive discovery, extension filtering or missing folder failed.");
            Check(progress.Updates[0].Total == 0 && progress.Updates[^1] is { Total: 3, Done: 3 },
                "Missing discovery or completion progress.");
            var tracks = files.Single(f => f.Path.EndsWith("Film.MKV")).Tracks;
            Check(tracks.Count == 5, "Incorrect sidecar count.");
            Check(tracks.Count(t => t.Codec == "vobsub" && t.Language == "spa") == 1, "VobSub pair split.");
            Check(tracks.Any(t => t.Language == "hi" && !t.HearingImpaired), "Hindi treated as HI.");
            Check(tracks.Any(t => t.Language == "en" && t.HearingImpaired), "HI marker lost.");
            Check(tracks.Any(t => t.HearingImpaired && t.Default && t.Language == "english"), "SDH and default lost.");
            Check(tracks.Any(t => t.Language == "und" && t.Title == ""), "Unlabeled sidecar lost.");
            Check(files.Single(f => f.Path.EndsWith("Extended.mp4")).Tracks.Single() is
                { Language: "en", Forced: true, Title: "en-US.forced", ExternalPath: not null },
                "Longest base name or regional language failed.");
            Check((await Probe.ReadAsync(files[0].Path, Path.Combine(root, "missing-ffprobe"),
                CancellationToken.None)).Error != null, "Launch error not reported.");

            using var cancellation = new CancellationTokenSource();
            var calls = 0;
            var partial = await Scanner.ScanCoreAsync([root], (path, ct) =>
            {
                if (Interlocked.Increment(ref calls) == 1) return Task.FromResult(new MediaFile(path, []));
                cancellation.Cancel();
                ct.ThrowIfCancellationRequested();
                throw new InvalidOperationException("Cancellation did not reach the reader.");
            }, new Recorder(), cancellation.Token);
            Check(partial.Count == 1, "Cancellation did not retain completed reads.");
            Check((await Scanner.ScanAsync([root], "", new Recorder(), cancellation.Token)).Count == 0,
                "A canceled scan started work.");
            Check(names.All(name => File.ReadAllText(Path.Combine(season, name)) == "fixture"), "Input changed.");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
