using System.Globalization;

namespace Secretary.Core;

/// <summary>
/// Modifier flags for a global hotkey. Values deliberately match the Win32 <c>MOD_*</c>
/// constants so the spec can be handed to <c>RegisterHotKey</c> without translation.
/// </summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0x0000,
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Win = 0x0008
}

/// <summary>
/// A parsed global hotkey, e.g. <c>Ctrl+Alt+N</c>.
/// </summary>
/// <remarks>
/// Parsing lives here rather than in the Windows layer because it is pure text handling and
/// is the one part of the hotkey feature that can be verified without a message pump.
/// </remarks>
public readonly record struct HotkeySpec(HotkeyModifiers Modifiers, uint VirtualKey)
{
    /// <summary>Canonical text form, with modifiers in a stable order.</summary>
    public string Display
    {
        get
        {
            var parts = new List<string>(4);
            if (Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
            if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
            if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
            if (Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
            parts.Add(KeyName(VirtualKey));
            return string.Join('+', parts);
        }
    }

    /// <summary>
    /// A hotkey with no modifier would swallow a bare keypress system-wide, so at least one
    /// modifier is required for a spec to be registerable.
    /// </summary>
    public bool IsValid => Modifiers != HotkeyModifiers.None && VirtualKey != 0;

    public static HotkeySpec Default => new(HotkeyModifiers.Control | HotkeyModifiers.Alt, 0x4E); // Ctrl+Alt+N

    /// <summary>
    /// Parses forms like <c>Ctrl+Alt+N</c>, <c>ctrl + shift + space</c>, <c>Win+F9</c>.
    /// Returns false for unknown keys, empty input, or a spec with no modifier.
    /// </summary>
    public static bool TryParse(string? text, out HotkeySpec spec)
    {
        spec = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var modifiers = HotkeyModifiers.None;
        uint key = 0;

        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries))
        {
            var token = raw.Trim();
            if (token.Length == 0)
                return false;

            switch (token.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= HotkeyModifiers.Control; continue;
                case "alt": modifiers |= HotkeyModifiers.Alt; continue;
                case "shift": modifiers |= HotkeyModifiers.Shift; continue;
                case "win" or "super" or "meta" or "cmd": modifiers |= HotkeyModifiers.Win; continue;
            }

            // Anything that is not a modifier is the trigger key; a second one is malformed.
            if (key != 0)
                return false;

            if (!TryParseKey(token, out key))
                return false;
        }

        spec = new HotkeySpec(modifiers, key);
        return spec.IsValid;
    }

    private static bool TryParseKey(string token, out uint vk)
    {
        vk = 0;

        if (token.Length == 1)
        {
            var c = char.ToUpperInvariant(token[0]);
            if (c is >= 'A' and <= 'Z') { vk = c; return true; }
            if (c is >= '0' and <= '9') { vk = c; return true; }
            return false;
        }

        if (token.Length is 2 or 3 && (token[0] is 'F' or 'f')
            && int.TryParse(token.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var fn)
            && fn is >= 1 and <= 24)
        {
            vk = (uint)(0x70 + fn - 1); // VK_F1 = 0x70
            return true;
        }

        vk = token.ToLowerInvariant() switch
        {
            "space" => 0x20,
            "enter" or "return" => 0x0D,
            "tab" => 0x09,
            "escape" or "esc" => 0x1B,
            "insert" or "ins" => 0x2D,
            "delete" or "del" => 0x2E,
            "home" => 0x24,
            "end" => 0x23,
            "pageup" or "pgup" => 0x21,
            "pagedown" or "pgdn" => 0x22,
            "left" => 0x25,
            "up" => 0x26,
            "right" => 0x27,
            "down" => 0x28,
            _ => 0
        };

        return vk != 0;
    }

    private static string KeyName(uint vk) => vk switch
    {
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x70 + 1).ToString(CultureInfo.InvariantCulture),
        0x20 => "Space",
        0x0D => "Enter",
        0x09 => "Tab",
        0x1B => "Escape",
        0x2D => "Insert",
        0x2E => "Delete",
        0x24 => "Home",
        0x23 => "End",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        _ => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture)
    };
}
