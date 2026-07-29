using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// Hotkey parsing. Named to run under the same <c>--filter Settings</c> as the rest of the
/// configuration surface, since the hotkey string is a settings value.
/// </summary>
public class SettingsHotkeyTests
{
    [Fact]
    public void Parses_the_shipped_default()
    {
        Assert.True(HotkeySpec.TryParse("Ctrl+Alt+N", out var spec));

        Assert.Equal(HotkeyModifiers.Control | HotkeyModifiers.Alt, spec.Modifiers);
        Assert.Equal(0x4Eu, spec.VirtualKey);
        Assert.Equal(HotkeySpec.Default, spec);
    }

    /// <summary>Modifier values must equal the Win32 MOD_* constants — they are passed to
    /// RegisterHotKey unchanged, so a mismatch registers the wrong chord silently.</summary>
    [Theory]
    [InlineData(HotkeyModifiers.Alt, 0x0001)]
    [InlineData(HotkeyModifiers.Control, 0x0002)]
    [InlineData(HotkeyModifiers.Shift, 0x0004)]
    [InlineData(HotkeyModifiers.Win, 0x0008)]
    public void Modifier_flags_match_the_Win32_constants(HotkeyModifiers modifier, int expected)
    {
        Assert.Equal(expected, (int)modifier);
    }

    [Theory]
    [InlineData("ctrl+alt+n")]
    [InlineData("CTRL+ALT+N")]
    [InlineData("Ctrl + Alt + N")]
    [InlineData("Control+Alt+N")]
    public void Parsing_is_case_and_whitespace_insensitive(string input)
    {
        Assert.True(HotkeySpec.TryParse(input, out var spec));
        Assert.Equal(HotkeySpec.Default, spec);
    }

    [Theory]
    [InlineData("Ctrl+Shift+Space", 0x20)]
    [InlineData("Win+F9", 0x78)]
    [InlineData("Ctrl+F12", 0x7B)]   // VK_F1 is 0x70, so F12 == 0x70 + 11
    [InlineData("Ctrl+F1", 0x70)]
    [InlineData("Ctrl+F24", 0x87)]
    [InlineData("Alt+Enter", 0x0D)]
    [InlineData("Ctrl+Alt+Delete", 0x2E)]
    [InlineData("Ctrl+Alt+7", 0x37)]
    [InlineData("Ctrl+Up", 0x26)]
    public void Parses_named_and_function_keys(string input, int expectedVk)
    {
        Assert.True(HotkeySpec.TryParse(input, out var spec));
        Assert.Equal((uint)expectedVk, spec.VirtualKey);
    }

    [Fact]
    public void Recognises_every_modifier_at_once()
    {
        Assert.True(HotkeySpec.TryParse("Ctrl+Alt+Shift+Win+K", out var spec));

        Assert.Equal(
            HotkeyModifiers.Control | HotkeyModifiers.Alt | HotkeyModifiers.Shift | HotkeyModifiers.Win,
            spec.Modifiers);
    }

    /// <summary>A modifier-less hotkey would swallow a bare keypress across the whole OS.</summary>
    [Theory]
    [InlineData("N")]
    [InlineData("F9")]
    [InlineData("Space")]
    public void Rejects_a_hotkey_with_no_modifier(string input)
    {
        Assert.False(HotkeySpec.TryParse(input, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]          // modifiers only, no trigger key
    [InlineData("Ctrl+Alt+N+M")]      // two trigger keys
    [InlineData("Ctrl+NotAKey")]
    [InlineData("Ctrl+F25")]          // beyond VK_F24
    [InlineData("Ctrl+F0")]
    public void Rejects_malformed_input(string? input)
    {
        Assert.False(HotkeySpec.TryParse(input, out _));
    }

    [Theory]
    [InlineData("Ctrl+Alt+N", "Ctrl+Alt+N")]
    [InlineData("alt+ctrl+n", "Ctrl+Alt+N")]          // canonical modifier order
    [InlineData("win+shift+f5", "Shift+Win+F5")]
    [InlineData("Ctrl+Space", "Ctrl+Space")]
    public void Display_round_trips_to_a_canonical_form(string input, string expected)
    {
        Assert.True(HotkeySpec.TryParse(input, out var spec));

        Assert.Equal(expected, spec.Display);
        Assert.True(HotkeySpec.TryParse(spec.Display, out var reparsed));
        Assert.Equal(spec, reparsed);
    }

    [Fact]
    public void The_settings_default_string_is_itself_parseable()
    {
        var settingsDefault = new SecretarySettings().Hotkey;

        Assert.True(HotkeySpec.TryParse(settingsDefault, out var spec));
        Assert.Equal(HotkeySpec.Default, spec);
    }
}
