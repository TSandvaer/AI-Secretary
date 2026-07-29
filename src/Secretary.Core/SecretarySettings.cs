using System.Text.Json;
using System.Text.Json.Serialization;

namespace Secretary.Core;

/// <summary>What "detail from current screen" actually photographs.</summary>
public enum CaptureScope
{
    /// <summary>The whole monitor the focused window is on.</summary>
    Screen,

    /// <summary>Only the focused window's rectangle.</summary>
    ForegroundWindow
}

/// <summary>User-editable configuration, surfaced by tray → Settings.</summary>
public sealed class SecretarySettings
{
    /// <summary>Absolute path to the Obsidian vault root.</summary>
    public string VaultRoot { get; set; } = "";

    /// <summary>Vault-relative folder holding daily notes. Matches Obsidian's daily-notes setting.</summary>
    public string DailyNoteFolder { get; set; } = "daily";

    /// <summary>Vault-relative folder for independent notes. Empty means the vault root.</summary>
    public string IndependentNoteFolder { get; set; } = "";

    /// <summary>Global hotkey that opens the secretary modal.</summary>
    public string Hotkey { get; set; } = "Ctrl+Alt+N";

    /// <summary>Separator between the HH:mm stamp and the entry body.</summary>
    public string TimestampSeparator { get; set; } = "—";

    /// <summary>
    /// Read the Windows clipboard *history* (Win+V) rather than just the current clipboard.
    /// Off by default: history is disabled on a stock machine and, once enabled, retains the
    /// last 25 copied items — which on a work machine can include customer data.
    /// </summary>
    public bool UseClipboardHistory { get; set; } = false;

    /// <summary>Whether the "detail from current screen" source is offered at all.</summary>
    public bool EnableScreenCapture { get; set; } = true;

    /// <summary>
    /// Whether a capture covers the whole monitor or just the focused window.
    /// </summary>
    /// <remarks>
    /// Matters more than it sounds on an ultrawide. On a single 5120×1440 32:9 display — one
    /// logical monitor, not two panels — vision models downscale to 2576 px on the long edge, so
    /// a full-screen grab is squashed to roughly 2576×724 and small text stops being legible.
    /// A focused window on the same display measures about 2560×1392, which passes through
    /// essentially untouched. Hence the default:
    /// <see cref="CaptureScope.ForegroundWindow"/> is both sharper and cheaper here.
    /// Switch to <see cref="CaptureScope.Screen"/> when the surrounding context matters more
    /// than legibility.
    /// </remarks>
    public CaptureScope CaptureScope { get; set; } = CaptureScope.ForegroundWindow;

    /// <summary>
    /// Master switch for sending a capture off the machine so a model can extract detail chips
    /// from it. Ships off.
    /// </summary>
    /// <remarks>
    /// This is the only setting in the app that causes data to leave the machine. Everything else
    /// — capture, preview, note writing — is local. It is off by default because a screen on a
    /// work machine can show customer data, and transmitting that to a third-party model is a
    /// data-protection decision rather than a convenience toggle.
    /// </remarks>
    public bool SendCapturesToApi { get; set; } = false;

    /// <summary>
    /// Optional full path to the Claude Code executable. Blank auto-detects: <c>~/.local/bin</c>
    /// first, then PATH.
    /// </summary>
    public string ClaudeCliPath { get; set; } = "";

    /// <summary>
    /// Argument template for the extraction call. <c>{prompt}</c> is replaced with the generated
    /// prompt; every other token is passed through as a separate argument.
    /// </summary>
    /// <remarks>
    /// Exposed as a setting rather than hard-coded because the CLI's flags are the part of this
    /// integration most likely to need adjusting — a rename or an added requirement upstream
    /// should be a config edit, not a rebuild. Run <c>--selftest-extract</c> to see the exact
    /// command used and the raw response.
    /// </remarks>
    public string ClaudeCliArguments { get; set; } = DefaultClaudeCliArguments;

    /// <summary>
    /// Print mode, pinned to Sonnet, with only the file-reading tool allowed — the extraction
    /// needs to read one image and nothing else.
    /// </summary>
    public const string DefaultClaudeCliArguments = "-p {prompt} --model sonnet --allowedTools Read";

    /// <summary>How long to wait for an extraction before abandoning it.</summary>
    /// <remarks>
    /// Generous, because Claude Code boots a whole agent environment per invocation. Extraction
    /// runs alongside the user typing, so a slow answer costs nothing but a late chip.
    /// </remarks>
    public int ExtractionTimeoutSeconds { get; set; } = 45;

    /// <summary>Launch the tray app at login.</summary>
    public bool RunAtStartup { get; set; } = true;

    public SecretarySettings Clone() => (SecretarySettings)MemberwiseClone();
}

/// <summary>Loads and saves <see cref="SecretarySettings"/> as JSON.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private readonly string _path;

    public SettingsStore(string? path = null) => _path = path ?? DefaultPath;

    public string Path => _path;

    /// <summary>
    /// <c>%APPDATA%\Secretary\settings.json</c> on Windows; the XDG/Application Support
    /// equivalent elsewhere, via <see cref="Environment.SpecialFolder.ApplicationData"/>.
    /// </summary>
    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Secretary",
        "settings.json");

    /// <summary>Loads settings, returning defaults if the file is absent or unreadable.</summary>
    public SecretarySettings Load()
    {
        if (!File.Exists(_path))
            return new SecretarySettings();

        try
        {
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<SecretarySettings>(json, JsonOptions)
                   ?? new SecretarySettings();
        }
        catch (JsonException)
        {
            // A corrupt settings file must not stop the app from starting.
            return new SecretarySettings();
        }
    }

    public void Save(SecretarySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var dir = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        File.WriteAllText(_path, JsonSerializer.Serialize(settings, JsonOptions));
    }
}
