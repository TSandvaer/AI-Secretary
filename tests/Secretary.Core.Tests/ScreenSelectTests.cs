using Secretary.Core;

namespace Secretary.Core.Tests;

public class ScreenSelectTests
{
    /// <summary>
    /// A representative multi-monitor layout: a 1920×1200 laptop panel as primary, with three
    /// 2560×1440 externals to its right. Screen 0 is the primary at the origin.
    /// </summary>
    private static readonly PixelRect[] SponsorLayout =
    [
        new(0, 0, 1920, 1200),
        new(1920, 0, 2560, 1440),
        new(4480, 0, 2560, 1440),
        new(7040, 0, 2560, 1440)
    ];

    [Theory]
    [InlineData(100, 100, 0)]      // on the laptop panel
    [InlineData(2000, 200, 1)]     // first external
    [InlineData(4600, 300, 2)]     // second external
    [InlineData(7100, 400, 3)]     // third external
    public void Picks_the_screen_the_window_sits_on(int x, int y, int expected)
    {
        var window = new PixelRect(x, y, 800, 600);

        Assert.Equal(expected, ScreenSelector.IndexOfScreenFor(window, SponsorLayout));
    }

    [Fact]
    public void A_window_straddling_two_screens_goes_to_the_one_showing_more_of_it()
    {
        // 1000px wide, starting 200px before the boundary at x=1920:
        // 200px on screen 0, 800px on screen 1.
        var window = new PixelRect(1720, 100, 1000, 600);

        Assert.Equal(1, ScreenSelector.IndexOfScreenFor(window, SponsorLayout));
    }

    [Fact]
    public void The_majority_rule_works_in_the_other_direction_too()
    {
        // 800px on screen 0, 200px on screen 1.
        var window = new PixelRect(1120, 100, 1000, 600);

        Assert.Equal(0, ScreenSelector.IndexOfScreenFor(window, SponsorLayout));
    }

    /// <summary>Monitors arranged to the left of primary have negative X on Windows.</summary>
    [Fact]
    public void Handles_screens_at_negative_coordinates()
    {
        PixelRect[] layout = [new(0, 0, 1920, 1200), new(-2560, 0, 2560, 1440)];
        var window = new PixelRect(-1500, 200, 800, 600);

        Assert.Equal(1, ScreenSelector.IndexOfScreenFor(window, layout));
    }

    [Fact]
    public void Falls_back_to_the_nearest_screen_when_the_window_is_off_desktop()
    {
        // Minimised windows report coordinates like (-32000, -32000) on Windows.
        var window = new PixelRect(-32000, -32000, 160, 28);

        Assert.Equal(0, ScreenSelector.IndexOfScreenFor(window, SponsorLayout));
    }

    [Fact]
    public void Ties_resolve_to_the_lowest_index_so_the_choice_is_deterministic()
    {
        // Exactly 500px on each side of the x=1920 boundary.
        var window = new PixelRect(1420, 0, 1000, 600);

        Assert.Equal(0, ScreenSelector.IndexOfScreenFor(window, SponsorLayout));
    }

    [Fact]
    public void Returns_minus_one_when_no_screens_are_reported()
    {
        Assert.Equal(-1, ScreenSelector.IndexOfScreenFor(new PixelRect(0, 0, 10, 10), []));
    }

    [Fact]
    public void Centres_the_modal_on_the_chosen_screen()
    {
        var (x, y) = ScreenSelector.CenterOn(SponsorLayout[1], 600, 400);

        Assert.Equal(1920 + ((2560 - 600) / 2), x);
        Assert.Equal((1440 - 400) / 2, y);
    }

    [Fact]
    public void Centring_never_pushes_the_modal_off_a_screen_smaller_than_itself()
    {
        var (x, y) = ScreenSelector.CenterOn(new PixelRect(0, 0, 400, 300), 600, 400);

        Assert.Equal(0, x);
        Assert.Equal(0, y);
    }

    [Fact]
    public void Intersection_area_is_zero_for_disjoint_rectangles()
    {
        Assert.Equal(0, new PixelRect(0, 0, 100, 100).IntersectionArea(new PixelRect(200, 200, 50, 50)));
    }

    [Fact]
    public void Intersection_area_is_zero_for_edge_touching_rectangles()
    {
        Assert.Equal(0, new PixelRect(0, 0, 100, 100).IntersectionArea(new PixelRect(100, 0, 100, 100)));
    }
}
