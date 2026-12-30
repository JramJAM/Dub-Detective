using System.Security.Cryptography;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DubDetective.Tests;

internal static partial class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Supply paths to ffmpeg and ffprobe.");
        bool native = args.Contains("--native");
        var builder = native ? DubDetective.Program.DesktopBuilder() :
            AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
        builder.SetupWithoutStarting();
        int exit = 1;
        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        Dispatcher.UIThread.Post(async () =>
        {
            var scratch = Directory.CreateTempSubdirectory("dub-check-");
            try
            {
                var root = Path.Combine(scratch.FullName, "Sample Library");
                string? target = args is [_, _, "--capture", var output, ..] ? output : null;
                if (target != null) Directory.CreateDirectory(target);
                ThemeLibraryTests.Run(scratch.FullName);
                Console.WriteLine("PASS independent theme files, ownership, replacement, persistence, imports, exports, privacy and recovery");
                AnalysisTests.Run();
                Console.WriteLine("PASS language, audio, label and episode rules");
                await ScannerTests.Run();
                Console.WriteLine("PASS metadata parser, folder discovery, sidecars, cancellation and failure cases");
                CheckCsv(scratch.FullName);
                Console.WriteLine("PASS CSV safety and export");
                await Task.Run(() => Fixtures.Create(root, Path.GetFullPath(args[0])));
                await TestApp(root, Path.GetFullPath(args[1]), native, target);
                Console.WriteLine("PASS end-to-end scan, filters, track view, license, layout and read-only media");
                exit = 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); }
            finally { scratch.Delete(true); stop.Cancel(); }
        });
        Dispatcher.UIThread.MainLoop(stop.Token);
        return exit;
    }

    private static void Check(bool pass, string why)
    {
        if (!pass) throw new InvalidOperationException(why);
    }

    private static void CheckCsv(string root)
    {
        string path = Path.Combine(root, "report.csv");
        ResultRow row = new(new(new("Clip, \"sample\".mkv", []),
            [new(Category.Labels, Severity.Review, "Check", " =formula")]));
        ReportWriter.Save(path, [row], true);
        string text = File.ReadAllText(path);
        Check(text.Contains("\"Clip, \"\"sample\"\".mkv\"") && text.Contains("\"' =formula\"") &&
            text.Contains("Partial"), "CSV escaping or formula guard failed");
        ReportWriter.Save(path, [new(new(new("Film.mp4", []), []))], false);
        Check(File.ReadAllText(path).Contains("Clear") && !File.ReadAllText(path).Contains("Clip"), "Replace report");
        string video = Path.Combine(root, "Film.mp4");
        File.WriteAllText(video, "unchanged");
        try { ReportWriter.Save(video, [row], false); throw new Exception("Overwrote video"); }
        catch (IOException) { Check(File.ReadAllText(video) == "unchanged", "Input modified"); }
    }

    private static async Task TestApp(string root, string probe, bool native, string? target)
    {
        Dictionary<string, string> Digests() => Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(p => p, p => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p))));
        var initial = Digests();
        Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        var profile = Path.Combine(Path.GetDirectoryName(root)!, "test-profile");
        var defaults = Path.Combine(Directory.CreateDirectory(Path.Combine(profile, "assets")).FullName, "JAM Themes.json");
        File.Copy(PaletteLibrary.DefaultPath, defaults);
        var window = new MainWindow(probe, profile, defaults) { ShowActivated = false, ShowInTaskbar = false,
            Width = 1280, Height = 800 };
        window.Show();
        await Settle();
        var selectedFolder = root;
        if (native)
        {
            Console.WriteLine($"Desktop backend: {window.PlatformImpl?.GetType().Assembly.GetName().Name}");
            var storage = window.StorageProvider;
            Check(storage.CanPickFolder && storage.CanOpen && storage.CanSave, "Folder, theme and report pickers");
            using var folder = await storage.TryGetFolderFromPathAsync(root);
            selectedFolder = folder?.TryGetLocalPath() ?? throw new IOException("No local folder path");
            Check(Path.TrimEndingDirectorySeparator(selectedFolder) == root, "Local folder path with spaces");
            Check(window.Clipboard != null, "Desktop clipboard service");
        }
        Check(window.Welcome.IsVisible && !window.ScanButton.IsEnabled, "Initial view");
        Capture("start");
        CheckHeader(window);
        await TestPicker(window, profile, defaults, target, native);
        if (!native)
        {
            await CheckFullscreenInput(window);
            var point = window.LicenseTarget.TranslatePoint(new Point(4, 4), window)!.Value;
            foreach (var flags in new[] { RawInputModifiers.None, RawInputModifiers.Shift })
            {
                window.MouseMove(point, flags);
                window.MouseDown(point, MouseButton.Left, flags);
                window.MouseUp(point, MouseButton.Left, flags);
                await Settle();
                Check(window.OwnedWindows.Any() == (flags == RawInputModifiers.Shift), "License click routing");
            }
        }
        else new LicenseWindow().Show(window);
        var license = window.OwnedWindows.OfType<LicenseWindow>().Single();
        Check(license.Terms.IsReadOnly && license.Terms.Text!.Contains("Software: JAM Dub Detective") &&
            license.Terms.Text.Contains("Copyright 2026 JramJAM"), "Embedded MIT + Commons Clause");
        license.Close();

        window.AddFolders([selectedFolder, root]);
        Check(window.FolderList.Children.Count == 1 && window.ScanButton.IsEnabled, "Folder selection");
        var scan = window.ScanAsync();
        Check(window.ProgressPanel.IsVisible && window.PaletteButton.IsEnabled, "Appearance available during scan");
        window.Appearance.Library.Select("day");
        window.UpdateLayout();
        Check(window.ActualThemeVariant == ThemeVariant.Light && window.ProgressPanel.IsVisible &&
            Ink(window.Meter.Foreground) == Ink(window.ScanButton.Presenter!.Background), "Scan appearance");
        window.Appearance.Library.Select("night");
        await scan;
        await Settle();
        Check(window.Report.IsVisible && window.ResultList.ItemCount == 8, $"Flagged items: {window.Status.Text}");
        var filters = window.Filters.Items.Cast<Filter>().ToArray();
        Check(filters.Select(f => f.Count).SequenceEqual([12, 8, 4, 4, 2, 1, 4]), "Real fixture counts");
        var rows = window.ResultList.Items.Cast<ResultRow>().ToArray();
        var chosen = rows.Single(r => r.Name.Contains("Lantern Bay"));
        Check(chosen.IsIssue && chosen.Has(Category.Audio) && chosen.Has(Category.Subtitles) &&
            chosen.Result.File.Tracks.Any(t => t.Commentary && t.Language == "eng"), "Commentary + missing subtitles");
        window.ResultList.SelectedItem = chosen;
        await Settle();
        Check(window.FileHeading.Text == chosen.Name && window.Findings.Children.Count == 2, "Show findings");
        await TestResults(window, target);
        Check(ReferenceEquals(window.ResultList.SelectedItem, chosen), "Keep current selection across themes");
        window.Appearance.Library.Switch(AppAppearance.Dark);
        await Settle();
        Capture("results");
        await CheckPowerView(window, chosen, native, target);

        string report = Path.Combine(Path.GetDirectoryName(root)!, "export.csv");
        ReportWriter.Save(report, rows, false);
        Check(File.ReadAllText(report).Contains("English Director Commentary"), "Track labels exported");
        window.Filters.SelectedIndex = 0;
        Check(window.ResultList.ItemCount == 12, "All files filter");
        window.SearchBox.Text = "Open Channel";
        await Settle();
        var sidecar = (ResultRow)window.ResultList.SelectedItem!;
        Check(window.ResultList.ItemCount == 1 && sidecar.IsClear &&
            sidecar.Result.File.Tracks.Any(t => t.ExternalPath?.EndsWith(".en.srt") ?? false), "Find external track");
        window.StatusFilter.SelectedIndex = 1;
        Check(window.NoMatches.IsVisible && !window.ExportButton.IsEnabled, "Empty filter");
        window.StatusFilter.SelectedIndex = 0;
        window.SearchBox.Text = "";
        window.Filters.SelectedIndex = 4;
        await Settle();
        Check(window.ResultList.ItemCount == 2 && window.ResultList.Items.Cast<ResultRow>().All(r => r.IsReview),
            "Missing and contradictory labels are review items");
        window.Width = 850;
        window.Height = 550;
        Click(window.AppearanceButton);
        if (!native) window.SetRenderScaling(1.25);
        await Settle();
        CheckHeader(window);
        Check(window.ActualThemeVariant == ThemeVariant.Light && window.SearchBox.Bounds.Width > 70 &&
            window.DetailsScroll.Viewport.Width > 200 && window.ScanButton.Bounds.Width >= 96, "Compact layout");
        Check(initial.Count == Digests().Count && Digests().All(pair => initial[pair.Key] == pair.Value), "Media changed");
        window.Appearance.Library.Select("night");
        window.Close();

        var missing = new MainWindow(Path.Combine(root, "no-reader"), profile, defaults);
        Check(missing.Appearance.Library.Selected?.Id == "night" && missing.Appearance.IsDark &&
            !missing.Appearance.UseMica, "Restore custom theme on restart");
        missing.Appearance.Library.Remove("night");
        Check(missing.Appearance.Library.Selected == null && missing.Appearance.Library.Mode == AppAppearance.System && Application.Current.RequestedThemeVariant == ThemeVariant.Default,
            "Removing selected theme restores desktop");
        missing.AddFolders([root]);
        await missing.ScanAsync();
        Check(missing.Status.Text!.Contains("missing"), "Missing reader notification");
        missing.Close();

        async Task Settle()
        {
            window.UpdateLayout();
            await Task.Delay(320);
            window.UpdateLayout();
        }

        void Capture(string name)
        {
            if (target == null) return;
            Check(window.ActualThemeVariant == ThemeVariant.Dark &&
                !window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains(root) == true),
                "Unexpected appearance or path in capture");
            using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
            bitmap.Render(window);
            using var stream = File.Open(Path.Combine(target, name + ".png"), FileMode.CreateNew, FileAccess.Write);
            bitmap.Save(stream, PngBitmapEncoderOptions.Default);
        }
    }
}
