namespace DubDetective;

public enum Category { Audio, Subtitles, Labels, ReadError }
public enum Severity { Review, Issue, Error }

public sealed record Finding(Category Category, Severity Severity, string Title, string Evidence);

public sealed record Track(int Index, string Type, string Codec, string Language, string Title,
    bool Default = false, bool Forced = false, bool Commentary = false,
    bool HearingImpaired = false, bool VisualImpaired = false, string? ExternalPath = null,
    int Channels = 0);

public sealed record MediaFile(string Path, IReadOnlyList<Track> Tracks, string? Error = null);
public sealed record FileResult(MediaFile File, IReadOnlyList<Finding> Findings);
public sealed record ScanProgress(int Done, int Total, string Path);
