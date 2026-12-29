using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;

namespace DubDetective;

// Only the previous frame fades. Input and focus stay on the live controls.
internal sealed class ThemeFade
{
    private readonly List<(OverlayLayer Layer, Image Image, RenderTargetBitmap Frame)> frames = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly Stopwatch elapsed = new();

    internal ThemeFade()
    {
        timer.Tick += (_, _) =>
        {
            double remaining = 1 - elapsed.Elapsed.TotalMilliseconds / AppearanceTransition.DurationMs;
            if (remaining <= 0) Stop();
            else foreach (var frame in frames) frame.Image.Opacity = remaining * remaining;
        };
    }

    internal void Start(Window main)
    {
        Stop();
        if (!AnimationsEnabled()) return;
        Capture(main);
        if (frames.Count == 0) return;
        elapsed.Restart();
        timer.Start();
    }

    private void Capture(Window window)
    {
        if (!window.IsVisible || window.WindowState == WindowState.Minimized ||
            window.Bounds.Width < 1 || window.Bounds.Height < 1 ||
            OverlayLayer.GetOverlayLayer(window) is not { } layer) return;
        var size = window.Bounds.Size;
        // Bound transient memory on large desktops. No frames are written to disk.
        if (size.Width * size.Height <= 8_400_000)
        {
            var frame = new RenderTargetBitmap(PixelSize.FromSize(size, 1));
            var image = new Image { Width = size.Width, Height = size.Height, IsHitTestVisible = false };
            try
            {
                frame.Render(window);
                image.Source = frame;
                layer.Children.Add(image);
                frames.Add((layer, image, frame));
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                frame.Dispose();
            }
        }
        foreach (var dialog in window.OwnedWindows) Capture(dialog);
    }

    internal void Stop()
    {
        timer.Stop();
        foreach (var (layer, image, frame) in frames)
        {
            layer.Children.Remove(image);
            image.Source = null;
            frame.Dispose();
        }
        frames.Clear();
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool GetSetting(uint action, uint parameter, out int value, uint flags);

    private static bool AnimationsEnabled()
    {
        if (OperatingSystem.IsWindows())
            return GetSetting(0x1042, 0, out int enabled, 0) && enabled != 0; // SPI_GETCLIENTAREAANIMATION
        try
        {
            var source = g_settings_schema_source_get_default();
            if (source == 0) return true;
            var schema = g_settings_schema_source_lookup(source, "org.gnome.desktop.interface", true);
            if (schema == 0) return true;
            try
            {
                if (!g_settings_schema_has_key(schema, "enable-animations")) return true;
                var settings = g_settings_new_full(schema, 0, 0);
                try { return g_settings_get_boolean(settings, "enable-animations"); }
                finally { g_object_unref(settings); }
            }
            finally { g_settings_schema_unref(schema); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return true; }
    }

    private const string Gio = "libgio-2.0.so.0";
    [DllImport(Gio)] private static extern nint g_settings_schema_source_get_default();
    [DllImport(Gio)] private static extern nint g_settings_schema_source_lookup(nint source, string id, bool recursive);
    [DllImport(Gio)] private static extern bool g_settings_schema_has_key(nint schema, string key);
    [DllImport(Gio)] private static extern nint g_settings_new_full(nint schema, nint backend, nint path);
    [DllImport(Gio)] private static extern bool g_settings_get_boolean(nint settings, string key);
    [DllImport(Gio)] private static extern void g_settings_schema_unref(nint schema);
    [DllImport("libgobject-2.0.so.0")] private static extern void g_object_unref(nint obj);
}
