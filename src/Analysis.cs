using System.Globalization;
using System.Text.RegularExpressions;

namespace DubDetective;

/// <summary>Examines labels and track dispositions. No media content is decoded.</summary>
public static partial class Analysis
{
    private const string Unknown = "Unknown";
    private const string English = "English";
    private static readonly Dictionary<string, string> Languages = BuildLanguages();

    private static Dictionary<string, string> BuildLanguages()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.NeutralCultures))
        {
            if (culture.Name.Length == 0 || culture.Name.Contains('-')) continue;
            var name = culture.EnglishName;
            names.TryAdd(culture.TwoLetterISOLanguageName, name);
            names.TryAdd(culture.ThreeLetterISOLanguageName, name);
            names.TryAdd(name, name);
        }

        // Containers often use the bibliographic ISO 639-2 codes. Keep the common
        // names stable across platforms with different installed culture data.
        string[] aliases =
        [
            "English en eng", "Spanish es spa español castellano", "French fr fra fre français",
            "German de deu ger deutsch", "Italian it ita italiano", "Japanese ja jpn 日本語",
            "Korean ko kor 한국어", "Chinese zh zho chi 中文", "Cantonese yue", "Mandarin cmn",
            "Portuguese pt por português", "Dutch nl nld dut nederlands", "Russian ru rus русский",
            "Arabic ar ara العربية", "Hindi hi hin हिन्दी", "Turkish tr tur türkçe", "Polish pl pol polski",
            "Ukrainian uk ukr українська", "Swedish sv swe svenska", "Danish da dan dansk",
            "Finnish fi fin suomi", "Norwegian no nor norsk", "Thai th tha", "Vietnamese vi vie",
            "Indonesian id ind", "Hungarian hu hun magyar", "Hebrew he heb", "Tamil ta tam",
            "Telugu te tel", "Bengali bn ben", "Catalan ca cat català", "Greek el ell gre",
            "Albanian sq sqi alb", "Armenian hy hye arm", "Basque eu eus baq", "Burmese my mya bur",
            "Czech cs ces cze", "Georgian ka kat geo", "Icelandic is isl ice", "Welsh cy cym wel",
            "Macedonian mk mkd mac", "Māori mi mri mao", "Malay ms msa may", "Persian fa fas per",
            "Romanian ro ron rum", "Slovak sk slk slo", "Tibetan bo bod tib"
        ];
        foreach (var row in aliases)
        {
            var tokens = row.Split(' ');
            foreach (var token in tokens) names[token] = tokens[0];
        }
        foreach (var token in new[] { "und", "zxx", "mul", "mis", "unknown" }) names.Remove(token);
        return names;
    }

    public static string LanguageName(string code)
    {
        if (string.IsNullOrWhiteSpace(code)) return Unknown;
        var key = code.Trim();
        if (Languages.TryGetValue(key, out var name)) return name;
        var separator = key.AsSpan().IndexOfAny('-', '_');
        return separator is 2 or 3 && RegionSuffix().IsMatch(key)
            ? Languages.GetValueOrDefault(key[..separator], Unknown) : Unknown;
    }

    [GeneratedRegex(@"^[A-Za-z]{2,3}(?:[-_](?:[A-Za-z]{2,4}|\d{3}))+$")]
    private static partial Regex RegionSuffix();

    [GeneratedRegex(@"(?<!\p{L})(?:commentar(?:y|ies)|commentaire|comentarios?|kommentar)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CommentaryTitle();

    [GeneratedRegex(@"(?<!\p{L})(?:audio[\s._-]*description|descriptive[\s._-]*audio|described[\s._-]*(?:audio|video)|visually[\s._-]*impaired|AD)(?!\p{L})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DescriptionTitle();

    [GeneratedRegex(@"(?<!\p{L})(?:(?<negative>non|not|no)[\s._-]*)?forced(?!\p{L})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ForcedTitle();

    [GeneratedRegex(@"[\p{L}\p{M}]+")]
    private static partial Regex Words();

    public static bool IsCommentary(Track track) => track.Commentary || CommentaryTitle().IsMatch(track.Title);

    internal static bool IsSpecialAudio(Track track) =>
        IsCommentary(track) || track.VisualImpaired || DescriptionTitle().IsMatch(track.Title);

    internal static string DisplayLanguage(Track track)
    {
        var name = LanguageName(track.Language);
        return HasLanguageConflict(name, Hint(track.Title)) ? name + "?" : name;
    }

    private static bool HasLanguageConflict(string name, string? hint) =>
        hint != null && name != Unknown && hint != name &&
        (name, hint) is not ("Chinese", "Mandarin" or "Cantonese") and not ("Mandarin" or "Cantonese", "Chinese");

    private static string? Hint(string title)
    {
        string? hint = null;
        foreach (Match word in Words().Matches(title))
        {
            // Short words such as "it" and "no", and codec names like AAC, are
            // poor evidence of language. Only allow familiar codes at the start.
            string token = word.Value;
            if (token.Length <= 3 && token.All(char.IsAsciiLetter) &&
                (word.Index > 1 || token.ToLowerInvariant() is not
                    ("eng" or "jpn" or "spa" or "ger" or "deu" or "fra" or "fre" or "ita" or
                     "por" or "chi" or "zho" or "kor" or "rus" or "ara" or "hin"))) continue;
            if (!Languages.TryGetValue(token, out var name)) continue;
            if (hint != null && hint != name) return null;
            hint = name;
        }
        return hint;
    }

    [Flags]
    private enum SubtitleFlags { Regular = 1, Forced = 2, Default = 4, HearingImpaired = 8 }

    private sealed class Inspection(MediaFile file)
    {
        public MediaFile File { get; } = file;
        public List<Finding> Findings { get; } = [];
        public Dictionary<string, SubtitleFlags> Subtitles { get; } = [];
        public bool UncertainSubtitle { get; set; }
        public bool HasSubtitles => Subtitles.Count > 0 || UncertainSubtitle;
    }

    public static IReadOnlyList<FileResult> Analyze(IReadOnlyList<MediaFile> files,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var results = new FileResult[files.Count];
        var groups = new Dictionary<(string Folder, string Series, int Season), List<(int Number, Inspection Item)>>();
        for (int i = 0; i < files.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var file = files[i];
            if (file.Error != null)
            {
                results[i] = new(file, [new(Category.ReadError, Severity.Error, "Could not read media", file.Error)]);
                continue;
            }
            var item = Inspect(file, cancellationToken);
            results[i] = new(file, item.Findings);
            var match = Episode().Match(Path.GetFileNameWithoutExtension(file.Path));
            if (!match.Success) continue;
            var series = Separators().Replace(match.Groups["series"].Value, " ").Trim().ToUpperInvariant();
            var key = (Path.GetDirectoryName(file.Path) ?? "", series, int.Parse(match.Groups["season"].Value, CultureInfo.InvariantCulture));
            if (!groups.TryGetValue(key, out var group)) groups.Add(key, group = []);
            group.Add((int.Parse(match.Groups["episode"].Value, CultureInfo.InvariantCulture), item));
        }
        foreach (var group in groups.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (group.Count < 2) continue;
            // Multiple cuts or duplicate copies must not outvote other episodes.
            var episodes = group.GroupBy(x => x.Number).Where(g => g.Count() == 1)
                .Select(g => g.First().Item).ToArray();
            if (episodes.Length > 1) Compare(episodes, cancellationToken);
        }
        return results;
    }

    [GeneratedRegex(@"^(?<series>.*?)(?<![\p{L}\d])(?:s(?<season>[0-9]{1,3})[ ._-]*e|(?<season>[0-9]{1,2})x)(?<episode>[0-9]{1,4})(?![\p{L}\d])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Episode();

    [GeneratedRegex(@"[\s._-]+")]
    private static partial Regex Separators();

    private static Inspection Inspect(MediaFile file, CancellationToken token)
    {
        var item = new Inspection(file);
        var findings = item.Findings;
        bool audio = false, english = false, uncertain = false, alternateEnglish = false;
        var labeledAudio = new HashSet<string>();
        foreach (var track in file.Tracks)
        {
            token.ThrowIfCancellationRequested();
            if (track.Type is not ("audio" or "subtitle")) continue;
            string label = track.ExternalPath is null
                ? $"{(track.Type == "audio" ? "Audio" : "Subtitle")} #{track.Index}"
                : $"Sidecar {Path.GetFileName(track.ExternalPath)}";
            string name = LanguageName(track.Language);
            string? hint = Hint(track.Title);
            bool conflict = HasLanguageConflict(name, hint);
            if (name == Unknown)
            {
                string evidence = string.IsNullOrWhiteSpace(track.Language) || track.Language.Equals("und", StringComparison.OrdinalIgnoreCase)
                    ? $"{label} has no language label." : $"{label} has an unclear language label “{track.Language}”.";
                if (hint != null) evidence += $" Its title suggests {hint}.";
                findings.Add(new(Category.Labels, Severity.Review, "Unclear track language", evidence));
            }
            else if (conflict)
            {
                findings.Add(new(Category.Labels, Severity.Review, "Language and title disagree",
                    $"{label} is tagged {name}, but its title suggests {hint}. Check the track before relabeling it."));
            }

            if (track.Type == "audio")
            {
                audio = true;
                if (IsSpecialAudio(track))
                {
                    alternateEnglish |= name == English && !conflict;
                    if (track.Default)
                        findings.Add(new(Category.Audio, Severity.Review, "Special audio is the default",
                            $"{label} is marked default and appears to be commentary or audio description."));
                }
                else if (name == Unknown || conflict) uncertain = true;
                else if (name == English) english = true;
                else labeledAudio.Add(name);
            }
            else
            {
                if (name == Unknown || conflict) item.UncertainSubtitle = true;
                else
                {
                    var flags = track.Forced ? SubtitleFlags.Forced : SubtitleFlags.Regular;
                    if (track.Default) flags |= SubtitleFlags.Default;
                    if (track.HearingImpaired) flags |= SubtitleFlags.HearingImpaired;
                    item.Subtitles[name] = item.Subtitles.GetValueOrDefault(name) | flags;
                }
                if (!track.Forced && track.ExternalPath == null &&
                    ForcedTitle().Match(track.Title) is { Success: true } match && !match.Groups["negative"].Success)
                    findings.Add(new(Category.Subtitles, Severity.Review, "Check forced subtitle flag",
                        $"{label} mentions “forced” in its title but the forced flag is off."));
            }
        }

        if (!audio)
            findings.Insert(0, new(Category.Audio, Severity.Issue, "No audio tracks", "No audio stream was reported for this file."));
        else if (!english)
        {
            string evidence = alternateEnglish ? "An English tag appears on commentary or audio description. " : "";
            evidence += uncertain ? "A main track has missing, unclear or conflicting language information."
                : labeledAudio.Count > 0 ? $"Main audio labels include {string.Join(", ", labeledAudio)}."
                : "Only commentary or audio description tracks were identified.";
            findings.Insert(0, new(Category.Audio, uncertain ? Severity.Review : Severity.Issue,
                uncertain ? "English audio uncertain" : "No main audio tagged English", evidence));
        }

        foreach (var group in file.Tracks.Where(t => t.Default && t.Type is "audio" or "subtitle")
                     .GroupBy(t => (t.Type, External: t.ExternalPath != null)))
        {
            int count = group.Count();
            if (count < 2) continue;
            string kind = group.Key.External ? "external" : "embedded";
            findings.Add(new(group.Key.Type == "audio" ? Category.Audio : Category.Subtitles,
                Severity.Review, $"Multiple default {group.Key.Type} tracks",
                $"{count} {kind} {group.Key.Type} tracks are marked default. Players may choose different tracks."));
        }
        return item;
    }

    private static void Compare(Inspection[] episodes, CancellationToken token)
    {
        int count = episodes.Length;
        int withSubtitles = episodes.Count(e => e.HasSubtitles);
        var languages = episodes.SelectMany(e => e.Subtitles).GroupBy(p => p.Key)
            .ToDictionary(g => g.Key, g => (Count: g.Count(), Patterns: g.GroupBy(p => p.Value)
                .ToDictionary(p => p.Key, p => p.Count())));
        var usual = languages.Where(p => p.Value.Count > count / 2).ToArray();
        bool uncertainGroup = episodes.Any(e => e.UncertainSubtitle);
        foreach (var episode in episodes)
        {
            token.ThrowIfCancellationRequested();
            if (!episode.HasSubtitles)
            {
                if (withSubtitles > 0)
                    episode.Findings.Add(new(Category.Subtitles,
                        withSubtitles > count / 2 ? Severity.Issue : Severity.Review, "No subtitles for this episode",
                        $"{withSubtitles} of {count} episodes in this season and folder have embedded or external subtitles."));
                continue;
            }
            if (episode.UncertainSubtitle) continue;
            foreach (var (language, stats) in usual)
            {
                if (!episode.Subtitles.ContainsKey(language))
                    episode.Findings.Add(new(Category.Subtitles, Severity.Issue, $"No {language} subtitles labeled",
                        $"{stats.Count} of {count} episodes in this season and folder have subtitles labeled {language}."));
            }
            foreach (var (language, flags) in episode.Subtitles)
            {
                var stats = languages[language];
                if (!uncertainGroup && usual.Length == 0 && stats.Count < withSubtitles)
                    episode.Findings.Add(new(Category.Subtitles, Severity.Review, $"{language} subtitles differ",
                        $"{stats.Count} of {count} episodes have subtitles labeled {language}. No language is present on most episodes."));
                if (stats.Patterns.Count < 2) continue;
                var (pattern, frequency) = stats.Patterns.MaxBy(p => p.Value);
                bool majority = frequency > stats.Count / 2;
                if (majority && pattern == flags) continue;
                var comparison = majority
                    ? $"{frequency} of {stats.Count} episodes with {language} subtitles have {Describe(pattern)}."
                    : $"{stats.Patterns[flags]} of {stats.Count} episodes with {language} subtitles use these flags. No combination has a majority.";
                episode.Findings.Add(new(Category.Subtitles, Severity.Review, $"{language} subtitle flags differ",
                    $"This episode has {Describe(flags)}. {comparison}"));
            }
        }
    }

    private static string Describe(SubtitleFlags flags)
    {
        List<string> names = [];
        if (flags.HasFlag(SubtitleFlags.Regular)) names.Add("non-forced");
        if (flags.HasFlag(SubtitleFlags.Forced)) names.Add("forced");
        if (flags.HasFlag(SubtitleFlags.Default)) names.Add("default");
        if (flags.HasFlag(SubtitleFlags.HearingImpaired)) names.Add("hearing impaired");
        return string.Join(", ", names) + " subtitles";
    }
}
