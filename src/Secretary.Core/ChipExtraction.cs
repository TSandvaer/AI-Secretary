using System.Text.Json;
using System.Text.Json.Serialization;

namespace Secretary.Core;

/// <summary>
/// One concrete detail a model spotted in a capture, offered to the user as a one-click insert.
/// </summary>
/// <param name="Label">Short text for the chip button.</param>
/// <param name="Text">What gets inserted into the note body when clicked.</param>
public readonly record struct DetailChip(string Label, string Text);

/// <summary>
/// Prompt and response handling for capture-to-chips extraction.
/// </summary>
/// <remarks>
/// Lives in Core, separate from whatever actually invokes a model, because the fragile part is
/// not the invocation — it is trusting a model's free-text response enough to put it in front of
/// the user. Parsing is therefore defensive and independently testable: a model may wrap JSON in
/// prose, fence it in markdown, return an object instead of an array, or return nothing useful.
/// None of that may throw, and none of it may produce a chip that inserts junk into a note.
/// </remarks>
public static class ChipExtraction
{
    /// <summary>Chips beyond this are dropped — the modal has room for a handful, not a list.</summary>
    public const int MaxChips = 5;

    private const int MaxLabelLength = 48;
    private const int MaxTextLength = 400;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// The extraction prompt.
    /// </summary>
    /// <remarks>
    /// Three things it deliberately does. It asks for concrete artefacts (IDs, error codes,
    /// filenames) and explicitly rejects "what apps are open" observations, because the latter is
    /// what a screenshot mostly yields and it is worthless in a work log. It demands a bare JSON
    /// array so the response is machine-readable. And it forbids transcribing personal data,
    /// because a work screen routinely shows customer records that have no business being copied
    /// into a note by a model that cannot tell them apart from a ticket title.
    /// </remarks>
    // $$ rather than $: in a raw interpolated string the number of dollars sets how many braces
    // open an interpolation, so with $$ the placeholders are {{...}} and the single braces in the
    // JSON example below are literal. ({{ is not an escape sequence in raw strings.)
    public static string BuildPrompt(string imagePath) =>
        $$"""
        Read the screenshot at {{imagePath}}.

        Identify up to {{MaxChips}} concrete, factual details a developer might want to record in a
        work log. Prefer things with an identifier: a work-item or ticket ID and its title, an
        exact error code with the file it occurred in, a URL, a branch name, a build or test result.

        Do NOT report which applications are open, how the screen is laid out, or anything you are
        inferring rather than reading. If you cannot read a value precisely, leave it out.

        Do NOT transcribe personal data of private individuals: names, phone numbers, postal
        addresses, personal email addresses, or national identification numbers. Corporate
        identifiers and work-item text are fine.

        Respond with ONLY a JSON array and no other text:
        [{"label": "short chip label", "text": "text to insert into the note"}]

        Return [] if nothing concrete is readable.
        """;

    /// <summary>
    /// Parses a model response into chips, never throwing.
    /// </summary>
    /// <returns>
    /// The chips found, or an empty list. An empty result is a normal outcome — the model may have
    /// legitimately found nothing — so callers should not treat it as an error.
    /// </returns>
    public static IReadOnlyList<DetailChip> ParseResponse(string? response)
    {
        if (string.IsNullOrWhiteSpace(response))
            return [];

        var json = ExtractJsonArray(response);
        if (json is null)
            return [];

        try
        {
            var raw = JsonSerializer.Deserialize<List<RawChip>>(json, JsonOptions);
            if (raw is null)
                return [];

            return raw
                .Select(Normalise)
                .Where(c => c is not null)
                .Select(c => c!.Value)
                .Take(MaxChips)
                .ToList();
        }
        catch (JsonException)
        {
            // A model that returned almost-JSON is a normal failure, not an exceptional one.
            return [];
        }
    }

    /// <summary>
    /// Finds the outermost JSON array in a response, tolerating prose or markdown fencing around
    /// it. Scans for the first '[' and the last ']' rather than requiring a bare array, because
    /// "Here are the details:\n```json\n[...]\n```" is a common and otherwise-valid response.
    /// </summary>
    private static string? ExtractJsonArray(string response)
    {
        var start = response.IndexOf('[');
        var end = response.LastIndexOf(']');

        return start >= 0 && end > start
            ? response[start..(end + 1)]
            : null;
    }

    /// <summary>
    /// Validates and trims one chip, returning null if it cannot be shown safely. A chip with no
    /// insertable text is useless; a chip with no label can borrow its text.
    /// </summary>
    private static DetailChip? Normalise(RawChip raw)
    {
        var text = Collapse(raw.Text);
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var label = Collapse(raw.Label);
        if (string.IsNullOrWhiteSpace(label))
            label = text;

        if (label.Length > MaxLabelLength)
            label = label[..MaxLabelLength].TrimEnd() + "…";

        if (text.Length > MaxTextLength)
            text = text[..MaxTextLength].TrimEnd();

        return new DetailChip(label, text);
    }

    /// <summary>
    /// Collapses whitespace and strips control characters. A chip label containing a newline
    /// would break the button layout; a note entry containing one is fine, but the model tends to
    /// pad values with stray whitespace either way.
    /// </summary>
    private static string Collapse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        var cleaned = new string(value.Select(c => char.IsControl(c) ? ' ' : c).ToArray());
        return string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    private sealed class RawChip
    {
        [JsonPropertyName("label")] public string? Label { get; set; }
        [JsonPropertyName("text")] public string? Text { get; set; }
    }
}
