namespace DubDetective.Tests;

public static class AnalysisTests
{
    private static Track Audio(string language = "eng", string title = "") => new(1, "audio", "aac", language, title);
    private static Track Sub(string language = "en", string title = "") => new(2, "subtitle", "srt", language, title);
    private static MediaFile Episode(int number, params Track[] subtitles)
        => new($"Series.S01E{number:00}.mkv", [Audio(), .. subtitles]);
    private static IReadOnlyList<Finding> Inspect(params Track[] tracks)
        => Analysis.Analyze([new("Film.mkv", tracks)])[0].Findings;
    private static ResultRow Row(params Track[] tracks)
        => new(Analysis.Analyze([new(Path.Combine("Library", "Films", "Film.mkv"), tracks)])[0]);

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException($"Analysis test failed — {message}");
    }

    public static void Run()
    {
        foreach (var code in new[] { "en", "ENG", " eN_US ", "en-GB", "English" })
            Check(Analysis.LanguageName(code) == "English", code);
        foreach (var code in new[] { "", "und", "mul", "??", "zxx", "en-other-tag" })
            Check(Analysis.LanguageName(code) == "Unknown", code);
        Check(Analysis.LanguageName("fre") == "French" && Analysis.LanguageName("fra") == "French", "ISO aliases");
        Check(Analysis.LanguageName("zh-Hant-TW") == "Chinese", "script and region");
        Check(Analysis.Analyze([]).Count == 0, "empty library");
        Check(Inspect(Audio("eng", "English Director’s Cut"), Sub("fr", "French")).Count == 0, "clean movie");
        Check(Inspect(Audio("eng", "English 5.1"), Audio("en", "Director Commentary")).Count == 0, "regular dub and commentary");
        Check(Inspect().Single() is { Category: Category.Audio, Severity: Severity.Issue }, "silent file");
        Check(Inspect(Audio("jpn")).Single() is { Category: Category.Audio, Severity: Severity.Issue }, "no English tag");

        foreach (var alternate in new[]
        {
            Audio("eng", "Director's Commentary"), Audio() with { Commentary = true },
            Audio("en", "English Audio Description"), Audio("eng", "English AD"),
            Audio() with { VisualImpaired = true }
        })
        {
            var findings = Inspect(Audio("ja"), alternate);
            Check(findings.Single().Severity == Severity.Issue && findings[0].Evidence.Contains("commentary"),
                "alternate English audio alone should not count");
            Check(Row(alternate, Audio("ja")).MainAudio == "Japanese +1" && Row(alternate).MainAudio == "None",
                "special audio cannot represent the main language");
        }
        Check(Row(Audio(), Audio("ja"), Sub() with { Default = true },
            Sub("fr") with { ExternalPath = "Film.fr.srt", Forced = true, HearingImpaired = true },
            Sub("fr") with { Forced = true }) is
            { Folder: "Films", MainAudio: "English +1", Subtitles: "English +2",
              SubFlags: "Default · External · Forced · Hearing impaired" }, "result columns include all subtitle flags");
        Check(Row(Audio("und", "English"), Sub("und") with { ExternalPath = "Film.srt" }) is
            { MainAudio: "Unknown", Subtitles: "Unknown", SubFlags: "External" }, "uncertain labels are present");
        Check(Row(Audio("en", "Japanese"), Sub("fr", "English")) is
            { MainAudio: "English?", Subtitles: "French?" }, "conflicting labels remain uncertain");
        Check(Row() is { MainAudio: "None", Subtitles: "None", SubFlags: "—" }, "absent tracks");
        var unknown = Inspect(Audio("jpn"), Audio("und", "English Stereo"));
        Check(unknown.Count == 2 && unknown.All(f => f.Severity == Severity.Review) &&
            unknown.Any(f => f.Category == Category.Labels && f.Evidence.Contains("English")), "ambiguous main audio");
        foreach (var track in new[] { Audio("ja", "English"), Audio("eng", "Japanese"), Audio("eng", "Español") })
        {
            var conflict = Inspect(track);
            Check(conflict.Count == 2 && conflict.All(f => f.Severity == Severity.Review) &&
                conflict.Any(f => f.Category == Category.Labels), "contradictory audio label");
        }
        Check(Inspect(Audio(), Sub("en", "French SDH")).Single().Category == Category.Labels, "subtitle conflict");
        Check(Inspect(Audio(), Sub("und") with { ExternalPath = "Film.srt" })
            .Single().Evidence.Contains("Film.srt"), "unknown sidecar label");
        Check(Inspect(Audio(), Sub("en", "English Forced")).Single().Category == Category.Subtitles, "missing forced flag");
        Check(Inspect(Audio(), Sub("en", "Non-forced"), Sub("zh", "Mandarin")).Count == 0, "compatible descriptions");
        Check(Inspect(Audio(), Sub("en", "English Forced") with { Forced = true }).Count == 0, "matching forced flag");
        Check(Inspect(Audio() with { Default = true }, Audio("fr") with { Default = true })
            .Single().Category == Category.Audio, "multiple default tracks");
        Check(Inspect(Audio(), Sub() with { Default = true }, Sub() with { Default = true, ExternalPath = "Film.en.default.srt" })
            .Count == 0, "independent external and embedded defaults");

        var results = Analysis.Analyze([
            Episode(1, Sub("eng")), Episode(2, Sub("en-US") with { ExternalPath = "Series.S01E02.en.srt" }),
            Episode(3), new("Series.S01E04.mkv", [], "Unreadable")
        ]);
        Check(results.Take(2).All(r => r.Findings.Count == 0), "sidecar equivalent to embedded subtitles");
        Check(results[2].Findings.Single() is { Category: Category.Subtitles, Severity: Severity.Issue } &&
            results[2].Findings[0].Evidence.Contains("2 of 3"), "missing episode subtitles");
        Check(results[3].Findings.Single() is { Category: Category.ReadError, Severity: Severity.Error }, "failed read isolated");
        Check(new ResultRow(results[3]) is { MainAudio: "—", Subtitles: "—", SubFlags: "—" }, "unavailable tracks");
        var languages = Analysis.Analyze([Episode(1, Sub()), Episode(2, Sub()), Episode(3, Sub("de"))]);
        Check(languages[2].Findings.Single().Title.Contains("English"), "missing common language");
        foreach (var sub in new[] { Sub("und"), Sub("ja", "English") })
        {
            var ambiguous = Analysis.Analyze([Episode(1, Sub()), Episode(2, Sub()), Episode(3, sub)]);
            Check(ambiguous[2].Findings.Single().Category == Category.Labels, "unclear subtitles are not missing");
        }
        foreach (var sub in new[] { Sub() with { Forced = true }, Sub() with { Default = true }, Sub() with { HearingImpaired = true } })
        {
            var different = Analysis.Analyze([Episode(1, Sub()), Episode(2, Sub()), Episode(3, sub)]);
            Check(different.Take(2).All(r => r.Findings.Count == 0) &&
                different[2].Findings.Single() is { Category: Category.Subtitles, Severity: Severity.Review }, "subtitle dispositions");
        }
        var pair = Analysis.Analyze([new("Series 1x01.mkv", [Audio(), Sub()]), new("Series - 1x02.mp4", [Audio()])]);
        Check(pair[1].Findings.Single().Severity == Severity.Review, "pair is not conclusive");
        var tie = Analysis.Analyze([Episode(1, Sub()), Episode(2, Sub()), Episode(3, Sub("de")), Episode(4, Sub("de"))]);
        Check(tie.All(r => r.Findings.Single().Severity == Severity.Review), "split languages without a majority");
        var flags = Analysis.Analyze([Episode(1, Sub()), Episode(2, Sub() with { Forced = true }),
            Episode(3, Sub() with { Default = true })]);
        Check(flags.All(r => r.Findings.Single().Severity == Severity.Review), "split flags without a majority");
        var isolated = Analysis.Analyze([
            Episode(1, Sub()), new("Series.S02E02.mkv", [Audio()]), new("Other.S01E02.mkv", [Audio()]),
            new("Elsewhere/Series.S01E03.mkv", [Audio()]), new("Film 2021.mkv", [Audio(), Sub()]),
            new("Film 2022.mkv", [Audio()]), Episode(2), new("Series.S01E02.Extended.mkv", [Audio()])
        ]);
        Check(isolated.All(r => r.Findings.Count == 0), "unrelated movies, series, seasons, folders and duplicates");

        try
        {
            Analysis.Analyze([Episode(1)], new CancellationToken(true));
            throw new InvalidOperationException("Cancellation not respected.");
        }
        catch (OperationCanceledException) { }
    }
}
