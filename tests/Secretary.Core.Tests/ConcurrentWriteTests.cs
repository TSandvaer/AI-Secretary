using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// The vault lives in OneDrive and Obsidian usually has today's note open, so the writer
/// shares these files with other processes. These tests pin the two properties that matter:
/// no entry is lost under concurrency, and no handle is held open after a write returns.
/// </summary>
public class ConcurrentWriteTests
{
    private static readonly DateTimeOffset Wed1432 =
        new(2026, 7, 29, 14, 32, 0, TimeSpan.FromHours(2));

    private static string Rel =>
        Path.Combine("daily", "2026", "07-July", "2026-07-29-Wednesday.md");

    [Fact]
    public void Parallel_appends_all_survive()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));
        const int count = 60;

        Parallel.For(0, count, i => writer.AppendToDailyNote($"entry-{i:D3}"));

        var content = vault.Read(Rel)!;
        for (var i = 0; i < count; i++)
            Assert.Contains($"entry-{i:D3}", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Parallel_appends_produce_exactly_one_line_each_with_no_interleaving()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));
        const int count = 40;

        Parallel.For(0, count, i => writer.AppendToDailyNote($"entry-{i:D3}"));

        var lines = vault.Read(Rel)!
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .ToList();

        Assert.Equal(count, lines.Count);
        Assert.All(lines, l => Assert.StartsWith("14:32 — entry-", l, StringComparison.Ordinal));
        Assert.Equal(count, lines.Distinct().Count());
    }

    [Fact]
    public void Two_writer_instances_on_one_path_do_not_lose_entries()
    {
        using var vault = new TempVault();
        var clock = new FixedClock(Wed1432);
        var a = new NoteWriter(vault.Settings(), clock);
        var b = new NoteWriter(vault.Settings(), clock);

        Parallel.Invoke(
            () => { for (var i = 0; i < 20; i++) a.AppendToDailyNote($"a-{i:D2}"); },
            () => { for (var i = 0; i < 20; i++) b.AppendToDailyNote($"b-{i:D2}"); });

        var content = vault.Read(Rel)!;
        for (var i = 0; i < 20; i++)
        {
            Assert.Contains($"a-{i:D2}", content, StringComparison.Ordinal);
            Assert.Contains($"b-{i:D2}", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// After a write returns, the file must be immediately openable for exclusive access —
    /// proof the writer isn't holding a handle across the interaction.
    /// </summary>
    [Fact]
    public void No_handle_is_held_after_the_write_returns()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        var result = writer.AppendToDailyNote("entry");

        using var exclusive = new FileStream(
            result.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.True(exclusive.Length > 0);
    }

    /// <summary>Simulates Obsidian or OneDrive briefly locking the note mid-write.</summary>
    [Fact]
    public async Task Retries_through_a_transient_external_lock()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));
        writer.AppendToDailyNote("existing");

        var path = Path.Combine(vault.Root, Rel);
        var blocker = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        // Release the lock shortly after the write starts retrying.
        var release = Task.Run(async () =>
        {
            await Task.Delay(120);
            blocker.Dispose();
        });

        writer.AppendToDailyNote("written after the lock cleared");
        await release;

        Assert.Contains("written after the lock cleared", vault.Read(Rel)!, StringComparison.Ordinal);
    }

    [Fact]
    public void Independent_note_and_its_backlink_both_land_under_concurrency()
    {
        using var vault = new TempVault();
        var writer = new NoteWriter(vault.Settings(), new FixedClock(Wed1432));

        Parallel.For(0, 15, i => writer.CreateIndependentNote($"note-{i:D2}", $"body {i}"));

        var daily = vault.Read(Rel)!;
        for (var i = 0; i < 15; i++)
        {
            Assert.NotNull(vault.Read($"note-{i:D2}.md"));
            Assert.Contains($"[[note-{i:D2}]]", daily, StringComparison.Ordinal);
        }
    }
}
