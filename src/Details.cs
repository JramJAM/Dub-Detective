using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace DubDetective;

public partial class MainWindow
{
    private static TextBlock DetailText(string text, string style = "", bool bold = false)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.None
        };
        if (style.Length > 0) label.Classes.Add(style);
        if (bold) label.FontWeight = FontWeight.SemiBold;
        return label;
    }

    private static PathIcon DetailIcon(string key, string brush = "Muted", int size = 14)
    {
        var icon = new PathIcon { Data = IconFor(key), Width = size, Height = size };
        icon.Bind(ForegroundProperty, icon.GetResourceObservable(brush));
        return icon;
    }

    private static Grid DetailLine(string columns, double gap, params Control[] cells)
    {
        var line = new Grid { ColumnDefinitions = new(columns), ColumnSpacing = gap };
        for (int i = 0; i < cells.Length; i++)
        {
            Grid.SetColumn(cells[i], i);
            line.Children.Add(cells[i]);
        }
        return line;
    }

    private static Border DetailRow(Control content, int padding, bool divider = true)
    {
        var row = new Border
        {
            Child = content, Padding = new(0, padding), BorderThickness = new(0, 0, 0, divider ? 1 : 0)
        };
        row.Bind(Border.BorderBrushProperty, row.GetResourceObservable("Divider"));
        return row;
    }

    private void SelectResult(object? sender, SelectionChangedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResultRow row) return;
        FileHeading.Text = row.Name;
        ToolTip.SetTip(FileHeading, row.FullPath);
        int index = ResultList.SelectedIndex;
        ResultPosition.Text = $"{index + 1:N0} / {visible.Length:N0}";
        PreviousButton.IsEnabled = index > 0;
        NextButton.IsEnabled = index >= 0 && index + 1 < visible.Length;
        var findings = row.Result.Findings;
        FindingsTitle.Text = $"FINDINGS   {findings.Count}";
        Findings.Children.Clear();
        Tracks.Children.Clear();
        DetailsScroll.ScrollToHome();
        if (row.IsClear)
            Findings.Children.Add(DetailLine("Auto,*", 8, DetailIcon("Check", "Clear"),
                DetailText("No issues found in the metadata.", "clear", true)));
        for (int i = 0; i < findings.Count; i++)
        {
            var finding = findings[i];
            string category = finding.Category == Category.ReadError ? "Alert" : finding.Category.ToString();
            string severity = finding.Severity.ToString();
            var symbol = DetailIcon(category, size: 16);
            ToolTip.SetTip(symbol, finding.Category == Category.ReadError ? "Read error" : category);
            var title = DetailText(finding.Title, bold: true);
            title.FontSize = 13;
            var status = DetailLine("Auto,Auto", 5, DetailIcon(severity + "Icon", severity, 13),
                DetailText(severity, severity.ToLowerInvariant(), true));
            var heading = DetailLine("Auto,*,Auto", 10, symbol, title, status);
            var evidence = DetailText(finding.Evidence, "secondary");
            evidence.Margin = new(26, 0, 0, 0);
            Findings.Children.Add(DetailRow(new StackPanel { Spacing = 2, Children = { heading, evidence } },
                6, i + 1 < findings.Count));
        }
        if (row.IsError) return;
        AddTracks("audio", "AUDIO");
        AddTracks("subtitle", "SUBTITLES");
        Tracks.Children.Add(DetailLine("Auto,*", 7, DetailIcon("Alert", size: 12),
            DetailText("Confirm spoken language and subtitle text in a player.", "secondary")));

        void AddTracks(string type, string heading)
        {
            var tracks = row.Result.File.Tracks.Where(t => t.Type == type).ToArray();
            var section = DetailText($"{heading}   {tracks.Length}", "section");
            section.Margin = new(0, Tracks.Children.Count == 0 ? 0 : 6, 0, 4);
            Tracks.Children.Add(section);
            if (tracks.Length == 0)
                Tracks.Children.Add(DetailRow(DetailLine("Auto,*", 8, DetailIcon(type == "audio" ? "Audio" : "Subtitles"),
                    DetailText("None detected", "secondary")), 4, false));
            foreach (var track in tracks)
            {
                string number = track.ExternalPath == null ? $"#{track.Index}" : "External";
                string codec = track.Codec.ToUpperInvariant();
                if (track.Channels > 0) codec += (codec.Length > 0 ? " · " : "") + $"{track.Channels} ch";
                var language = DetailText("");
                language.Inlines!.Add(new Run(Analysis.LanguageName(track.Language)) { FontWeight = FontWeight.SemiBold });
                if (track.Language.Length > 0)
                    language.Inlines.Add(new Run(" " + track.Language));
                var title = DetailText(Path.GetFileName(track.ExternalPath) ?? track.Title, "secondary");
                if (track.ExternalPath != null) ToolTip.SetTip(title, track.ExternalPath);
                var line = DetailLine("54,1.7*,1*,3*,1.45*", 6, DetailText(number, "secondary"), language,
                    DetailText(codec, "secondary"), title, DetailText(ResultRow.Flags(track), "accentText"));
                Tracks.Children.Add(DetailRow(line, 5));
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
        catch (Exception) { Notify("Could not open the folder. Use Copy full path to locate the file."); }
    }

    private async void CopyPath(object? sender, RoutedEventArgs e)
    {
        if (ResultList.SelectedItem is not ResultRow row) return;
        try
        {
            if (Clipboard == null) throw new InvalidOperationException();
            await Clipboard.SetTextAsync(row.FullPath);
            Notify("Full path copied to clipboard.");
        }
        catch (Exception) { Notify("Clipboard unavailable."); }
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
            Notify($"Exported {rows.Length:N0} items to {Path.GetFileName(path)}.");
        }
        catch (Exception ex) { Notify("Export failed. " + ex.Message); }
        finally
        {
            exporting = false;
            ExportButton.IsEnabled = visible.Length > 0;
            ScanButton.IsEnabled = folders.Count > 0;
            if (closing) Close();
        }
    }
}
