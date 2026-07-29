using System.Globalization;

namespace Secretary.Core;

/// <summary>
/// Pure path arithmetic for an Obsidian vault.
/// </summary>
/// <remarks>
/// Every date token here is formatted with <see cref="CultureInfo.InvariantCulture"/>.
/// This is load-bearing, not defensive: the target machine runs a Danish locale, where
/// the current-culture rendering of <c>MMMM</c>/<c>dddd</c> is "juli"/"onsdag". The vault
/// on disk uses English names ("07-July", "2026-07-29-Wednesday.md"), so a current-culture
/// format silently writes to a path that does not exist and creates a parallel Danish tree.
/// </remarks>
public static class VaultPaths
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Characters Windows forbids in a file name, plus path separators.</summary>
    private static readonly char[] IllegalNameChars =
        Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\' }).Distinct().ToArray();

    /// <summary>
    /// Relative path of a daily note, matching Obsidian's configured
    /// <c>YYYY/MM-MMMM/YYYY-MM-DD-dddd</c> format — e.g. <c>daily/2026/07-July/2026-07-29-Wednesday.md</c>.
    /// </summary>
    public static string DailyNoteRelativePath(DateOnly date, string dailyFolder = "daily")
    {
        // Quoted separators so the format string can never pick up a culture-specific
        // date separator. Segments are combined by Path.Combine, not embedded as '/'.
        var year = date.ToString("yyyy", Inv);
        var monthFolder = date.ToString("MM'-'MMMM", Inv);
        var fileName = date.ToString("yyyy'-'MM'-'dd'-'dddd", Inv) + ".md";

        return string.IsNullOrEmpty(dailyFolder)
            ? Path.Combine(year, monthFolder, fileName)
            : Path.Combine(dailyFolder, year, monthFolder, fileName);
    }

    /// <summary>Absolute path of a daily note inside <paramref name="vaultRoot"/>.</summary>
    public static string DailyNoteFullPath(string vaultRoot, DateOnly date, string dailyFolder = "daily")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultRoot);
        return Path.Combine(vaultRoot, DailyNoteRelativePath(date, dailyFolder));
    }

    /// <summary>
    /// Absolute path of an independent note. <paramref name="folder"/> is the configured default
    /// folder relative to the vault root (empty means the vault root itself), and
    /// <paramref name="noteNameOrPath"/> may itself contain <c>/</c> or <c>\</c> to nest the note
    /// in sub-folders below that — e.g. <c>Meetings/Standup</c>.
    /// </summary>
    public static string IndependentNoteFullPath(string vaultRoot, string folder, string noteNameOrPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultRoot);

        var segments = SanitizeNoteRelativePath(noteNameOrPath);
        segments[^1] += ".md";

        var parts = new List<string> { vaultRoot };
        if (!string.IsNullOrWhiteSpace(folder))
            parts.AddRange(SanitizeNoteRelativePath(folder));
        parts.AddRange(segments);

        return Path.Combine([.. parts]);
    }

    /// <summary>
    /// Splits a user-supplied note name into sanitised path segments, so typing
    /// <c>Meetings/Standup</c> nests the note instead of producing a file literally called
    /// "Meetings Standup".
    /// </summary>
    /// <remarks>
    /// Each segment is run through <see cref="SanitizeNoteName"/> individually — the separator is
    /// consumed as structure before the illegal-character pass would have eaten it. Traversal is
    /// dropped rather than rejected: <c>..</c> and <c>.</c> segments are discarded, and because
    /// every remaining segment has already had path separators stripped, no combination of input
    /// can produce a path outside the vault. Depth is capped so a pasted URL cannot create a
    /// twenty-deep tree by accident.
    /// </remarks>
    public static string[] SanitizeNoteRelativePath(string? input, int maxDepth = 6)
    {
        if (string.IsNullOrWhiteSpace(input))
            return ["Untitled"];

        var segments = input
            .Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            // Drop traversal and self-references outright; they carry no name information.
            .Where(s => s.Length > 0 && s != "." && s != "..")
            .Select(TrySanitizeSegment)
            // Null means the segment held nothing usable once illegal characters were removed,
            // e.g. "a/???/b" — skip it rather than inventing an "Untitled" folder mid-path.
            .Where(s => s is not null)
            .Select(s => s!)
            .Take(maxDepth)
            .ToArray();

        return segments.Length == 0 ? ["Untitled"] : segments;
    }

    /// <summary>
    /// Sanitises one path segment, returning null when nothing usable survives — as distinct from
    /// <see cref="SanitizeNoteName"/>, whose "Untitled" fallback is right for a whole note name
    /// but wrong for an intermediate folder.
    /// </summary>
    private static string? TrySanitizeSegment(string segment)
    {
        var cleaned = SanitizeNoteName(segment);

        // SanitizeNoteName substitutes "Untitled" when it strips everything. Only honour that
        // here if the user genuinely typed it.
        if (cleaned == "Untitled" && !segment.Trim().Equals("Untitled", StringComparison.OrdinalIgnoreCase))
            return null;

        return cleaned;
    }

    /// <summary>
    /// The wiki-link target for a note, as a vault-relative path without the <c>.md</c> extension
    /// and with forward slashes — e.g. <c>Meetings/Standup</c>.
    /// </summary>
    /// <remarks>
    /// Path-qualified rather than a bare filename, because a bare <c>[[Standup]]</c> is ambiguous
    /// once the same name exists in two folders, and Obsidian resolves the qualified form in both
    /// cases. For a note directly in the vault root this reduces to the plain name anyway.
    /// </remarks>
    public static string WikiLinkTarget(string vaultRoot, string fullNotePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vaultRoot);

        var relative = Path.GetRelativePath(vaultRoot, fullNotePath);

        if (relative.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            relative = relative[..^3];

        return relative.Replace('\\', '/');
    }

    /// <summary>
    /// Turns arbitrary user text into a safe Obsidian note name: strips characters Windows
    /// forbids and the ones Obsidian uses for wiki-link syntax, collapses whitespace, trims
    /// trailing dots and spaces (which Windows silently drops), and caps the length.
    /// </summary>
    public static string SanitizeNoteName(string name, int maxLength = 120)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "Untitled";

        var cleaned = new string(name
            .Select(c => IllegalNameChars.Contains(c) ? ' ' : c)
            // '[' ']' '#' '^' '|' break Obsidian wiki-links; ':' is already illegal on Windows.
            .Select(c => c is '[' or ']' or '#' or '^' or '|' ? ' ' : c)
            .Select(c => char.IsControl(c) ? ' ' : c)
            .ToArray());

        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        cleaned = cleaned.TrimEnd('.', ' ');

        if (cleaned.Length > maxLength)
            cleaned = cleaned[..maxLength].TrimEnd('.', ' ');

        return string.IsNullOrWhiteSpace(cleaned) ? "Untitled" : cleaned;
    }

    /// <summary>
    /// Derives a note name from body text when the user hasn't supplied one — the local
    /// heuristic that stands in for an LLM-generated title in v1.
    /// </summary>
    public static string DeriveNoteName(string body, int wordCount = 6)
    {
        if (string.IsNullOrWhiteSpace(body))
            return "Untitled";

        var firstLine = body
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? body;

        var words = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(wordCount);
        return SanitizeNoteName(string.Join(' ', words));
    }
}
