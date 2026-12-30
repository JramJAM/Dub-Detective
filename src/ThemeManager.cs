using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace DubDetective;

internal sealed class ThemeManager : Window
{
    private static readonly FilePickerFileType Json = new("JSON files") { Patterns = ["*.json"] };
    private readonly Appearance appearance;
    private readonly Button export = new() { Content = "Export collection…" };
    private readonly TextBlock prompt = new() { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 3 };
    private readonly StackPanel confirm = new() { IsVisible = false, Spacing = 8 };
    private AppPalette? pending;
    private bool busy;

    internal readonly Button Add = new() { Content = "Add themes…", Classes = { "accent" } };
    internal readonly Button Dismiss = new() { Content = "Close", MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right, TabIndex = 3 };
    internal readonly Button Cancel = new() { Content = "Cancel", TabIndex = 2 };
    internal readonly Button Remove = new() { Content = "Remove", TabIndex = 2 };
    internal readonly TextBlock Status = new() { TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxLines = 3 };
    internal readonly StackPanel Rows = new() { Spacing = 6, Margin = new Thickness(0, 0, 6, 0) };

    internal ThemeManager(Appearance appearance)
    {
        this.appearance = appearance;
        Title = "Add/remove themes";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MinWidth = 340;
        MinHeight = 405;
        Width = 560;
        Height = 560;
        if (Screens.Primary is { } screen)
        {
            MaxWidth = Math.Max(MinWidth, screen.WorkingArea.Width / screen.Scaling - 32);
            MaxHeight = Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 60);
        }

