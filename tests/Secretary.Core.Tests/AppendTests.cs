using Secretary.Core;

namespace Secretary.Core.Tests;

public class AppendTests
{
    private static readonly DateTimeOffset Wed1432 =
        new(2026, 7, 29, 14, 32, 0, TimeSpan.FromHours(2));

    private static string Rel => Path.Combine("daily", "2026", "07-July", "2026-07-29-Wednesday.md");

    [Fact]
    public void Writes_timestamp_separator_and_body()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("Blocked on translations");

        Assert.Equal("14:32 — Blocked on translations\n", vault.Read(Rel));
    }

    [Fact]
    public void Creates_the_note_and_its_month_folders_when_absent()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.AppendToDailyNote("first thing today");

        Assert.True(File.Exists(result.Path));
        Assert.EndsWith(Rel, result.Path, StringComparison.Ordinal);
    }

    [Fact]
    public void Preserves_existing_content_and_separates_with_one_blank_line()
    {
        using var vault = new TempVault();
        // Shaped like a real hand-written daily note: a markdown link to a work item, then hours.
        vault.Write(Rel, "[1234 Widget page | Translations](https://tracker.example.com/1234)\n3 timer\n");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("Blocked on translations");

        Assert.Equal(
            "[1234 Widget page | Translations](https://tracker.example.com/1234)\n3 timer\n"
            + "\n14:32 — Blocked on translations\n",
            vault.Read(Rel));
    }

    [Fact]
    public void Appends_at_the_end_in_chronological_order()
    {
        using var vault = new TempVault();
        var clock = new FixedClock(Wed1432);
        var writer = new NoteWriter(vault.Settings(), clock);

        writer.AppendToDailyNote("first");
        clock.Advance(TimeSpan.FromMinutes(35));
        writer.AppendToDailyNote("second");

        var content = vault.Read(Rel)!;
        Assert.Equal("14:32 — first\n\n15:07 — second\n", content);
        Assert.True(content.IndexOf("first", StringComparison.Ordinal)
                    < content.IndexOf("second", StringComparison.Ordinal));
    }

    [Fact]
    public void Collapses_trailing_blank_lines_rather_than_stacking_them()
    {
        using var vault = new TempVault();
        vault.Write(Rel, "existing\n\n\n\n");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("next");

        Assert.Equal("existing\n\n14:32 — next\n", vault.Read(Rel));
    }

    [Fact]
    public void Treats_an_empty_file_as_having_no_content()
    {
        using var vault = new TempVault();
        vault.Write(Rel, "");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("only entry");

        Assert.Equal("14:32 — only entry\n", vault.Read(Rel));
    }

    /// <summary>Today's real note is empty, and so is the vault's daily template.</summary>
    [Fact]
    public void Handles_a_whitespace_only_note_left_by_the_empty_template()
    {
        using var vault = new TempVault();
        vault.Write(Rel, "\n\n\n");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("only entry");

        Assert.Equal("14:32 — only entry\n", vault.Read(Rel));
    }

    [Fact]
    public void Keeps_the_files_existing_CRLF_convention()
    {
        using var vault = new TempVault();
        vault.Write(Rel, "windows written\r\n");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("appended");

        var content = vault.Read(Rel)!;
        Assert.Equal("windows written\r\n\r\n14:32 — appended\r\n", content);
        Assert.DoesNotContain("\n\n", content.Replace("\r\n", "|", StringComparison.Ordinal));
    }

    [Fact]
    public void Preserves_line_breaks_inside_a_multi_line_body()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.AppendToDailyNote("CS0246 in WidgetController.cs\nmissing using directive");

        Assert.Equal("14:32 — CS0246 in WidgetController.cs\nmissing using directive\n", vault.Read(Rel));
    }

    [Fact]
    public void Honours_a_custom_separator()
    {
        using var vault = new TempVault();
        var settings = vault.Settings(s => s.TimestampSeparator = "|");
        var writer = new NoteWriter(settings, new FixedClock(Wed1432));

        writer.AppendToDailyNote("entry");

        Assert.Equal("14:32 | entry\n", vault.Read(Rel));
    }

    [Fact]
    public void Rejects_an_empty_body()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        Assert.Throws<ArgumentException>(() => writer.AppendToDailyNote("   "));
    }
}
