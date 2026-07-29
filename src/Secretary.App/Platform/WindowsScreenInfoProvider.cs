using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Secretary.Core;

namespace Secretary.App.Platform;

/// <summary>
/// Window and monitor geometry from Win32, in physical pixels.
/// </summary>
/// <remarks>
/// The process is per-monitor DPI aware (declared in app.manifest), so a 2560×1440 panel at
/// 125% scaling reports 2560×1440 here rather than the scaled 2048×1152. That matters twice
/// over: capture happens at native resolution, and modal centring lands where expected.
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsScreenInfoProvider : IScreenInfoProvider
{
    public PixelRect GetForegroundWindowRect()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var r))
            return default;

        return new PixelRect(r.Left, r.Top, r.Width, r.Height);
    }

    public IReadOnlyList<PixelRect> GetScreens()
    {
        var screens = new List<PixelRect>(4);

        bool Callback(IntPtr hMonitor, IntPtr hdc, ref NativeMethods.RECT rect, IntPtr data)
        {
            var info = new NativeMethods.MONITORINFOEX
            {
                cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>(),
                szDevice = string.Empty
            };

            // Prefer the authoritative monitor rect; fall back to the callback's clip rect.
            var bounds = NativeMethods.GetMonitorInfo(hMonitor, ref info) ? info.rcMonitor : rect;
            screens.Add(new PixelRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height));
            return true;
        }

        NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Callback, IntPtr.Zero);
        return screens;
    }

    /// <summary>
    /// The monitor the focused window is on, resolved by Win32 rather than by our own geometry.
    /// Used as a cross-check against <see cref="ScreenSelector"/>; falls back to the geometric
    /// answer when Win32 gives us nothing.
    /// </summary>
    public PixelRect GetForegroundScreen()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        var screens = GetScreens();

        if (hwnd != IntPtr.Zero)
        {
            var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (monitor != IntPtr.Zero)
            {
                var info = new NativeMethods.MONITORINFOEX
                {
                    cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>(),
                    szDevice = string.Empty
                };

                if (NativeMethods.GetMonitorInfo(monitor, ref info))
                {
                    var m = info.rcMonitor;
                    return new PixelRect(m.Left, m.Top, m.Width, m.Height);
                }
            }
        }

        if (screens.Count == 0)
            return default;

        var index = ScreenSelector.IndexOfScreenFor(GetForegroundWindowRect(), screens);
        return index >= 0 ? screens[index] : screens[0];
    }
}
