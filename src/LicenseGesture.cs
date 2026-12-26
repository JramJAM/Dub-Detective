using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace DubDetective;

public partial class MainWindow
{
    private IPointer? licensePointer;
    private Point licenseStart;

    private void WireLicense()
    {
        // Keep Avalonia's implicit mouse capture on the actual hit target until mouse-up.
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
                _ = new LicenseWindow().ShowDialog(this);
        });
    }
}
