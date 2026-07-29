using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media.Imaging;
using Secretary.App.Platform;
using Secretary.Core;

namespace Secretary.App.Views;

/// <summary>
/// The hotkey-driven capture modal: action → destination → source → compose → write.
/// </summary>
/// <remarks>
/// The screen capture is taken by the caller <em>before</em> this window is constructed and
/// handed in via <paramref name="capture"/>. That ordering is load-bearing: the moment this
/// modal is shown it becomes the foreground window, so a capture taken here would photograph
/// the modal instead of the user's work.
/// </remarks>
public partial class SecretaryModal : Window
{
    private enum Step { Action, Target, Source, Compose }

    private readonly SecretarySettings _settings;
    private readonly NoteWriter _writer;
    private readonly byte[]? _capturePng;

    private NoteTarget _target = NoteTarget.DailyNote;
    private Step _step = Step.Action;

    /// <summary>
    /// Whether a vault is configured and actually present. Everything that touches the filesystem
    /// must check this first — an unconfigured vault is a normal state on first run, not an error.
    /// </summary>
    private bool HasUsableVault =>
        !string.IsNullOrWhiteSpace(_settings.VaultRoot) && Directory.Exists(_settings.VaultRoot);

    /// <summary>Parameterless ctor exists only for the XAML designer.</summary>
    public SecretaryModal() : this(new SecretarySettings(), null) { }

    public SecretaryModal(SecretarySettings settings, byte[]? capturePng)
    {
        _settings = settings;
        _capturePng = capturePng;
        _writer = new NoteWriter(settings);

        InitializeComponent();

        // The vault may not be configured yet, in which case DailyNotePathForToday() throws by
        // design. A label is not worth taking the modal down for — show the reason instead.
        DailyPathHint.Text = HasUsableVault
            ? Path.GetFileName(_writer.DailyNotePathForToday())
            : "Vault not set — open Settings from the tray icon";

        ScreenSourceButton.IsEnabled = _capturePng is { Length: > 0 };
        ScreenSourceHint.Text = _capturePng is { Length: > 0 }
            ? $"Captured {_capturePng.Length / 1024:N0} KB from the screen you were on — stays on this machine"
            : "No capture available";

        KeyDown += OnKeyDown;
        Show(Step.Action);
    }

    // Do NOT hand-write InitializeComponent here — see the note in SettingsWindow.axaml.cs.
    // The generated overload is what populates the x:Name fields; a hand-written one silently
    // leaves them all null.

    // ---- step machine ----

    private void Show(Step step)
    {
        _step = step;

        StepAction.IsVisible = step == Step.Action;
        StepTarget.IsVisible = step == Step.Target;
        StepSource.IsVisible = step == Step.Source;
        StepCompose.IsVisible = step == Step.Compose;
        SaveButton.IsVisible = step == Step.Compose;

        SubHeaderText.Text = step switch
        {
            Step.Action => "What would you like to do?",
            Step.Target => "Where should it go?",
            Step.Source => "Where does the detail come from?",
            Step.Compose => _target == NoteTarget.DailyNote
                ? "Adding to today's daily note"
                : "Creating an independent note",
            _ => ""
        };

        if (step == Step.Compose)
            BodyBox.Focus();
    }

    private void OnChooseAddNote(object? sender, RoutedEventArgs e) => Show(Step.Target);

    private void OnChooseDaily(object? sender, RoutedEventArgs e)
    {
        _target = NoteTarget.DailyNote;
        NamePanel.IsVisible = false;
        Show(Step.Source);
    }

    private void OnChooseIndependent(object? sender, RoutedEventArgs e)
    {
        _target = NoteTarget.IndependentNote;
        NamePanel.IsVisible = true;
        Show(Step.Source);
    }

    private void OnChooseScreen(object? sender, RoutedEventArgs e)
    {
        if (_capturePng is { Length: > 0 })
        {
            using var ms = new MemoryStream(_capturePng);
            CapturePreview.Source = new Bitmap(ms);
            CapturePanel.IsVisible = true;
        }

        ComposeHint.Text =
            "The capture is shown for your reference only — v1 never sends it anywhere. "
            + "Type what you want recorded.";
        Show(Step.Compose);
    }

    private async void OnChooseClipboard(object? sender, RoutedEventArgs e)
    {
        CapturePanel.IsVisible = false;

        // Avalonia 11.3 routes clipboard reads through an IAsyncDataTransfer; the older
        // IClipboard.GetTextAsync() is obsolete.
        string? text = null;
        if (Clipboard is not null)
        {
            var data = await Clipboard.TryGetDataAsync();
            if (data is not null)
                text = await data.TryGetTextAsync();
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            StatusText.Text = "Clipboard holds no text.";
            return;
        }

        BodyBox.Text = text.Trim();
        ComposeHint.Text = "Loaded from the clipboard — edit it or press Ctrl+Enter to accept.";
        Show(Step.Compose);
    }

    private void OnChooseTyped(object? sender, RoutedEventArgs e)
    {
        CapturePanel.IsVisible = false;
        ComposeHint.Text = "";
        Show(Step.Compose);
    }

    // ---- keyboard ----

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
            return;
        }

        if (_step == Step.Compose)
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                Save();
                e.Handled = true;
            }
            return;
        }

        // Digit shortcuts on the chooser steps.
        var choice = e.Key switch
        {
            Key.D1 or Key.NumPad1 => 1,
            Key.D2 or Key.NumPad2 => 2,
            Key.D3 or Key.NumPad3 => 3,
            _ => 0
        };

        if (choice == 0)
            return;

        e.Handled = true;

        switch (_step)
        {
            case Step.Action when choice == 1:
                Show(Step.Target);
                break;
            case Step.Target when choice == 1:
                OnChooseDaily(this, new RoutedEventArgs());
                break;
            case Step.Target when choice == 2:
                OnChooseIndependent(this, new RoutedEventArgs());
                break;
            case Step.Source when choice == 1 && ScreenSourceButton.IsEnabled:
                OnChooseScreen(this, new RoutedEventArgs());
                break;
            case Step.Source when choice == 2:
                OnChooseClipboard(this, new RoutedEventArgs());
                break;
            case Step.Source when choice == 3:
                OnChooseTyped(this, new RoutedEventArgs());
                break;
        }
    }

    // ---- write ----

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();

    private void OnSave(object? sender, RoutedEventArgs e) => Save();

    private void Save()
    {
        var body = BodyBox.Text;

        if (string.IsNullOrWhiteSpace(body))
        {
            StatusText.Text = "Nothing to save yet.";
            BodyBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(_settings.VaultRoot) || !Directory.Exists(_settings.VaultRoot))
        {
            StatusText.Text = "Vault path is not set — open Settings from the tray icon.";
            return;
        }

        try
        {
            var result = _target == NoteTarget.DailyNote
                ? _writer.AppendToDailyNote(body)
                : _writer.CreateIndependentNote(NoteNameBox.Text ?? "", body);

            StatusText.Text = $"Written to {Path.GetFileName(result.Path)}";
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Obsidian or OneDrive holding the file is the realistic failure here; the writer
            // already retries, so surfacing it means it genuinely could not be written.
            StatusText.Text = $"Could not write: {ex.Message}";
        }
    }
}
