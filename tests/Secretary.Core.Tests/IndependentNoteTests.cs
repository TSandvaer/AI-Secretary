using Secretary.Core;

namespace Secretary.Core.Tests;

public class IndependentNoteTests
{
    private static readonly DateTimeOffset Wed1432 =
        new(2026, 7, 29, 14, 32, 0, TimeSpan.FromHours(2));

    private static string DailyRel =>
        Path.Combine("daily", "2026", "07-July", "2026-07-29-Wednesday.md");

    [Fact]
    public void Creates_the_note_at_the_vault_root_by_default()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Widgets integration", "Body of the note");

        Assert.Equal(Path.Combine(vault.Root, "Widgets integration.md"), result.Path);
        Assert.Equal("Body of the note\n", vault.Read("Widgets integration.md"));
    }

    [Fact]
    public void Places_the_note_in_the_configured_folder()
    {
        using var vault = new TempVault();
        var settings = vault.Settings(s => s.IndependentNoteFolder = "Documentation notes");
        var writer = new NoteWriter(settings, new FixedClock(Wed1432));

        writer.CreateIndependentNote("Widgets", "body");

        Assert.NotNull(vault.Read(Path.Combine("Documentation notes", "Widgets.md")));
    }

    [Fact]
    public void Adds_a_timestamped_backlink_to_the_daily_note()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.CreateIndependentNote("Widgets integration", "body");

        Assert.Equal("14:32 — [[Widgets integration]]\n", vault.Read(DailyRel));
    }

    [Fact]
    public void Backlink_uses_the_deduplicated_name_so_the_link_resolves()
    {
        using var vault = new TempVault();
        vault.Write("Widgets.md", "the original note");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Widgets", "a second, different note");

        Assert.Equal(Path.Combine(vault.Root, "Widgets 2.md"), result.Path);
        Assert.Equal("14:32 — [[Widgets 2]]\n", vault.Read(DailyRel));
        Assert.Equal("the original note", vault.Read("Widgets.md"));
    }

    [Theory]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a b c d e f g h i j")]
    [InlineData("has [brackets] and #hash", "has brackets and hash")]
    [InlineData("trailing dots...", "trailing dots")]
    [InlineData("   padded   ", "padded")]
    [InlineData("collapses    inner     spaces", "collapses inner spaces")]
    public void Sanitises_illegal_and_wiki_link_breaking_characters(string input, string expected)
    {
        Assert.Equal(expected, VaultPaths.SanitizeNoteName(input));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    [InlineData("...")]
    public void Falls_back_to_Untitled_when_nothing_usable_remains(string input)
    {
        Assert.Equal("Untitled", VaultPaths.SanitizeNoteName(input));
    }

    [Fact]
    public void Caps_absurdly_long_names()
    {
        var name = VaultPaths.SanitizeNoteName(new string('x', 500));

        Assert.Equal(120, name.Length);
    }

    [Fact]
    public void Derives_a_name_from_the_body_when_none_is_given()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        // Deliberately a non-English sentence: the derived name must not depend on the machine's
        // culture any more than the daily-note path does.
        var result = writer.CreateIndependentNote(
            "", "Husk at undersøge integrationen til det nye endpoint i morgen");

        // DeriveNoteName keeps the first six words; the non-ASCII "ø" must survive sanitising.
        Assert.Equal(
            Path.Combine(vault.Root, "Husk at undersøge integrationen til det.md"),
            result.Path);
    }

    [Fact]
    public void Derived_name_uses_the_first_non_empty_line()
    {
        Assert.Equal("second line is the title",
            VaultPaths.DeriveNoteName("\n\n   \nsecond line is the title\nand more after"));
    }

    [Fact]
    public void Rejects_an_empty_body()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        Assert.Throws<ArgumentException>(() => writer.CreateIndependentNote("Name", "  "));
    }
}
