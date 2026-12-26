using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace DubDetective.Tests;

internal static partial class Program
{
    private static async Task CheckFullscreenInput(MainWindow window)
    {
        // Headless has no window decorations. Cover the target with a hit-testable
        // panel carrying the role of Avalonia's fullscreen title bar.
        var panel = (Panel)window.Content!;
        var overlay = new Panel
        {
            Height = 30, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Background = Brushes.Transparent, ZIndex = 2
        };
        WindowDecorationProperties.SetElementRole(overlay, WindowDecorationsElementRole.DecorationsElement);
        panel.Children.Add(overlay);
        var previous = window.WindowState;
        try
        {
            await RenderOverlay();
            Check(window.InputHitTest(new Point(0, 0)) == overlay, "Decoration must receive the press");
            await ClickAt(new(0, 0), false);
            window.WindowState = WindowState.FullScreen;
            await RenderOverlay();
            Check(window.InputHitTest(new Point(7, 7)) == overlay, "Decoration must cover the corner");
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                    await ClickAt(new(x, y), true);

            await ClickAt(new(8, 0), false);
            await ClickAt(new(0, 8), false);
            await ClickAt(new(1, 1), false, RawInputModifiers.None);
            await ClickAt(new(1, 1), false, RawInputModifiers.Shift | RawInputModifiers.Control);
            await ClickAt(new(1, 1), false, button: MouseButton.Right);
            await ClickAt(new(0, 0), false, release: new(5, 0));
            await ClickAt(new(7, 7), false, release: new(8, 7));
        }
        finally
        {
            panel.Children.Remove(overlay);
            window.WindowState = previous;
            await RenderOverlay();
        }

        async Task RenderOverlay()
        {
            window.UpdateLayout();
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        async Task ClickAt(Point point, bool expected, RawInputModifiers keys = RawInputModifiers.Shift,
            Point? release = null, MouseButton button = MouseButton.Left)
        {
            window.MouseMove(point, keys);
            window.MouseDown(point, button, keys);
            if (release is { } end) window.MouseMove(end, keys | RawInputModifiers.LeftMouseButton);
            window.MouseUp(release ?? point, button, keys);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
            var dialog = window.OwnedWindows.SingleOrDefault();
            Check(expected ? dialog is LicenseWindow { IsDialog: true, IsVisible: true } : dialog == null,
                $"Unexpected dialog state at {point}");
            dialog?.Close();
        }
    }
}
