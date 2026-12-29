using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DubDetective;

public partial class MainWindow
{
    private IPointer? licensePointer;
    private Point licenseStart;

    private void WireLicense()
    {
        // The fullscreen title bar appears over the content as a sibling of the window.
        // Its presses pass through the shared host, bypassing the window's event route.
        if (this.GetVisualParent() is Interactive host)
            host.AddHandler(PointerPressedEvent, FullscreenPressed, RoutingStrategies.Tunnel);

        LicenseTarget.AddHandler(PointerPressedEvent, LicensePressed, RoutingStrategies.Bubble, handledEventsToo: true);
        LicenseTarget.AddHandler(PointerMovedEvent, LicenseMoved, RoutingStrategies.Bubble, handledEventsToo: true);
        LicenseTarget.AddHandler(PointerReleasedEvent, LicenseReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        LicenseTarget.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == licensePointer) licensePointer = null;
        };
        AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key is Key.LeftShift or Key.RightShift) licensePointer = null;
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        Deactivated += (_, _) =>
        {
            licensePointer = null;
        };
    }

    private void FullscreenPressed(object? sender, PointerPressedEventArgs e)
    {
        if (WindowState != WindowState.FullScreen || e.Source is not Visual chrome ||
            WindowDecorationProperties.GetElementRole(chrome) != WindowDecorationsElementRole.DecorationsElement)
            return;

        LicensePressed(sender, e);
        // Only transfer an accepted press. The normal move, cancellation and release rules still apply.
        if (licensePointer == e.Pointer) e.Pointer.Capture(LicenseTarget);
    }

    private bool InLicenseArea(PointerPoint point)
    {
        var buttons = point.Properties;
        return !buttons.IsRightButtonPressed && !buttons.IsMiddleButtonPressed &&
            !buttons.IsXButton1Pressed && !buttons.IsXButton2Pressed &&
            point.Position.X >= 0 && point.Position.X < LicenseTarget.Width &&
            point.Position.Y >= 0 && point.Position.Y < LicenseTarget.Height;
    }

    private bool StillClick(PointerPoint point) =>
        InLicenseArea(point) && ((Vector)(point.Position - licenseStart)).Length < 4;

    private void LicensePressed(object? sender, PointerPressedEventArgs e)
    {
        licensePointer = null;
        var point = e.GetCurrentPoint(LicenseTarget);
        if (e.Pointer.Type != PointerType.Mouse || e.KeyModifiers != KeyModifiers.Shift || !InLicenseArea(point) ||
            (!point.Properties.IsLeftButtonPressed &&
             point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)) return;
        licenseStart = point.Position;
        licensePointer = e.Pointer;
        e.Handled = true;
    }

    private void LicenseMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer == licensePointer && ((e.KeyModifiers & ~KeyModifiers.Shift) != 0 ||
            !StillClick(e.GetCurrentPoint(LicenseTarget)))) licensePointer = null;
    }

    private void LicenseReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (licensePointer != e.Pointer) return;
        licensePointer = null;
        e.Handled = true;
        var point = e.GetCurrentPoint(LicenseTarget);
        if (e.KeyModifiers != KeyModifiers.Shift || !StillClick(point) ||
            (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonReleased &&
             e.InitialPressMouseButton != MouseButton.Left)) return;

        // Finish routing mouse-up and releasing implicit capture before changing focus.
        Dispatcher.UIThread.Post(() =>
        {
            if (IsVisible && !OwnedWindows.OfType<LicenseWindow>().Any())
                _ = Appearance.ShowDialogAsync(this, new LicenseWindow());
        });
    }
}
