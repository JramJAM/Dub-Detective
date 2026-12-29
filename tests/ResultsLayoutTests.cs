using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace DubDetective.Tests;

internal static partial class Program
{
    private static async Task CheckPowerView(MainWindow window, ResultRow chosen, bool native, string? target)
    {
        async Task Layout()
        {
            window.UpdateLayout();
            await Task.Delay(160);
            window.UpdateLayout();
        }

        void Press(PhysicalKey key)
        {
            window.KeyPressQwerty(key, RawInputModifiers.None);
            window.KeyReleaseQwerty(key, RawInputModifiers.None);
            window.UpdateLayout();
        }

        Check(window.FolderLabel.Text == "Sample Library" && window.FolderButton.IsVisible, "Folder menu");
        window.FolderButton.Flyout!.ShowAt(window.FolderButton);
        await Layout();
        Check(window.FolderList.IsEffectivelyVisible && window.FolderList.Bounds.Height > 0, "Open folder menu");
        window.FolderButton.Flyout.Hide();
        await Layout();
        Check(window.ResultPosition.Text == "3 / 8" && chosen.MainAudio == "Japanese +1" &&
              chosen.Subtitles == "None" && chosen.Number == 3, "Selected file metadata and position");
        Click(window.NextButton);
        Check(window.ResultList.SelectedIndex == 3, "Next file");
        Click(window.PreviousButton);
        Check(window.ResultList.SelectedItem == chosen, "Previous file");

        foreach (var column in new[] { window.NameSort, window.StatusSort })
        {
            foreach (bool reverse in new[] { false, true })
            {
                Click(column);
                await Layout();
                var sorted = window.ResultList.Items.Cast<ResultRow>().ToArray();
                var keys = sorted.Select(r => column == window.NameSort ? r.Name : r.Status);
                Check(keys.SequenceEqual(reverse ? keys.OrderDescending(StringComparer.CurrentCultureIgnoreCase)
                    : keys.Order(StringComparer.CurrentCultureIgnoreCase)), "Sort visible rows");
                Check(window.ResultList.SelectedItem == chosen && chosen.Number == window.ResultList.SelectedIndex + 1 &&
                      window.ResultPosition.Text == $"{chosen.Number} / 8", "Sort keeps file and updates position");
            }
        }

        if (!native)
        {
            foreach (var (width, height) in new[] { (1024, 700), (1920, 1080), (1280, 800) })
            {
                window.Width = width;
                window.Height = height;
                await Layout();
                CheckHeader(window);
                Check(window.SearchBox.Bounds.Width > 80 && window.ResultList.Bounds.Height >= 300 &&
                      window.DetailsScroll.Extent.Width <= window.DetailsScroll.Viewport.Width + 1 &&
                      window.DetailsScroll.Extent.Height <= window.DetailsScroll.Viewport.Height + 1,
                      $"Results layout at {width}: {window.DetailsScroll.Extent} in {window.DetailsScroll.Viewport}");
                var grid = window.ResultList.GetVisualDescendants().OfType<ResultGrid>().First();
                Check(grid.ColumnDefinitions.Count == 8 && grid.ColumnDefinitions.All(c => c.ActualWidth > 25),
                      "All metadata columns visible");
                CaptureTheme(window, target, $"results-{width}");
            }

            window.SearchBox.Focus();
            Press(PhysicalKey.D);
            Check(window.Details.IsVisible, "Typing in search does not close details");
            Check(window.ResultList.ContainerFromIndex(window.ResultList.SelectedIndex)!.Focus(), "Focus selected row");
            Press(PhysicalKey.ArrowDown);
            Check(window.ResultList.SelectedIndex == chosen.Number, "Down moves one row");
            Press(PhysicalKey.ArrowUp);
            Check(window.ResultList.SelectedItem == chosen, "Up moves one row");
            Press(PhysicalKey.D);
            Check(!window.Details.IsVisible && !window.Divider.IsVisible, "D hides details");
            Press(PhysicalKey.D);
            Check(window.Details.IsVisible && window.Divider.IsVisible, "D restores details");
            double heightBefore = window.Details.Bounds.Height;
            window.Divider.Focus();
            Press(PhysicalKey.ArrowUp);
            await Layout();
            Check(window.Details.Bounds.Height > heightBefore, "Keyboard resizes details");
            double resized = window.Details.Bounds.Height;
            Click(window.DetailsButton);
            await Layout();
            Click(window.DetailsButton);
            await Layout();
            Check(Math.Abs(window.Details.Bounds.Height - resized) < 2, "Restore resized details");
        }
        window.Appearance.Library.Switch(AppAppearance.System);
        Check(Application.Current!.RequestedThemeVariant == ThemeVariant.Default &&
              !window.Classes.Contains("custom"), "Results follow desktop appearance");
        window.Appearance.Library.Switch(AppAppearance.Light);
        await Layout();
        Check(window.ActualThemeVariant == ThemeVariant.Light && window.ResultList.SelectedItem == chosen,
              "Light appearance keeps current result");
        if (!native && target != null)
        {
            using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1280, 800));
            bitmap.Render(window);
            using var stream = File.Open(Path.Combine(target, "results-light.png"), FileMode.CreateNew);
            bitmap.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        }
        window.Appearance.Library.Switch(AppAppearance.Dark);
        Console.WriteLine("PASS Power User metadata, folder menu, sorting, navigation and appearance");
    }
}
