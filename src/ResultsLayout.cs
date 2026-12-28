using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DubDetective;

// The header and virtualized rows share the same sizing rules.
public sealed class ResultGrid : Grid
{
    public ResultGrid()
    {
        ColumnDefinitions = new("36,1.45*,0.54*,84,1.20*,0.45*,0.41*,0.42*");
        ColumnDefinitions[5].MinWidth = 90;
        ColumnDefinitions[6].MinWidth = 74;
        ColumnDefinitions[7].MinWidth = 68;
    }
}

public partial class MainWindow
{
    private Button? sortColumn;
    private bool descending, collapsed;
    private GridLength dockHeight = new(220);

    private void ArrangeToolbar()
    {
        bool narrow = Bounds.Width < 1010;
        ResultList.FontSize = Bounds.Width < 1110 ? 12 : 13;
        SearchTools.Width = narrow ? double.NaN : Math.Min(Bounds.Width * 0.36, Bounds.Width - 715);
        SearchHint.IsVisible = narrow || Bounds.Width >= 1160;
        Grid.SetColumn(SearchTools, narrow ? 0 : 1);
        Grid.SetColumnSpan(SearchTools, narrow ? 2 : 1);
        Grid.SetRow(SearchTools, narrow ? 1 : 0);
        SearchTools.Margin = narrow ? new Thickness(0, 4, 0, 0) : default;
        FolderLabel.MaxWidth = narrow ? 100 : 150;
    }

    private void LimitDetails()
    {
        var dock = Report.RowDefinitions[4];
        dock.MaxHeight = Math.Max(120, Report.Bounds.Height - FilterBar.Bounds.Height - 146);
    }

    private void SortResults(object? sender, RoutedEventArgs e)
    {
        descending = sortColumn == sender && !descending;
        sortColumn = (Button)sender!;
        string arrow = descending ? "  ↓" : "  ↑";
        NameSort.Content = "File name" + (sortColumn == NameSort ? arrow : "");
        StatusSort.Content = "Status" + (sortColumn == StatusSort ? arrow : "");
        Refresh();
    }

    private void NavigateResult(object? sender, RoutedEventArgs e) =>
        MoveResult(sender == PreviousButton ? -1 : 1);

    private void MoveResult(int offset)
    {
        if (visible.Length == 0) return;
        int index = Math.Clamp(ResultList.SelectedIndex + offset, 0, visible.Length - 1);
        ResultList.SelectedIndex = index;
        ResultList.ScrollIntoView(index);
        ResultList.ContainerFromIndex(index)?.Focus();
    }

    private void ToggleDetails(object? sender, RoutedEventArgs e)
    {
        collapsed = !collapsed;
        UpdateDetails();
    }

    private void UpdateDetails()
    {
        bool show = !collapsed && visible.Length > 0;
        var dock = Report.RowDefinitions[4];
        if (Details.IsVisible && !show) dockHeight = dock.Height;
        if (show && !Details.IsVisible) dock.Height = dockHeight;
        dock.MinHeight = show ? 120 : 0;
        if (!show) dock.Height = new GridLength(0);
        Details.IsVisible = Divider.IsVisible = show;
        string label = show ? "Hide file details (D)" : "Show file details (D)";
        ToolTip.SetTip(DetailsButton, label);
        AutomationProperties.SetName(DetailsButton, label);
    }
}
