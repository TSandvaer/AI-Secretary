namespace Secretary.Core;

/// <summary>An axis-aligned rectangle in virtual-desktop pixel coordinates.</summary>
/// <remarks>
/// On a multi-monitor Windows desktop, secondary screens can sit at negative coordinates
/// (a monitor to the left of the primary starts at a negative X), so nothing here may assume
/// the origin is the top-left of the virtual desktop.
/// </remarks>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public long Area => (long)Width * Height;
    public double CenterX => X + (Width / 2.0);
    public double CenterY => Y + (Height / 2.0);

    public bool Contains(double px, double py) => px >= X && px < Right && py >= Y && py < Bottom;

    /// <summary>Overlapping area with <paramref name="other"/>; 0 when they do not intersect.</summary>
    public long IntersectionArea(PixelRect other)
    {
        var w = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        var h = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        return w <= 0 || h <= 0 ? 0 : (long)w * h;
    }
}

/// <summary>
/// Decides which monitor "the current screen" means.
/// </summary>
/// <remarks>
/// The app resolves this from the <em>foreground window</em> — the app the user was actually
/// working in — rather than the mouse cursor, which is frequently parked on an unrelated
/// monitor. This must be evaluated on the hotkey handler, <b>before</b> the secretary modal is
/// shown: once the modal opens it becomes the foreground window and would answer for itself.
/// </remarks>
public static class ScreenSelector
{
    /// <summary>
    /// Index of the screen the window belongs to: the one it overlaps most. If it overlaps
    /// none (off-desktop or restored from odd coordinates), the nearest screen by centre
    /// distance. Ties resolve to the lowest index so the choice is deterministic.
    /// Returns -1 when <paramref name="screens"/> is empty.
    /// </summary>
    public static int IndexOfScreenFor(PixelRect window, IReadOnlyList<PixelRect> screens)
    {
        ArgumentNullException.ThrowIfNull(screens);
        if (screens.Count == 0)
            return -1;

        var bestIndex = -1;
        long bestArea = 0;

        for (var i = 0; i < screens.Count; i++)
        {
            var area = screens[i].IntersectionArea(window);
            if (area > bestArea)
            {
                bestArea = area;
                bestIndex = i;
            }
        }

        if (bestIndex >= 0)
            return bestIndex;

        // No overlap at all — fall back to whichever screen centre is closest.
        var nearest = 0;
        var nearestDistance = double.MaxValue;
        for (var i = 0; i < screens.Count; i++)
        {
            var dx = screens[i].CenterX - window.CenterX;
            var dy = screens[i].CenterY - window.CenterY;
            var distance = (dx * dx) + (dy * dy);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearest = i;
            }
        }

        return nearest;
    }

    /// <summary>
    /// Trims <paramref name="window"/> to the visible bounds of <paramref name="screen"/>.
    /// </summary>
    /// <remarks>
    /// A maximised window on Windows reports a rectangle a few pixels larger than its monitor
    /// (the invisible resize border), and a window can straddle two monitors. Capturing either
    /// unclamped grabs off-screen pixels, which come back as black bands. Falls back to the full
    /// screen when the two do not overlap at all.
    /// </remarks>
    public static PixelRect ClampTo(PixelRect window, PixelRect screen)
    {
        if (window.Width <= 0 || window.Height <= 0 || screen.Width <= 0 || screen.Height <= 0)
            return screen;

        var left = Math.Max(window.X, screen.X);
        var top = Math.Max(window.Y, screen.Y);
        var right = Math.Min(window.Right, screen.Right);
        var bottom = Math.Min(window.Bottom, screen.Bottom);

        return right <= left || bottom <= top
            ? screen
            : new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Top-left position that centres a <paramref name="modalWidth"/> ×
    /// <paramref name="modalHeight"/> window on <paramref name="screen"/>. Clamped so the modal
    /// never lands partly off a screen smaller than itself.
    /// </summary>
    public static (int X, int Y) CenterOn(PixelRect screen, int modalWidth, int modalHeight)
    {
        var x = screen.X + ((screen.Width - modalWidth) / 2);
        var y = screen.Y + ((screen.Height - modalHeight) / 2);
        return (Math.Max(screen.X, x), Math.Max(screen.Y, y));
    }
}
