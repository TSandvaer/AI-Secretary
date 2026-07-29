using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// Sub-folder support in the note-name box.
/// </summary>
/// <remarks>
/// Added after a user tried to file an independent note into a sub-folder and found it silently
/// flattened: <see cref="VaultPaths.SanitizeNoteName"/> strips <c>/</c> because
/// it is illegal in a Windows filename, so "Meetings/Standup" became "Meetings Standup". The fix
/// consumes separators as structure *before* the illegal-character pass runs.
/// </remarks>
public class IndependentNoteSubfolderTests
{
    private static readonly DateTimeOffset Wed1432 =
        new(2026, 7, 29, 14, 32, 0, TimeSpan.FromHours(2));

    private static string DailyRel =>
        Path.Combine("daily", "2026", "07-July", "2026-07-29-Wednesday.md");

    [Fact]
    public void A_forward_slash_creates_a_subfolder_instead_of_being_flattened()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Meetings/Standup", "body");

        Assert.Equal(Path.Combine(vault.Root, "Meetings", "Standup.md"), result.Path);
        Assert.Equal("body\n", vault.Read(Path.Combine("Meetings", "Standup.md")));
    }

    [Fact]
    public void Backslashes_work_too_since_Windows_users_type_them()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote(@"Meetings\Standup", "body");

        Assert.Equal(Path.Combine(vault.Root, "Meetings", "Standup.md"), result.Path);
    }

    [Fact]
    public void Nested_folders_are_created_as_needed()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Sprints/2026/W31/Retro", "body");

        Assert.Equal(
            Path.Combine(vault.Root, "Sprints", "2026", "W31", "Retro.md"),
            result.Path);
        Assert.True(File.Exists(result.Path));
    }

    [Fact]
    public void An_existing_folder_is_reused_not_duplicated()
    {
        using var vault = new TempVault();
        vault.Write(Path.Combine("Meetings", "old.md"), "already here");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.CreateIndependentNote("Meetings/Standup", "body");

        Assert.Single(Directory.GetDirectories(vault.Root, "Meetings*"));
        Assert.NotNull(vault.Read(Path.Combine("Meetings", "old.md")));
    }

    [Fact]
    public void The_backlink_is_path_qualified_so_it_resolves_in_Obsidian()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.CreateIndependentNote("Meetings/Standup", "body");

        Assert.Equal("14:32 — [[Meetings/Standup]]\n", vault.Read(DailyRel));
    }

    /// <summary>Obsidian wants forward slashes in a wiki-link on every platform.</summary>
    [Fact]
    public void The_backlink_never_contains_a_backslash()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.CreateIndependentNote(@"Sprints\2026\Retro", "body");

        Assert.DoesNotContain('\\', vault.Read(DailyRel)!);
        Assert.Contains("[[Sprints/2026/Retro]]", vault.Read(DailyRel)!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_root_level_note_still_gets_a_bare_backlink()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        writer.CreateIndependentNote("Widgets", "body");

        Assert.Equal("14:32 — [[Widgets]]\n", vault.Read(DailyRel));
    }

    [Fact]
    public void A_subfolder_nests_below_the_configured_default_folder()
    {
        using var vault = new TempVault();
        var settings = vault.Settings(s => s.IndependentNoteFolder = "Documentation notes");
        var writer = new NoteWriter(settings, new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Widgets/KYC", "body");

        Assert.Equal(
            Path.Combine(vault.Root, "Documentation notes", "Widgets", "KYC.md"),
            result.Path);
        Assert.Equal("14:32 — [[Documentation notes/Widgets/KYC]]\n", vault.Read(DailyRel));
    }

    // ---- traversal safety ----

    /// <summary>
    /// The security property: no input may place a file outside the vault. Traversal segments are
    /// discarded, and every surviving segment has already had separators stripped, so nothing can
    /// reconstruct an escape.
    /// </summary>
    [Theory]
    [InlineData("../outside")]
    [InlineData("../../outside")]
    [InlineData("Meetings/../../outside")]
    [InlineData("./Meetings/./Standup")]
    [InlineData("/absolute/path")]
    [InlineData(@"\\server\share\note")]
    public void Traversal_and_absolute_paths_cannot_escape_the_vault(string malicious)
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote(malicious, "body");

        var full = Path.GetFullPath(result.Path);
        var root = Path.GetFullPath(vault.Root) + Path.DirectorySeparatorChar;
        Assert.StartsWith(root, full, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Depth_is_capped_so_a_pasted_path_cannot_build_a_deep_tree()
    {
        var segments = VaultPaths.SanitizeNoteRelativePath("a/b/c/d/e/f/g/h/i/j/k");

        Assert.Equal(6, segments.Length);
    }

    [Fact]
    public void A_segment_of_only_illegal_characters_is_skipped_not_turned_into_Untitled()
    {
        var segments = VaultPaths.SanitizeNoteRelativePath("Meetings/???/Standup");

        Assert.Equal(new[] { "Meetings", "Standup" }, segments);
    }

    [Fact]
    public void A_segment_the_user_really_typed_as_Untitled_is_preserved()
    {
        var segments = VaultPaths.SanitizeNoteRelativePath("Meetings/Untitled");

        Assert.Equal(new[] { "Meetings", "Untitled" }, segments);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    [InlineData("../..")]
    public void Nothing_usable_falls_back_to_a_single_Untitled_segment(string input)
    {
        Assert.Equal(new[] { "Untitled" }, VaultPaths.SanitizeNoteRelativePath(input));
    }

    [Fact]
    public void Each_segment_is_sanitised_individually()
    {
        var segments = VaultPaths.SanitizeNoteRelativePath("Me:etings/Stand*up?");

        Assert.Equal(new[] { "Me etings", "Stand up" }, segments);
    }

    [Fact]
    public void Deduplication_still_works_inside_a_subfolder()
    {
        using var vault = new TempVault();
        vault.Write(Path.Combine("Meetings", "Standup.md"), "the first one");
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.CreateIndependentNote("Meetings/Standup", "the second one");

        Assert.Equal(Path.Combine(vault.Root, "Meetings", "Standup 2.md"), result.Path);
        Assert.Equal("14:32 — [[Meetings/Standup 2]]\n", vault.Read(DailyRel));
        Assert.Equal("the first one", vault.Read(Path.Combine("Meetings", "Standup.md")));
    }
}
