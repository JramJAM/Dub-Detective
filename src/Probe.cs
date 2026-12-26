using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace DubDetective;

internal static class Probe
{
    // Keep this allowlist aligned with Scanner.Video. Exclude playlists and network protocols,
    // even for files whose extension misrepresents the actual format.
    private const string Formats =
        "matroska,webm,mov,mp4,m4a,3gp,3g2,mj2,avi,asf,mpeg,mpegts,flv,ogg,mxf,rm";

    internal static async Task<MediaFile> ReadAsync(string path, string executable, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            ArgumentList =
            {
                "-v", "error", "-protocol_whitelist", "file", "-format_whitelist", Formats,
                "-show_entries", "stream=index,codec_name,codec_type,channels:stream_tags=language,title,handler_name:" +
                    "stream_disposition=default,forced,comment,hearing_impaired,visual_impaired,attached_pic",
                "-of", "json", "-i", Path.GetFullPath(path)
            }
        };
        start.Environment.Remove("FFREPORT");
        using var process = new Process { StartInfo = start };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));

        void Stop()
        {
            try { if (!process.HasExited) process.Kill(); }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
        }

        try
        {
            process.Start();
            using var stop = timeout.Token.Register(Stop);
            process.StandardInput.Close();
            var stdout = ReadLimitedAsync(process.StandardOutput, 4 * 1024 * 1024, Stop, timeout.Token);
            var stderr = ReadLimitedAsync(process.StandardError, 65536, Stop, timeout.Token);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(timeout.Token)).ConfigureAwait(false);
            timeout.Token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                var reason = (await stderr).Trim();
                if (reason.Length > 512) reason = reason[..512] + "…";
                return new(path, [], reason.Length == 0 ? $"ffprobe exited with code {process.ExitCode}." : reason);
            }
            return Parse(path, await stdout);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or OperationCanceledException
                                    or Win32Exception or JsonException or InvalidDataException)
        {
            Stop();
            token.ThrowIfCancellationRequested();
            return new(path, [], timeout.IsCancellationRequested
                ? "ffprobe timed out after 45 seconds." : $"Cannot read metadata. {e.Message}");
        }
    }

    private static async Task<string> ReadLimitedAsync(StreamReader reader, int limit, Action stop, CancellationToken token)
    {
        var buffer = new char[8192];
        var output = new StringBuilder();
        while (await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false) is > 0 and var count)
        {
            if (output.Length + count > limit)
            {
                stop();
                throw new InvalidDataException("ffprobe output exceeded the size limit.");
            }
            output.Append(buffer, 0, count);
        }
        return output.ToString();
    }

    internal static MediaFile Parse(string path, string json)
    {
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
            return new(path, [], "ffprobe did not return a stream list.");

        var tracks = new List<Track>();
        var video = false;
        foreach (var stream in streams.EnumerateArray())
        {
            stream.TryGetProperty("tags", out var tags);
            stream.TryGetProperty("disposition", out var disposition);
            bool Flag(string name) => Number(disposition, name) == 1;
            var type = Text(stream, "codec_type");
            if (type == "video" && !Flag("attached_pic")) video = true;
            if (type is not ("audio" or "subtitle")) continue;

            var language = Text(tags, "language");
            var title = Text(tags, "title");
            if (title.Length == 0) title = Text(tags, "handler_name");
            tracks.Add(new(Number(stream, "index"), type, Text(stream, "codec_name"),
                language.Length == 0 ? "und" : language, title,
                Flag("default"), Flag("forced"), Flag("comment"), Flag("hearing_impaired"),
                Flag("visual_impaired"), Channels: Number(stream, "channels")));
        }
        return new(path, tracks, video ? null : "No video stream found.");
    }

    private static int Number(JsonElement obj, string key)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) ? n : 0;

    private static string Text(JsonElement obj, string key)
        => obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(key, out var value)
            && value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim() : "";
}
