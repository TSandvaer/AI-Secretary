using System.Globalization;
using Secretary.Core;

namespace Secretary.Core.Tests;

public class DailyNotePathTests
{
    [Fact]
    public void Resolves_the_exact_layout_Obsidian_is_configured_for()
    {
        var path = VaultPaths.DailyNoteRelativePath(new DateOnly(2026, 7, 29));

        Assert.Equal(Path.Combine("daily", "2026", "07-July", "2026-07-29-Wednesday.md"), path);
    }

    /// <summary>
    /// The regression this whole class exists for. The target machine runs a Danish locale;
    /// under CurrentCulture the path becomes "07-juli/2026-07-29-onsdag.md" and every note
    /// lands in a parallel tree Obsidian never reads.
    /// </summary>
    [Theory]
    [InlineData("da-DK")]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("ja-JP")]
    public void Uses_English_month_and_day_names_regardless_of_machine_locale(string culture)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);

            var path = VaultPaths.DailyNoteRelativePath(new DateOnly(2026, 7, 29));

            Assert.Contains("07-July", path, StringComparison.Ordinal);
            Assert.Contains("2026-07-29-Wednesday.md", path, StringComparison.Ordinal);
            Assert.DoesNotContain("juli", path, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("onsdag", path, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(2026, 1, 1, "01-January", "2026-01-01-Thursday.md")]
    [InlineData(2026, 12, 31, "12-December", "2026-12-31-Thursday.md")]
    [InlineData(2024, 2, 29, "02-February", "2024-02-29-Thursday.md")]
    public void Pads_months_and_days_and_names_the_weekday(int y, int m, int d, string monthFolder, string file)
    {
        var path = VaultPaths.DailyNoteRelativePath(new DateOnly(y, m, d));

        Assert.Contains(monthFolder, path, StringComparison.Ordinal);
        Assert.EndsWith(file, path, StringComparison.Ordinal);
    }

    [Fact]
    public void Honours_a_custom_daily_folder()
    {
        var path = VaultPaths.DailyNoteRelativePath(new DateOnly(2026, 7, 29), "journal");

        Assert.StartsWith("journal", path, StringComparison.Ordinal);
    }

    [Fact]
    public void Full_path_is_rooted_at_the_vault()
    {
        var root = Path.Combine(Path.GetTempPath(), "vault");

        var full = VaultPaths.DailyNoteFullPath(root, new DateOnly(2026, 7, 29));

        Assert.StartsWith(root, full, StringComparison.Ordinal);
        Assert.True(Path.IsPathRooted(full));
    }

    [Fact]
    public void Full_path_rejects_a_missing_vault_root()
    {
        Assert.Throws<ArgumentException>(
            () => VaultPaths.DailyNoteFullPath("  ", new DateOnly(2026, 7, 29)));
    }
}
