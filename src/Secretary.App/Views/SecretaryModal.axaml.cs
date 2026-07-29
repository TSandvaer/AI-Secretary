using Avalonia;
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
    private readonly IDetailExtractor? _extractor;
    private readonly CancellationTokenSource _extractionCts = new();

    private NoteTarget _target = NoteTarget.DailyNote;
    private Step _step = Step.Action;

    /// <summary>
    /// Whether a vault is configured and actually present. Everything that touches the filesystem
    /// must check this first — an unconfigured vault is a normal state on first run, not an error.
    /// </summary>
    private bool HasUsableVault =>
        !string.IsNullOrWhiteSpace(_settings.VaultRoot) && Directory.Exists(_settings.VaultRoot);

    /// <summary>Parameterless ctor exists only for the XAML designer.</summary>
    public SecretaryModal() : this(new SecretarySettings(), null, null) { }

    public SecretaryModal(SecretarySettings settings, byte[]? capturePng, IDetailExtractor? extractor)
    {
        _settings = settings;
        _capturePng = capturePng;
        _extractor = extractor;
        _writer = new NoteWriter(settings);

        // An extraction in flight must not outlive the window it was going to populate.
        Closed += (_, _) => _extractionCts.Cancel();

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

        var willExtract = _settings.SendCapturesToApi && _extractor is not null;

        ComposeHint.Text = willExtract
            ? "Type what you want recorded. Suggestions from the screenshot will appear above "
              + "when they are ready — you do not need to wait for them."
            : "The capture is shown for your reference only and is not sent anywhere. "
              + "Turn on AI suggestions in Settings if you want it read for you.";

        Show(Step.Compose);

        // Deliberately not awaited: the user should be typing immediately, and chips are a
        // convenience that can land seconds later or never.
        if (willExtract)
            _ = StartExtractionAsync();
    }

    /// <summary>
    /// Runs extraction in the background and shows whatever chips come back.
    /// </summary>
    /// <remarks>
    /// Every failure path ends in "no chips shown" rather than an error: the modal's job is to
    /// capture a thought, and it must not surface plumbing problems to someone mid-sentence. The
    /// raw failure is available via <c>--selftest-extract</c>.
    /// </remarks>
    private async Task StartExtractionAsync()
    {
        if (_extractor is null || _capturePng is null)
            return;

        ChipsPanel.IsVisible = true;
        ChipsHeader.Text = "Reading the screenshot…";

        try
        {
            var chips = await _extractor.ExtractAsync(_capturePng, _extractionCts.Token);

            if (_extractionCts.IsCancellationRequested)
                return;

            if (chips.Count == 0)
            {
                ChipsPanel.IsVisible = false;
                return;
            }

            ChipsHeader.Text = "On screen now — click to insert:";
            ChipsList.ItemsSource = chips.Select(BuildChipButton).ToList();
        }
        catch (OperationCanceledException)
        {
            // The modal closed while extraction was in flight.
        }
        catch (Exception)
        {
            ChipsPanel.IsVisible = false;
        }
    }

    /// <summary>
    /// Builds a chip button. Clicking appends the chip's text to the body on its own line rather
    /// than replacing what has been typed — the user's own words are the point, the chip is
    /// supporting detail.
    /// </summary>
    private Button BuildChipButton(DetailChip chip)
    {
        var button = new Button
        {
            Content = "+ " + chip.Label,
            Margin = new Thickness(0, 0, 6, 6),
            Padding = new Thickness(10, 5),
            FontSize = 12
        };

        ToolTip.SetTip(button, chip.Text);

        button.Click += (_, _) =>
        {
            var existing = BodyBox.Text ?? "";
            BodyBox.Text = existing.Length == 0
                ? chip.Text
                : existing.TrimEnd() + "\n" + chip.Text;

            button.IsEnabled = false;   // inserted once; clicking again would duplicate it
            BodyBox.Focus();
            BodyBox.CaretIndex = BodyBox.Text.Length;
        };

        return button;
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