        var header = new StackPanel
        {
            Spacing = 10, Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = "Your themes", FontSize = 22, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "Add themes to User Themes.json. Removing a theme changes the file shown beside its name.",
                    TextWrapping = TextWrapping.Wrap
                },
                new WrapPanel { Children = { Add, export } }
            }
        };
        Add.Margin = new Thickness(0, 0, 8, 0);
        confirm.Children.Add(prompt);
        confirm.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8,
            Children = { Cancel, Remove }
        });
        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0), Spacing = 8, Children = { confirm, Status, Dismiss } };
        var list = new ScrollViewer { Content = Rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        AutomationProperties.SetName(list, "Color themes");
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(prompt, AutomationLiveSetting.Assertive);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(20), Children = { header, footer, list } };

        Add.Click += async (_, _) => await Import();
        export.Click += async (_, _) => await Export();
        Cancel.Click += (_, _) => Reset(null);
        Remove.Click += (_, _) =>
        {
            if (pending != null) Populate(appearance.Library.Remove(pending.Id));
        };
        Dismiss.Click += (_, _) => Close();
        Closing += (_, e) => e.Cancel = busy;
        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            if (pending != null) Reset(null);
            else if (!busy) Close();
        };
        Loaded += (_, _) => Add.Focus();
        Populate(appearance.Warning);
    }

    private void Populate(string? message)
    {
        Rows.Children.Clear();
        foreach (var theme in appearance.Library.Themes.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            string name = theme.Name.ReplaceLineEndings(" ");
            string owner = appearance.Library.OwnerName(theme.Id);
            string id = theme.Id.ReplaceLineEndings(" ");
            var title = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, Spacing = 3,
                Children =
                {
                    new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = $"{theme.Mode} · {owner} · {id}", FontSize = 12, Classes = { "secondary" } }
                }
            };
            ToolTip.SetTip(title, $"{name}, {theme.Mode}\n{owner}\n{id}");
            var request = new Button { Content = "Remove…", Tag = theme.Id, Padding = new Thickness(9, 6), TabIndex = 1 };
            AutomationProperties.SetName(request, $"Remove {name}, {theme.Mode} from {owner} ({id})");
            request.Click += (_, _) => Confirm(theme);
            var save = ExportButton(theme);
            var commands = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, Children = { save, request }
            };
            DockPanel.SetDock(commands, Dock.Right);
            Rows.Children.Add(new Border
            {
                Classes = { "panel" }, Padding = new Thickness(10),
                Child = new DockPanel { Children = { commands, title } }
            });
        }
        Reset(message);
    }

    private Button ExportButton(AppPalette theme)
    {
        var button = new Button
        {
            Content = new PathIcon { Data = (Geometry)Application.Current!.FindResource("Export")! },
            Padding = new Thickness(9, 6), TabIndex = 1
        };
        string label = $"Export {theme.Name}, {theme.Mode} ({theme.Id})";
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        var single = new MenuItem { Header = "Export theme…" };
        single.Click += async (_, _) => await Export(theme);
        var items = new List<MenuItem> { single };
        if (appearance.Library.PartnerFor(theme) != null)
        {
            var together = new MenuItem { Header = "Export light and dark together…" };
            together.Click += async (_, _) => await Export(theme, linked: true);
            var separate = new MenuItem { Header = "Export light and dark separately…" };
            separate.Click += async (_, _) => await Run(async () =>
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Export light and dark as two JSON files"
                });
                if (folders.Count == 0) return;
                using var folder = folders[0];
                Feedback(folder.TryGetLocalPath() is string path
                    ? appearance.Library.ExportSeparate(path, theme.Id) : "Choose a local folder.");
            });
            items.Add(together);
            items.Add(separate);
        }
        button.Flyout = new MenuFlyout { ItemsSource = items };
        return button;
    }

    private Task Export(AppPalette? theme = null, bool linked = false) => Run(async () =>
    {
        var library = appearance.Library;
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = (theme == null ? "Export whole collection" : linked ? "Export light and dark together" : "Export theme")
                + " — choose a new file name",
            SuggestedFileName = theme == null ? "JAM Themes.json" : library.DefaultFileName(theme, linked),
            DefaultExtension = "json", FileTypeChoices = [Json], ShowOverwritePrompt = false
        });
        if (file == null) return;
        Feedback(file.TryGetLocalPath() is string path
            ? library.Export(path, theme?.Id, linked) : "Choose a local JSON file.");
    });

    internal Task Import(string? path = null) => Run(async () =>
    {
        if (path == null)
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Add themes", FileTypeFilter = [Json]
            });
            if (files.Count == 0) return;
            using var file = files[0];
            path = file.TryGetLocalPath();
            if (path == null) { Feedback("Choose a local JSON file."); return; }
        }
        Feedback("Reading themes…");
        Populate(await appearance.Library.ImportAsync(path));
    });

    private async Task Run(Func<Task> operation)
    {
        if (busy || pending != null) return;
        busy = true;
        Rows.IsEnabled = Add.IsEnabled = export.IsEnabled = Dismiss.IsEnabled = false;
        try { await operation(); }
        catch (OperationCanceledException) { }
        catch (Exception) { Feedback("Could not access the chosen location. Try a local file or folder."); }
        finally
        {
            busy = false;
            Rows.IsEnabled = Add.IsEnabled = export.IsEnabled = Dismiss.IsEnabled = true;
            Add.Focus();
        }
    }

    private void Confirm(AppPalette theme)
    {
        pending = theme;
        prompt.Text = $"Remove “{theme.Name}” ({theme.Mode}) from {appearance.Library.OwnerName(theme.Id)}?" +
            (theme == appearance.Library.Selected ? " This will restore System Default." : "");
        ToolTip.SetTip(prompt, prompt.Text);
        confirm.IsVisible = true;
        Feedback(null);
        Rows.IsEnabled = Add.IsEnabled = export.IsEnabled = false;
        Cancel.Focus();
    }

    private void Reset(string? message)
    {
        pending = null;
        confirm.IsVisible = false;
        Rows.IsEnabled = Add.IsEnabled = export.IsEnabled = !busy;
        Feedback(message ?? (Rows.Children.Count == 0 ? "No themes added yet." : null));
        if (IsLoaded && !busy) Add.Focus();
    }

    private void Feedback(string? message)
    {
        Status.Text = message;
        Status.IsVisible = !string.IsNullOrEmpty(message);
        ToolTip.SetTip(Status, message);
    }
}
