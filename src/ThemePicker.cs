using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace DubDetective;

internal sealed class ThemePicker : Window
{
    private readonly Appearance appearance;
    private readonly TextBlock hint = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock warning = new() { TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Grid choices = new() { RowSpacing = 14, ColumnSpacing = 14, Margin = new Thickness(4), VerticalAlignment = VerticalAlignment.Top };
    private readonly ScrollViewer viewport = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private IReadOnlyList<AppPalette>? catalog;
    private bool compact;

    internal readonly List<Card> Cards = [];
    internal readonly TextBlock Status = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 6, 4) };
    internal readonly Button Manage = new() { Content = "Add/remove themes", TabIndex = int.MaxValue - 1 };
    internal readonly Button Done = new() { Content = "Done", Classes = { "accent" }, MinWidth = 80, TabIndex = int.MaxValue };
    internal ThemeManager? Manager { get; private set; }
    internal int Columns => choices.ColumnDefinitions.Count;

    public ThemePicker(Appearance appearance)
    {
        this.appearance = appearance;
        appearance.Library.Reload();
        Title = "Color themes — JAM Dub Detective";
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        MinWidth = 340;
        MinHeight = 310;
        compact = appearance.Library.Themes.Count == 0;
        SizePicker();

        var heading = new WrapPanel();
        heading.Children.Add(new TextBlock
        {
            Text = "Color themes", FontSize = 23, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 16, 0)
        });
        heading.Children.Add(hint);
        var header = new StackPanel { Children = { heading, warning }, Margin = new Thickness(4, 0, 4, 10) };
        actions.Children.Add(Manage);
        actions.Children.Add(Done);
        var footer = new DockPanel { Children = { actions, Status }, Margin = new Thickness(4, 10, 4, 0) };
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        viewport.Content = choices;
        Content = new DockPanel { Margin = new Thickness(18, 15), Children = { header, footer, viewport } };
        AutomationProperties.SetName(choices, "Color themes");
        AutomationProperties.SetLiveSetting(Status, AutomationLiveSetting.Polite);
        AutomationProperties.SetLiveSetting(warning, AutomationLiveSetting.Polite);

        viewport.SizeChanged += (_, _) => Reflow();
        Manage.Click += async (_, _) =>
        {
            if (Manager != null) return;
            Manager = new ThemeManager(appearance);
            try { await appearance.ShowDialogAsync(this, Manager); }
            finally
            {
                Manager = null;
                if (IsVisible) Manage.Focus();
            }
        };
        Done.Click += (_, _) => Close();
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Loaded += (_, _) =>
        {
            appearance.Changed += Refresh;
            Refresh();
            var current = Cards.FirstOrDefault(c => c.Option.Classes.Contains("chosen")) ?? Cards[0];
            current.Option.Focus();
            current.Root.BringIntoView();
        };
        Closed += (_, _) => appearance.Changed -= Refresh;
        Refresh();
    }

    private void SizePicker()
    {
        var screen = Owner is Window owner ? Screens.ScreenFromWindow(owner) : Screens.Primary;
        if (screen != null)
        {
            MaxHeight = Math.Max(MinHeight, screen.WorkingArea.Height / screen.Scaling - 60);
            MaxWidth = Math.Max(MinWidth, screen.WorkingArea.Width / screen.Scaling - 32);
        }
        Width = Math.Min(MaxWidth, compact ? 640 : 1056);
        Height = Math.Min(MaxHeight, compact ? MinHeight : 730);
        if (IsVisible && screen != null)
        {
            var area = screen.WorkingArea;
            Position = new PixelPoint(area.X + (int)Math.Max(0, (area.Width - Width * screen.Scaling) / 2),
                area.Y + (int)Math.Max(0, (area.Height - Height * screen.Scaling) / 2));
        }
    }

    private void Refresh()
    {
        var library = appearance.Library;
        if (catalog != library.Themes)
        {
            catalog = library.Themes;
            if (compact && catalog.Count > 0)
            {
                compact = false;
                SizePicker();
            }
            var previews = library.CreatePreviews(appearance.IsDark, Cards.Select(c => c.Preview));
            choices.Children.Clear();
            Cards.Clear();
            AddCard(null);
            foreach (var preview in previews) AddCard(preview);
            Reflow(true);
        }
        bool renamed = false;
        foreach (var card in Cards)
        {
            if (card.Preview?.FollowMode(appearance.IsDark) == true)
            {
                renamed |= card.Preview.ChangesName;
                card.Render();
            }
            MarkSelection(card);
        }
        if (renamed) Resort();
        hint.Text = appearance.HighContrast ? "High contrast is active. Your choice will apply when it ends."
            : library.Themes.Count == 0 ? "Use Add/remove themes to import a JSON theme or collection."
            : Cards.Any(c => c.Toggle != null) ? "Use the sun or moon to preview. Select a card to apply it."
            : "Choose a theme to apply it immediately.";
        Status.Text = library.SelectionLabel.ReplaceLineEndings(" ") + " selected.";
        ToolTip.SetTip(Status, Status.Text);
        warning.Text = appearance.Warning;
        warning.IsVisible = warning.Text != null;
        ToolTip.SetTip(warning, warning.Text);
    }

    private void MarkSelection(Card card)
    {
        bool selected = appearance.Library.Mode == AppAppearance.System && card.Preview?.Current == appearance.Library.Selected;
        card.Option.Classes.Set("chosen", selected);
        card.Check.IsVisible = selected;
        card.Sample.IsVisible = !appearance.HighContrast && card.Preview != null;
        AutomationProperties.SetHelpText(card.Option, (selected ? "Selected. " : "Apply this theme. ") + card.Description.Text);
    }

    private void AddCard(PalettePreview? preview)
    {
        var card = new Card(preview);
        card.Option.Click += (_, _) => Select(card);
        if (card.Toggle != null) card.Toggle.Click += (_, _) =>
        {
            preview!.Toggle();
            card.Render();
            MarkSelection(card);
            if (preview.ChangesName) Resort();
            Reveal(card);
        };
        Cards.Add(card);
        choices.Children.Add(card.Root);
    }

    private void Resort()
    {
        Cards.Sort((a, b) => PalettePreview.Compare(a.Preview, b.Preview));
        Reflow(true);
    }

    private void Reflow(bool force = false)
    {
        double width = viewport.Bounds.Width;
        DockPanel.SetDock(actions, width < 470 ? Dock.Bottom : Dock.Right);
        int columns = Math.Clamp((int)(width / 300), 1, 3);
        if (!force && Columns == columns) return;

        // Reposition existing controls to preserve focus on resize or when a pair changes name.
        choices.ColumnDefinitions.Clear();
        choices.RowDefinitions.Clear();
        for (int c = 0; c < columns; c++) choices.ColumnDefinitions.Add(new ColumnDefinition());
        for (int i = 0; i < Cards.Count; i++)
        {
            var card = Cards[i];
            if (i == 0 || (i - 1) % columns == 0) choices.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(card.Root, i == 0 ? 0 : 1 + (i - 1) / columns);
            Grid.SetColumn(card.Root, i == 0 ? 0 : (i - 1) % columns);
            Grid.SetColumnSpan(card.Root, i == 0 ? columns : 1);
            card.Option.TabIndex = 2 * i;
            if (card.Toggle != null) card.Toggle.TabIndex = 2 * i + 1;
            if (card.Root.IsKeyboardFocusWithin) Reveal(card);
        }
    }

    private static void Reveal(Card card) => Dispatcher.UIThread.Post(() =>
    {
        if (card.Root.IsKeyboardFocusWithin) card.Root.BringIntoView();
    }, DispatcherPriority.Loaded);

    private void Select(Card card)
    {
        if (card.Preview is { } preview) appearance.Library.Select(preview.Current.Id);
        else appearance.Library.Switch(AppAppearance.System);
        card.Option.Focus();
        Reveal(card);
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; Close(); return; }
        int i = Cards.FindIndex(c => c.Option == e.Source);
        if (i < 0) return;
        int last = Cards.Count - 1;
        int next = e.Key switch
        {
            Key.Home => 0,
            Key.End => last,
            Key.Left => i - 1,
            Key.Right => i + 1,
            Key.Up => Math.Max(0, i - Columns),
            Key.Down when i == 0 => 1,
            Key.Down => (i - 1) / Columns == (last - 1) / Columns ? i : Math.Min(last, i + Columns),
            Key.Enter or Key.Space => i,
            _ => int.MinValue
        };
        if (next == int.MinValue) return;
        e.Handled = true;
        if (next >= 0 && next <= last) Select(Cards[next]);
    }

    internal sealed class Card
    {
        internal readonly Grid Root = new();
        internal readonly Button Option = new() { Classes = { "preview" }, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Bottom };
        internal readonly PalettePreview? Preview;
        internal readonly Button? Toggle;
        internal readonly PathIcon Check = new() { Data = Icon("Check") };
        internal readonly TextBlock Description = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        internal readonly ThemeSample Sample = new();
        private readonly TextBlock name = new()
        {
            FontSize = 15, FontWeight = FontWeight.Bold, TextWrapping = TextWrapping.Wrap, MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        };

        internal Card(PalettePreview? preview)
        {
            Preview = preview;
            Root.Children.Add(Option);
            var title = new DockPanel { MinHeight = 32 };
            var indicator = new Border { Width = 24, Child = Check, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(indicator, Dock.Right);
            title.Children.Add(indicator);
            var body = new StackPanel { IsHitTestVisible = false, Children = { Sample, title } };
            Option.Content = body;
            if (preview == null)
            {
                var monitor = new PathIcon
                {
                    Data = Geometry.Parse("M0,0 H20 V14 H11 V17 H16 V19 H4 V17 H9 V14 H0 Z M2,2 V12 H18 V2 Z"),
                    Margin = new Thickness(4, 0, 12, 0)
                };
                DockPanel.SetDock(monitor, Dock.Left);
                title.Children.Add(monitor);
                Description.VerticalAlignment = VerticalAlignment.Center;
                name.Margin = new Thickness(0, 0, 10, 0);
                title.Children.Add(new WrapPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, Description } });
            }
            else
            {
                // Keep the preview switch a sibling of the apply button. Reserve
                // its slot in the title and one caption line below both controls.
                Description.Height = 20;
                body.Children.Add(Description);
                Control badge;
                if (preview.Alternate != null)
                {
                    badge = new Border { Width = 84 };
                    Toggle = new Button
                    {
                        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                        Margin = new Thickness(0, 0, 46, 32), Padding = new Thickness(6, 2), Width = 78, Height = 32
                    };
                    Root.Children.Add(Toggle);
                }
                else
                {
                    badge = new Border
                    {
                        BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(5),
                        VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(6, 1),
                        Child = new TextBlock { Text = preview.Current.Mode, FontSize = 12 }
                    };
                    badge.Bind(Border.BorderBrushProperty, badge.GetResourceObservable("Divider"));
                }
                DockPanel.SetDock(badge, Dock.Right);
                title.Children.Add(badge);
                title.Children.Add(name);
            }
            Render();
        }

        internal void Render()
        {
            var theme = Preview?.Current;
            string label = theme?.Name ?? "System Default";
            string description = theme?.Description ?? (OperatingSystem.IsWindows()
                ? "Follow Windows colors and appearance." : "Follow desktop colors and appearance.");
            name.Text = label.ReplaceLineEndings(" ");
            Description.Text = description.ReplaceLineEndings(" ");
            Option.Tag = theme?.Id;
            AutomationProperties.SetName(Option, theme == null ? label : $"{label}, {theme.Mode}");
            ToolTip.SetTip(Option, $"{label} ({theme?.Mode ?? "Automatic"})" + (description.Length > 0 ? "\n" + description : ""));
            if (theme == null) return;
            Sample.Show(theme);
            if (Toggle == null) return;
            Toggle.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    new PathIcon { Data = Icon(theme.Dark ? "MoonIcon" : "SunIcon"), Width = 15, Height = 15 },
                    new TextBlock { Text = theme.Mode, FontSize = 13 }
                }
            };
            AutomationProperties.SetName(Toggle, Preview!.ToggleHelp);
            ToolTip.SetTip(Toggle, Preview.ToggleHelp);
        }

        private static Geometry Icon(string name) => (Geometry)Application.Current!.FindResource(name)!;
    }
}
