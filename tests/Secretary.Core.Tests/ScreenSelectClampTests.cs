using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// Clamping a capture region to its monitor.
/// </summary>
/// <remarks>
/// The development machine was a single 5120×1440 32:9 ultrawide — one logical display, not two
/// panels, confirmed via <c>Screen.AllScreens</c> and <c>WmiMonitorID</c>. Vision models downscale to
/// 2576 px on the long edge, so a full-screen grab loses roughly half its linear resolution
/// while a focused window (measured at 2560×1392) passes through nearly untouched. That is why
/// window-scoped capture exists, and why the rectangle has to be trimmed correctly.
/// </remarks>
public class ScreenSelectClampTests
{
    private static readonly PixelRect Ultrawide = new(0, 0, 5120, 1440);

    [Fact]
    public void A_window_inside_the_screen_is_returned_unchanged()
    {
        var window = new PixelRect(2560, 0, 2560, 1392);

        Assert.Equal(window, ScreenSelector.ClampTo(window, Ultrawide));
    }

    /// <summary>Maximised windows report a rect a few pixels outside the monitor on Windows.</summary>
    [Fact]
    public void A_maximised_window_overhanging_the_edges_is_trimmed()
    {
        var window = new PixelRect(-8, -8, 5136, 1456);

        Assert.Equal(Ultrawide, ScreenSelector.ClampTo(window, Ultrawide));
    }

    [Fact]
    public void A_window_straddling_the_right_edge_keeps_only_the_visible_part()
    {
        var window = new PixelRect(4800, 100, 800, 600);

        Assert.Equal(new PixelRect(4800, 100, 320, 600), ScreenSelector.ClampTo(window, Ultrawide));
    }

    [Fact]
    public void Falls_back_to_the_whole_screen_when_the_window_is_elsewhere()
    {
        var offDesktop = new PixelRect(-32000, -32000, 160, 28);

        Assert.Equal(Ultrawide, ScreenSelector.ClampTo(offDesktop, Ultrawide));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 0)]
    [InlineData(0, 100)]
    public void Falls_back_to_the_whole_screen_for_a_degenerate_window(int w, int h)
    {
        Assert.Equal(Ultrawide, ScreenSelector.ClampTo(new PixelRect(10, 10, w, h), Ultrawide));
    }

    /// <summary>
    /// The point of the feature: the clamped window fits the 2576 px vision cap, the full
    /// ultrawide does not.
    /// </summary>
    [Fact]
    public void Window_scoped_capture_stays_under_the_vision_downscale_cap()
    {
        const int visionLongEdgeCap = 2576;
        var window = new PixelRect(2560, 0, 2560, 1392);

        var clamped = ScreenSelector.ClampTo(window, Ultrawide);

        Assert.True(clamped.Width <= visionLongEdgeCap,
            $"window capture is {clamped.Width}px wide, cap is {visionLongEdgeCap}px");
        Assert.True(Ultrawide.Width > visionLongEdgeCap,
            "the full ultrawide should exceed the cap — that is the reason this setting exists");
    }
}
