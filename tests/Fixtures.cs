using System.Diagnostics;

namespace DubDetective.Tests;

internal static class Fixtures
{
    public static void Create(string root, string ffmpeg)
    {
        var harbor = Directory.CreateDirectory(Path.Combine(root, "Glass Harbor")).FullName;
        var ridge = Directory.CreateDirectory(Path.Combine(root, "Signal Ridge")).FullName;
        var films = Directory.CreateDirectory(Path.Combine(root, "Films")).FullName;

        // Use the genuine sidecar as the source of embedded cues too.
        const string pilot = "Signal Ridge S02E01 - Open Channel";
        var cues = Path.Combine(ridge, pilot + ".en.srt");
        using (var writer = new StreamWriter(File.Open(cues, FileMode.CreateNew, FileAccess.Write)))
            writer.WriteLine("1\n00:00:00,000 --> 00:00:00,350\n[Wind]");

        Clip(harbor, "Glass Harbor S01E01 - The Crossing.mkv");
        Clip(harbor, "Glass Harbor S01E02 - Low Water.mkv");
        Clip(harbor, "Glass Harbor S01E03 - Lantern Bay.mkv", "jpn", "Japanese", null, commentary: true);
        Clip(harbor, "Glass Harbor S01E04 - Beacon Point.mkv", flags: "forced");
        Clip(harbor, "Glass Harbor S01E05 - First Light.mkv", "und", "Main mix");

        Clip(ridge, pilot + ".mp4", subtitles: null);
        Clip(ridge, "Signal Ridge S02E02 - After Midnight.mkv", "spa", "English", flags: "0");
        Clip(ridge, "Signal Ridge S02E03 - Relay Station.mkv", subtitles: "spa", flags: "0");
        Clip(ridge, "Signal Ridge S02E04 - The Return.mkv");

        Clip(films, "A Map of Winter.mp4", "fra", "French", null);
        Clip(films, "Orbit of June.mp4", subtitles: null);
        using var broken = File.Open(Path.Combine(films, "The Last Switchboard.mkv"), FileMode.CreateNew, FileAccess.Write);
        broken.Write("Incomplete recording"u8);

        void Clip(string folder, string filename, string audio = "eng", string title = "English",
            string? subtitles = "eng", string flags = "default", bool commentary = false)
        {
            var start = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };
            start.Environment.Remove("FFREPORT");
            void Add(params string[] args)
            {
                foreach (var arg in args) start.ArgumentList.Add(arg);
            }

            Add("-nostdin", "-n", "-v", "error",
                "-f", "lavfi", "-i", "color=c=navy:s=64x48:r=5:d=0.4",
                "-f", "lavfi", "-i", "anullsrc=r=16000:cl=mono:d=0.4");
            if (subtitles != null) Add("-i", cues);
            Add("-map", "0:v", "-map", "1:a", "-c:v", "mpeg4", "-threads:v", "1", "-c:a", "aac",
                "-metadata:s:a:0", $"language={audio}", "-metadata:s:a:0", $"title={title}",
                "-metadata:s:a:0", $"handler_name={title}", "-disposition:a:0", "default");
            if (commentary)
                Add("-map", "1:a", "-metadata:s:a:1", "language=eng",
                    "-metadata:s:a:1", "title=English Director Commentary", "-disposition:a:1", "comment");
            if (subtitles != null)
                Add("-map", "2:s", "-c:s", "copy", "-metadata:s:s:0", $"language={subtitles}",
                    "-disposition:s:0", flags);
            Add(Path.Combine(folder, filename));

            using var process = Process.Start(start) ?? throw new IOException("Cannot start ffmpeg.");
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new IOException($"Cannot generate {filename}. {error}");
        }
    }
}
