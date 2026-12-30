using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace DubDetective;

public partial class MainWindow : Window
{
    private readonly List<string> folders = [];
    private readonly string probe;
    private CancellationTokenSource? running;
    private bool closing, partial, updating, changed, exporting, comparing;
    private ResultRow[] results = [], visible = [];
    private readonly DispatcherTimer searchDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private static App Desktop => (App)Application.Current!;
    private static Geometry IconFor(string key) => (Geometry)Desktop.FindResource(key)!;

    internal Appearance Appearance { get; }
    public MainWindow() : this(Program.ProbePath, ThemeStorage.DefaultDirectory) { }

    internal MainWindow(string probePath, string profile, string? defaultPath = null)
    {
        probe = probePath;
        Appearance = new Appearance(this, profile, defaultPath);
        updating = true;
        InitializeComponent();
        updating = false;
        WireLicense();
        AppearanceButton.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(AppearanceButton).Properties.PointerUpdateKind == PointerUpdateKind.RightButtonPressed)
            {
                e.Handled = true;
                Appearance.Library.Switch(AppAppearance.System);
            }
        }, RoutingStrategies.Tunnel);
        AppearanceButton.AddHandler(PointerReleasedEvent, (_, e) =>
            resetAppearance = e.KeyModifiers.HasFlag(KeyModifiers.Shift), RoutingStrategies.Tunnel);
        AppearanceButton.AddHandler(KeyDownEvent, (_, e) =>
            resetAppearance = e.KeyModifiers.HasFlag(KeyModifiers.Shift), RoutingStrategies.Tunnel);
        AppearanceButton.AddHandler(KeyUpEvent, (_, e) =>
            resetAppearance = e.KeyModifiers.HasFlag(KeyModifiers.Shift), RoutingStrategies.Tunnel);
        if (Screens.Primary is { } screen)
        {
            Width = Math.Min(Width, screen.WorkingArea.Width / screen.Scaling - 28);
            Height = Math.Min(Height, screen.WorkingArea.Height / screen.Scaling - 60);
        }
        SizeChanged += (_, _) => ArrangeToolbar();
        Report.SizeChanged += (_, _) => LimitDetails();
        ArrangeToolbar();
        DragDrop.AddDragOverHandler(this, (_, e) =>
        {
            if (!e.DataTransfer.Contains(DataFormat.File)) return;
            e.DragEffects = running == null ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        });
        DragDrop.AddDropHandler(this, (_, e) =>
        {
            if (running != null || !e.DataTransfer.Contains(DataFormat.File)) return;
            e.Handled = true;
            try
            {
                var paths = e.DataTransfer.TryGetFiles()?.OfType<IStorageFolder>()
                    .Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? [];
                if (paths.Length > 0) AddFolders(paths);
                else Notify("Drop a folder, or select Add folders.");
            }
            catch (Exception) { Notify("Could not open the dropped folder. Try Add folders."); }
        });
        AddHandler(KeyDownEvent, Shortcut, RoutingStrategies.Tunnel);
        searchDelay.Tick += (_, _) => Refresh();
        Closing += (_, e) =>
        {
            if (running == null && !exporting) return;
            e.Cancel = closing = true;
            Cancel();
        };
        Closed += (_, _) =>
        {
            Appearance.Changed -= ApplyAppearance;
            Appearance.Dispose();
            searchDelay.Stop();
        };
        if (OperatingSystem.IsWindows())
        {
            PropertyChanged += (_, e) =>
            {
                if (e.Property == ActualTransparencyLevelProperty) UpdateBackdrop();
            };
        }
        UpdateFolders();
        Appearance.Changed += ApplyAppearance;
        ApplyAppearance();
    }

    private bool resetAppearance;
    private void AppearanceClick(object? sender, RoutedEventArgs e)
    {
        Appearance.Library.ToggleAppearance(Appearance.IsDark, resetAppearance);
        resetAppearance = false;
    }

    private async void PaletteClick(object? sender, RoutedEventArgs e)
    {
        await Appearance.ShowDialogAsync(this, new ThemePicker(Appearance));
        if (IsVisible) PaletteButton.Focus();
    }

    private void ApplyAppearance()
    {
        AppearanceIcon.Data = IconFor(Appearance.IsDark ? "MoonIcon" : "SunIcon");
        string source = Appearance.HighContrast ? "High contrast" : Appearance.Library.Selected?.Name ??
            (Appearance.Library.Mode == AppAppearance.System ? "System Default" : "Manual");
        string label = $"App appearance: {(Appearance.IsDark ? "Dark" : "Light")} ({source})";
        string help = Appearance.Library.ToggleHelp(Appearance.IsDark) +
            (Appearance.HighContrast ? " High contrast takes priority." : "");
        ToolTip.SetTip(AppearanceButton, $"{label}\n{help}");
        AutomationProperties.SetName(AppearanceButton, label);
        AutomationProperties.SetHelpText(AppearanceButton, help);
        if (Appearance.Warning is { } warning) Notify(warning);
        Classes.Set("custom", !Appearance.HighContrast && Appearance.Library.Selected != null);
        if (!OperatingSystem.IsWindows()) return;
        TransparencyLevelHint = !Appearance.UseMica ? [WindowTransparencyLevel.None] :
            [WindowTransparencyLevel.Mica, WindowTransparencyLevel.None];
        UpdateBackdrop();
    }

    private void UpdateBackdrop()
    {
        if (Appearance.UseMica && ActualTransparencyLevel == WindowTransparencyLevel.Mica)
            Background = Brushes.Transparent;
        else ClearValue(BackgroundProperty);
    }

    private void Shortcut(object? sender, KeyEventArgs e)
    {
        if (Report.IsVisible && e.KeyModifiers == KeyModifiers.None && !StatusFilter.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.D && !SearchBox.IsKeyboardFocusWithin && DetailsButton.IsEnabled)
                ToggleDetails(null, e);
            else if (e.Key is Key.Down or Key.Up && !Divider.IsKeyboardFocusWithin &&
                     !Filters.IsKeyboardFocusWithin && !DetailsScroll.IsKeyboardFocusWithin &&
                     (!SearchBox.IsKeyboardFocusWithin || e.Key == Key.Down))
                MoveResult(e.Key == Key.Down ? 1 : -1);
            else return;
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers != KeyModifiers.Control) return;
        switch (e.Key)
        {
            case Key.O when AddButton.IsEnabled: Pick(null, e); break;
            case Key.Enter when ScanButton.IsEnabled: ScanClick(null, e); break;
            case Key.F when Report.IsVisible: SearchBox.Focus(); SearchBox.SelectAll(); break;
            case Key.E when Report.IsVisible && ExportButton.IsEnabled: Export(null, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private async void Pick(object? sender, RoutedEventArgs e)
    {
        try
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                { Title = "Add library folders", AllowMultiple = true });
            if (picked.Count == 0) return;
            var paths = picked.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
            if (paths.Length == 0) Notify("Select a folder with a local or mounted path.");
            else AddFolders(paths);
        }
        catch (Exception) { Notify("Folder picker unavailable. Try dropping folders here."); }
    }

    internal void AddFolders(IEnumerable<string> paths)
    {
        if (running != null) return;
        foreach (string path in paths)
        {
            string normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (folders.Contains(normalized, OperatingSystem.IsWindows()
                ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)) continue;
            folders.Add(normalized);
            changed = true;
        }
        UpdateFolders();
    }

    private void UpdateFolders()
    {
        FolderList.Children.Clear();
        foreach (var path in folders)
        {
            string name = new DirectoryInfo(path).Name;
            var remove = new Button { Content = new PathIcon { Data = IconFor("Close"), Width = 12, Height = 12 } };
            remove.Classes.Add("flat");
            ToolTip.SetTip(remove, "Remove from scan");
            AutomationProperties.SetName(remove, "Remove " + name + " from scan");
            remove.Click += (_, _) => { folders.Remove(path); changed = true; UpdateFolders(); };
            var line = new Grid { ColumnDefinitions = new("Auto,*,Auto"), Margin = new(9, 3, 0, 3), ColumnSpacing = 9 };
            var label = new TextBlock { Text = name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(label, path);
            Grid.SetColumn(label, 1);
            Grid.SetColumn(remove, 2);
            line.Children.Add(new PathIcon { Data = IconFor("Folder") });
            line.Children.Add(label);
            line.Children.Add(remove);
            FolderList.Children.Add(line);
        }
        bool any = folders.Count > 0;
        FolderButton.IsVisible = any;
        FolderLabel.Text = folders.Count == 1 ? new DirectoryInfo(folders[0]).Name : $"{folders.Count} folders";
        AutomationProperties.SetName(FolderButton, $"Manage library folders · {FolderLabel.Text}");
        if (!any) FolderButton.Flyout?.Hide();
        ScanButton.IsEnabled = any;
        AddButton.Classes.Set("accent", !any);
        ScanButton.Classes.Set("accent", any);
        WelcomeTitle.Text = any ? "Ready to scan" : "Check your media library";
        WelcomeMessage.Text = any ? "Choose Scan library to check all selected folders and their subfolders."
            : "Drop folders here or choose Add folders. Subfolders are included.";
        if (Report.IsVisible) ShowTotals();
        else Status.Text = any ? $"{folders.Count} folder{(folders.Count == 1 ? "" : "s")} selected" : "Ready";
    }

    private async void ScanClick(object? sender, RoutedEventArgs e)
    {
        if (running != null) Cancel();
        else await ScanAsync();
    }

    private void Cancel()
    {
        if (running == null) return;
        running.Cancel();
        ScanButton.IsEnabled = false;
        Stage.Text = "Stopping scan…";
    }

    internal async Task ScanAsync()
    {
        if (running != null || folders.Count == 0 || exporting) return;
        if (!File.Exists(probe))
        {
            Notify("FFprobe is missing. Restore the app folder beside the launcher.");
            return;
        }
        using var cancel = new CancellationTokenSource();
        running = cancel;
        var roots = folders.ToArray();
        FolderButton.IsEnabled = ExportButton.IsEnabled = AddButton.IsEnabled = false;
        ScanLabel.Text = "Cancel scan";
        ScanIcon.Data = IconFor("Close");
        Welcome.IsVisible = Report.IsVisible = false;
        KeyHint.IsVisible = CompleteIcon.IsVisible = false;
        ProgressPanel.IsVisible = true;
        Meter.IsIndeterminate = true;
        Stage.Text = "Looking for videos…";
        CurrentFile.Text = "";
        Status.Text = "Scanning subfolders";
        var progress = new Progress<ScanProgress>(p =>
        {
            if (running != cancel || comparing || cancel.IsCancellationRequested) return;
            Meter.IsIndeterminate = p.Total == 0;
            Stage.Text = p.Total == 0 ? $"Found {p.Done:N0} videos so far" : $"Checked {p.Done:N0} of {p.Total:N0} videos";
            if (p.Total > 0) Meter.Value = 100d * p.Done / p.Total;
            CurrentFile.Text = Path.GetFileName(p.Path);
            Status.Text = p.Total > 0 ? "Reading track metadata" : "Scanning subfolders";
        });
        try
        {
            var files = await Task.Run(() => Scanner.ScanAsync(roots, probe, progress, cancel.Token));
            bool stopped = cancel.IsCancellationRequested;
            if (closing) return;
            comparing = true;
            Stage.Text = stopped ? "Preparing partial results…" : "Comparing episodes…";
            Meter.IsIndeterminate = true;
            CurrentFile.Text = "";
            if (stopped) ScanButton.IsEnabled = false;
            var rows = await Task.Run(() => Analysis.Analyze(files, stopped ? default : cancel.Token)
                .Select(r => new ResultRow(r)).ToArray());
            results = rows;
            partial = stopped;
            changed = false;
            SetFilters();
            if (rows.Length == 0)
            {
                WelcomeTitle.Text = stopped ? "Scan canceled" : "No videos found";
                WelcomeMessage.Text = "Choose another folder or check that it contains supported video files.";
                Status.Text = stopped ? "No files checked" : "Scan complete";
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            Status.Text = "Comparison canceled. Previous results retained.";
        }
        catch (Exception ex)
        {
            Status.Text = "Scan interrupted. " + ex.Message;
        }
        finally
        {
            running = null;
            comparing = false;
            Meter.IsIndeterminate = ProgressPanel.IsVisible = false;
            Report.IsVisible = results.Length > 0;
            Welcome.IsVisible = !Report.IsVisible;
            ScanButton.IsEnabled = FolderButton.IsEnabled = AddButton.IsEnabled = true;
            ExportButton.IsEnabled = Report.IsVisible && visible.Length != 0;
            KeyHint.IsVisible = Report.IsVisible;
            ScanLabel.Text = "Scan library";
            ScanIcon.Data = IconFor("Scan");
            if (closing) Close();
        }
    }

    private void SetFilters()
    {
        updating = true;
        Filter Make(string name, Func<ResultRow, bool> predicate) =>
            new(name, predicate, results.Count(predicate));
        Filters.ItemsSource = new Filter[]
        {
            Make("All files", _ => true),
            Make("Flagged", r => !r.IsClear),
            Make("English audio", r => r.Has(Category.Audio)),
            Make("Subtitles", r => r.Has(Category.Subtitles)),
            Make("Track labels", r => r.Has(Category.Labels)),
            Make("Read errors", r => r.IsError),
            Make("Clear", r => r.IsClear)
        };
        Filters.SelectedIndex = results.Any(r => !r.IsClear) ? 1 : 0;
        StatusFilter.SelectedIndex = 0;
        SearchBox.Text = "";
        updating = false;
        Refresh();
    }

    private void ResetFilters(object? sender, RoutedEventArgs e)
    {
        updating = true;
        SearchBox.Text = "";
        StatusFilter.SelectedIndex = Filters.SelectedIndex = 0;
        updating = false;
        Refresh();
    }

    private void ChangeFilter(object? sender, SelectionChangedEventArgs e)
    {
        if (!updating && IsInitialized) Refresh();
    }

    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (updating || !IsInitialized) return;
        searchDelay.Stop();
        searchDelay.Start();
    }

    private void Refresh()
    {
        searchDelay.Stop();
        if (Filters.SelectedItem is not Filter filter) return;
        string search = SearchBox.Text?.Trim() ?? "";
        int index = StatusFilter.SelectedIndex;
        string? status = (StatusFilter.SelectedItem as ComboBoxItem)?.Content as string;
        var previous = ResultList.SelectedItem as ResultRow;
        visible = results.Where(r => filter.Matches(r) && (index <= 0 || r.Status == status) && r.Matches(search)).ToArray();
        if (sortColumn != null)
        {
            Func<ResultRow, string> key = sortColumn == NameSort ? r => r.Name : r => r.Status;
            var comparer = StringComparer.CurrentCultureIgnoreCase;
            visible = (descending ? visible.OrderByDescending(key, comparer) : visible.OrderBy(key, comparer)).ToArray();
        }
        for (int i = 0; i < visible.Length; i++) visible[i].Number = i + 1;
        ResultList.ItemsSource = visible;
        ResultList.SelectedItem = previous != null && visible.Contains(previous) ? previous : visible.FirstOrDefault();
        if (ResultList.SelectedItem != null) ResultList.ScrollIntoView(ResultList.SelectedItem);
        NoMatches.IsVisible = visible.Length == 0;
        DetailsButton.IsEnabled = !NoMatches.IsVisible;
        UpdateDetails();
        ExportButton.IsEnabled = !NoMatches.IsVisible && !exporting;
        ShowTotals();
    }

    private void Notify(string message)
    {
        CompleteIcon.IsVisible = false;
        Status.Text = message;
    }

    private void ShowTotals()
    {
        CompleteIcon.IsVisible = !changed && !partial;
        var summary = partial ? "Partial scan" : "Scan complete";
        Status.Text = changed ? "Folders changed. Scan again to update these results." :
            $"{summary}   ·   {results.Length:N0} items   ·   {results.Count(r => !r.IsClear):N0} flagged   ·   {visible.Length:N0} shown";
    }
}
