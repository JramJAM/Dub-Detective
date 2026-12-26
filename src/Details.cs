using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace DubDetective;

public partial class MainWindow
{
    private static TextBlock Label(string text, string style = "", bool bold = false)
    {
        var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None };
        if (style.Length > 0) label.Classes.Add(style);
        if (bold) label.FontWeight = FontWeight.SemiBold;
        return label;
    }

    private void SelectResult(object? sender, SelectionChangedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResultRow row) return;
        FileHeading.Text = row.Name;
        ParentName.Text = new DirectoryInfo(Path.GetDirectoryName(row.FullPath) ?? row.FullPath).Name;
        ToolTip.SetTip(ParentName, row.FullPath);
        Findings.Children.Clear();
        Tracks.Children.Clear();
        DetailsScroll.ScrollToHome();
        if (row.IsClear) Findings.Children.Add(Label("No issues found in the metadata.", "clear", true));
        foreach (var finding in row.Result.Findings)
        {
            var content = new StackPanel { Spacing = 5 };
            content.Children.Add(Label(finding.Severity.ToString().ToUpperInvariant(),
                finding.Severity.ToString().ToLowerInvariant(), true));
            content.Children.Add(Label(finding.Title, bold: true));
            content.Children.Add(Label(finding.Evidence, "secondary"));
            var box = new Border { Child = content, CornerRadius = new(8), Padding = new(13, 11) };
            box.Bind(BackgroundProperty, box.GetResourceObservable("Inset"));
            Findings.Children.Add(box);
        }
        if (!row.IsError)
        {
            AddTracks("audio", "AUDIO");
            AddTracks("subtitle", "SUBTITLES");
            Tracks.Children.Add(Label("Labels can be wrong. Play the file to confirm spoken language or subtitle text.", "secondary"));
        }
        void AddTracks(string type, string heading)
        {
            var tracks = row.Result.File.Tracks.Where(t => t.Type == type).ToArray();
            Tracks.Children.Add(new TextBlock { Classes = { "section" }, Margin = new(0, 8, 0, 0),
                Text = $"{heading}   {tracks.Length}" });
            if (tracks.Length == 0) Tracks.Children.Add(Label("None detected", "secondary"));
            foreach (var track in tracks)
            {
                var group = new StackPanel { Spacing = 4 };
                group.Children.Add(Label(ResultRow.Format(track), bold: true));
                string title = track.ExternalPath != null ? Path.GetFileName(track.ExternalPath) : track.Title;
                if (title.Length > 0) group.Children.Add(Label(title, "secondary"));
                string flags = ResultRow.Flags(track);
                if (flags.Length > 0) group.Children.Add(Label(flags, "secondary", true));
                Tracks.Children.Add(group);
            }
        }
    }

    private void Locate(object? sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResultRow row) return;
        try
        {
            string parent = Path.GetDirectoryName(row.FullPath) ?? row.FullPath;
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException();
            var start = new ProcessStartInfo { UseShellExecute = false };
            if (OperatingSystem.IsWindows())
            {
                start.FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (Path.Exists(row.FullPath)) start.Arguments = $"/select,\"{row.FullPath}\"";
                else start.ArgumentList.Add(parent);
            }
            else
            {
                start.FileName = "xdg-open";
                start.ArgumentList.Add(parent);
            }
            using var process = Process.Start(start);
        }
        catch (Exception) { Status.Text = "Could not open the folder. Use Copy full path to locate the file."; }
    }

    private async void CopyPath(object? sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResultRow row) return;
        try
        {
            if (Clipboard == null) throw new InvalidOperationException();
            await Clipboard.SetTextAsync(row.FullPath);
            Status.Text = "Full path copied to clipboard.";
        }
        catch (Exception) { Status.Text = "Clipboard unavailable."; }
    }

    private async void Export(object? sender, RoutedEventArgs e)
    {
        if (exporting || running != null) return;
        Refresh();
        if (visible.Length == 0) return;
        var rows = visible;
        exporting = true;
        ScanButton.IsEnabled = ExportButton.IsEnabled = false;
        try
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export visible results with full file paths",
                DefaultExtension = "csv", SuggestedFileName = $"Dub Detective {DateTime.Now:yyyy-MM-dd}.csv",
                FileTypeChoices = [new FilePickerFileType("CSV report") { Patterns = ["*.csv"] }],
                ShowOverwritePrompt = true
            });
            if (file == null) return;
            var path = file.TryGetLocalPath() ?? throw new IOException("Choose a local CSV file.");
            await Task.Run(() => ReportWriter.Save(path, rows, partial));
            Status.Text = $"Exported {rows.Length:N0} items to {Path.GetFileName(path)}.";
        }
        catch (Exception ex) { Status.Text = "Export failed. " + ex.Message; }
        finally
        {
            exporting = false;
            ExportButton.IsEnabled = visible.Length > 0;
            ScanButton.IsEnabled = folders.Count > 0;
            if (closing) Close();
        }
    }
}
