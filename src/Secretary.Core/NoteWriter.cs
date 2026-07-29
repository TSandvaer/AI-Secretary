using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Secretary.Core;

/// <summary>Where a captured detail should land.</summary>
public enum NoteTarget
{
    DailyNote,
    IndependentNote
}

/// <summary>Result of a write, for reporting back in the UI.</summary>
/// <param name="Path">Absolute path of the file the body was written to.</param>
/// <param name="DailyNotePath">
/// Absolute path of the daily note. Equals <paramref name="Path"/> for a daily-note write;
/// for an independent note this is the file that received the backlink.
/// </param>
/// <param name="Entry">The exact line(s) appended.</param>
public readonly record struct WriteResult(string Path, string DailyNotePath, string Entry);

/// <summary>
/// Writes secretary entries into an Obsidian vault.
/// </summary>
/// <remarks>
/// <para><b>Concurrency.</b> Obsidian and OneDrive are both touching these files. Every write is
/// a single read-modify-write that opens the file, does its work, and closes immediately — the
/// handle is never held across the UI interaction. Within the process, writes to the same path
/// are serialised by a per-path semaphore; across processes, a transient sharing violation is
/// retried with backoff rather than surfaced as a failure.</para>
/// <para><b>Line endings.</b> The existing file's convention wins, so the app never introduces
/// mixed CRLF/LF into a note the user has been editing by hand.</para>
/// </remarks>
public sealed class NoteWriter
{
    private const int MaxWriteAttempts = 5;
    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromMilliseconds(40);

    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PathLocks =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly SecretarySettings _settings;
    private readonly IClock _clock;

    public NoteWriter(SecretarySettings settings, IClock? clock = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Formats an entry as <c>HH:mm — body</c>, preserving multi-line bodies.</summary>
    public string FormatEntry(string body)
    {
        var stamp = _clock.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        return $"{stamp} {_settings.TimestampSeparator} {body.Trim()}";
    }

    /// <summary>Appends a timestamped entry to today's daily note, creating it if absent.</summary>
    public WriteResult AppendToDailyNote(string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        var path = DailyNotePathForToday();
        var entry = FormatEntry(body);
        AppendBlock(path, entry);
        return new WriteResult(path, path, entry);
    }

    /// <summary>
    /// Creates an independent note and appends a timestamped <c>[[wiki-link]]</c> to today's
    /// daily note, so the day's record still shows that the thought happened.
    /// </summary>
    /// <param name="noteName">Desired name; sanitised, and derived from the body when blank.</param>
    public WriteResult CreateIndependentNote(string noteName, string body)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        // Sanitisation deliberately happens inside IndependentNoteFullPath so that any '/' in the
        // name is consumed as folder structure before illegal characters would have stripped it.
        var name = string.IsNullOrWhiteSpace(noteName)
            ? VaultPaths.DeriveNoteName(body)
            : noteName;

        var notePath = VaultPaths.IndependentNoteFullPath(
            _settings.VaultRoot, _settings.IndependentNoteFolder, name);

        notePath = EnsureUniquePath(notePath, out _);

        AppendBlock(notePath, body.Trim());

        // Derived from the final path, so the link stays correct both when de-duplication renamed
        // the file and when the name placed it in a sub-folder.
        var dailyPath = DailyNotePathForToday();
        var backlink = FormatEntry($"[[{VaultPaths.WikiLinkTarget(_settings.VaultRoot, notePath)}]]");
        AppendBlock(dailyPath, backlink);

        return new WriteResult(notePath, dailyPath, backlink);
    }

    /// <summary>Absolute path of today's daily note, per the vault's configured layout.</summary>
    public string DailyNotePathForToday() => VaultPaths.DailyNoteFullPath(
        _settings.VaultRoot,
        DateOnly.FromDateTime(_clock.Now.LocalDateTime),
        _settings.DailyNoteFolder);

    /// <summary>
    /// If <paramref name="path"/> is taken, appends " 2", " 3"… until free. Prevents an
    /// independent note from silently overwriting an existing one with the same title.
    /// </summary>
    private static string EnsureUniquePath(string path, out string finalName)
    {
        var dir = Path.GetDirectoryName(path)!;
        var baseName = Path.GetFileNameWithoutExtension(path);
        finalName = baseName;

        if (!File.Exists(path))
            return path;

        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{baseName} {i}.md");
            if (File.Exists(candidate))
                continue;

            finalName = $"{baseName} {i}";
            return candidate;
        }

        throw new IOException($"Could not find a free file name for '{baseName}'.");
    }

    /// <summary>
    /// Appends <paramref name="block"/> to <paramref name="path"/>, separated from any existing
    /// content by exactly one blank line. Creates the file and its parent directories if needed.
    /// </summary>
    private static void AppendBlock(string path, string block)
    {
        var gate = PathLocks.GetOrAdd(Path.GetFullPath(path), _ => new SemaphoreSlim(1, 1));
        gate.Wait();
        try
        {
            var delay = InitialRetryDelay;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    WriteOnce(path, block);
                    return;
                }
                catch (IOException) when (attempt < MaxWriteAttempts)
                {
                    // Obsidian's save, OneDrive's sync, or an AV scanner holding the file.
                    Thread.Sleep(delay);
                    delay *= 2;
                }
                catch (UnauthorizedAccessException) when (attempt < MaxWriteAttempts)
                {
                    Thread.Sleep(delay);
                    delay *= 2;
                }
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static void WriteOnce(string path, string block)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var existing = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        var newline = existing.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

        var sb = new StringBuilder();
        var trimmed = existing.TrimEnd('\r', '\n');

        if (trimmed.Length > 0)
        {
            sb.Append(trimmed);
            sb.Append(newline).Append(newline);
        }

        sb.Append(block.Replace("\r\n", "\n", StringComparison.Ordinal)
                       .Replace("\n", newline, StringComparison.Ordinal));
        sb.Append(newline);

        // Single short-lived handle: written and closed before the method returns.
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }
}
