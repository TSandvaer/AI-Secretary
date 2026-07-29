using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// Parsing a model's free-text response into chips.
/// </summary>
/// <remarks>
/// <para>These tests exist because the response is untrusted input. A model may fence its JSON,
/// prepend prose, omit fields, pad values with whitespace, or return something that is not JSON at
/// all. Every one of those must degrade to "no chips" rather than throwing, because this runs while
/// the user is mid-sentence in the note box and an exception there would close the modal under
/// them.</para>
/// <para>Deliberately written with ordinary escaped string literals rather than raw strings: the
/// fixtures are JSON full of braces and quotes, and raw-string escaping rules (where <c>\n</c> is
/// literal and <c>{{</c> is not an escape) make them a trap rather than a convenience.</para>
/// </remarks>
public class ChipExtractionTests
{
    [Fact]
    public void Parses_a_bare_json_array()
    {
        var chips = ChipExtraction.ParseResponse(
            "[{\"label\":\"Ticket 1234\",\"text\":\"[1234 Widget page](https://tracker.example.com/1234)\"}]");

        var chip = Assert.Single(chips);
        Assert.Equal("Ticket 1234", chip.Label);
        Assert.Contains("tracker.example.com", chip.Text, StringComparison.Ordinal);
    }

    /// <summary>Models routinely wrap JSON in prose or a markdown fence despite being told not to.</summary>
    [Theory]
    [InlineData("Here are the details I found:\n[{\"label\":\"A\",\"text\":\"a\"}]")]
    [InlineData("```json\n[{\"label\":\"A\",\"text\":\"a\"}]\n```")]
    [InlineData("[{\"label\":\"A\",\"text\":\"a\"}]\n\nLet me know if you want more.")]
    [InlineData("  \t [{\"label\":\"A\",\"text\":\"a\"}] \n")]
    public void Tolerates_prose_and_markdown_fencing_around_the_array(string response)
    {
        var chip = Assert.Single(ChipExtraction.ParseResponse(response));

        Assert.Equal("A", chip.Label);
    }

    [Fact]
    public void Reads_property_names_case_insensitively()
    {
        Assert.Single(ChipExtraction.ParseResponse("[{\"Label\":\"A\",\"TEXT\":\"a\"}]"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[]")]
    [InlineData("I could not read anything useful from the screenshot.")]
    [InlineData("{\"label\":\"A\",\"text\":\"a\"}")]   // an object, not an array
    [InlineData("[{\"label\":\"A\",\"text\":")]         // truncated mid-response
    [InlineData("[not json at all]")]
    [InlineData("[1, 2, 3]")]                           // an array of the wrong shape
    public void Anything_unusable_yields_no_chips_and_never_throws(string? response)
    {
        Assert.Empty(ChipExtraction.ParseResponse(response));
    }

    [Fact]
    public void A_chip_with_no_insertable_text_is_dropped()
    {
        var chips = ChipExtraction.ParseResponse(
            "[{\"label\":\"Has a label\",\"text\":\"   \"},{\"label\":\"Good\",\"text\":\"keep me\"}]");

        var chip = Assert.Single(chips);
        Assert.Equal("Good", chip.Label);
    }

    [Fact]
    public void A_chip_with_no_label_falls_back_to_its_text()
    {
        var chip = Assert.Single(
            ChipExtraction.ParseResponse("[{\"text\":\"CS0246 in WidgetController.cs\"}]"));

        Assert.Equal("CS0246 in WidgetController.cs", chip.Label);
    }

    [Fact]
    public void Whitespace_and_newlines_are_collapsed_so_the_button_layout_survives()
    {
        var chip = Assert.Single(ChipExtraction.ParseResponse(
            "[{\"label\":\"  Ticket\\n\\t1234  \",\"text\":\"  a   b  \"}]"));

        Assert.Equal("Ticket 1234", chip.Label);
        Assert.Equal("a b", chip.Text);
    }

    [Fact]
    public void An_over_long_label_is_truncated_with_an_ellipsis()
    {
        var response = "[{\"label\":\"" + new string('x', 200) + "\",\"text\":\"body\"}]";

        var chip = Assert.Single(ChipExtraction.ParseResponse(response));

        Assert.Equal(49, chip.Label.Length);   // 48 characters plus the ellipsis
        Assert.EndsWith("…", chip.Label, StringComparison.Ordinal);
    }

    [Fact]
    public void An_over_long_text_is_truncated_without_an_ellipsis()
    {
        // No ellipsis here: this string goes into the note, and a trailing "…" would be noise the
        // user has to delete.
        var response = "[{\"label\":\"short\",\"text\":\"" + new string('y', 900) + "\"}]";

        var chip = Assert.Single(ChipExtraction.ParseResponse(response));

        Assert.Equal(400, chip.Text.Length);
        Assert.DoesNotContain('…', chip.Text);
    }

    [Fact]
    public void No_more_than_the_maximum_number_of_chips_is_returned()
    {
        var many = string.Join(',', Enumerable.Range(0, 20)
            .Select(i => "{\"label\":\"L" + i + "\",\"text\":\"T" + i + "\"}"));

        var chips = ChipExtraction.ParseResponse("[" + many + "]");

        Assert.Equal(ChipExtraction.MaxChips, chips.Count);
    }

    [Fact]
    public void Extra_unknown_properties_are_ignored_rather_than_failing_the_parse()
    {
        var chips = ChipExtraction.ParseResponse(
            "[{\"label\":\"A\",\"text\":\"a\",\"confidence\":0.9,\"boundingBox\":[1,2,3,4]}]");

        Assert.Single(chips);
    }

    // ---- prompt ----

    [Fact]
    public void The_prompt_names_the_image_to_read()
    {
        Assert.Contains(
            "capture.png",
            ChipExtraction.BuildPrompt("capture.png"),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// The prompt must keep forbidding personal-data transcription. A work screen shows customer
    /// records, and a model cannot reliably tell a customer name from a ticket title — so the
    /// instruction not to copy them is the only control there is.
    /// </summary>
    [Fact]
    public void The_prompt_forbids_transcribing_personal_data()
    {
        var prompt = ChipExtraction.BuildPrompt("x.png");

        Assert.Contains("personal data", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("national identification", prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_prompt_asks_for_only_a_json_array()
    {
        var prompt = ChipExtraction.BuildPrompt("x.png");

        Assert.Contains("JSON array", prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("[]", prompt, StringComparison.Ordinal);
    }

    /// <summary>
    /// The JSON example in the prompt has to survive raw-string escaping intact, or the model is
    /// being shown a broken template. This is the regression guard for that.
    /// </summary>
    [Fact]
    public void The_prompt_contains_a_literal_json_example_with_single_braces()
    {
        var prompt = ChipExtraction.BuildPrompt("x.png");

        Assert.Contains("[{\"label\":", prompt.Replace(" ", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("{{", prompt, StringComparison.Ordinal);
    }

    /// <summary>Screenshots mostly yield "what apps are open", which is worthless in a work log.</summary>
    [Fact]
    public void The_prompt_rejects_which_applications_are_open()
    {
        Assert.Contains(
            "applications are open",
            ChipExtraction.BuildPrompt("x.png"),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_prompt_states_the_chip_limit_it_was_configured_with()
    {
        Assert.Contains(
            ChipExtraction.MaxChips.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ChipExtraction.BuildPrompt("x.png"),
            StringComparison.Ordinal);
    }
}
