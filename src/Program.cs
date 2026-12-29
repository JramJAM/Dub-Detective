using Avalonia;
using System.Diagnostics;

namespace DubDetective;

internal static class Program
{
    internal static string ProbePath => Path.Combine(AppContext.BaseDirectory, "app",
        OperatingSystem.IsWindows() ? "ffprobe.exe" : "ffprobe");

    internal static AppBuilder DesktopBuilder() =>
        AppBuilder.Configure<App>().UsePlatformDetect().UseWaylandWithFallback();

    [STAThread]
    public static int Main(string[] args)
    {
        var builder = DesktopBuilder();
        if (args is not ["--check-install"]) return builder.StartWithClassicDesktopLifetime(args);
        var isolated = Directory.CreateTempSubdirectory("dub-install-");
        try
        {
            builder.SetupWithoutStarting();
            var window = new MainWindow(ProbePath, isolated.FullName);
            using var license = typeof(App).Assembly.GetManifestResourceStream("DubDetective.License");
            bool loaded = window.Icon != null && !window.ScanButton.IsEnabled && license is { Length: > 0 }
                && window.AppearanceIcon.Data != null && window.PaletteButton.Content != null
                && window.Appearance.Warning == null && window.Appearance.Library.Themes.Count == 26
                && window.Appearance.Library.CreatePreviews(false) is { Count: 13 } cards
                && cards.All(card => !card.Current.Dark && card.Alternate?.Dark == true);
            window.Close();
            using var process = Process.Start(new ProcessStartInfo(ProbePath, "-version")
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
            if (process == null) return 2;
            string output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return loaded && output.StartsWith("ffprobe version ") && process.ExitCode == 0 ? 0 : 1;
        }
        catch (Exception) { return 2; }
        finally { isolated.Delete(true); }
    }
}
