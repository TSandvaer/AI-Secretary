using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Secretary.App.Platform;
using Secretary.Core;

namespace Secretary.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private readonly SecretarySettings _settings;
    private readonly Action<SecretarySettings>? _onSaved;

    /// <summary>Parameterless ctor exists only for the XAML designer.</summary>
    public SettingsWindow() : this(new SettingsStore(), new SecretarySettings(), null) { }

    public SettingsWindow(SettingsStore store, SecretarySettings settings, Action<SecretarySettings>? onSaved)
    {
        _store = store;
        _settings = settings.Clone();
        _onSaved = onSaved;

        InitializeComponent();

        VaultRootBox.Text = _settings.VaultRoot;
        DailyFolderBox.Text = _settings.DailyNoteFolder;
        IndependentFolderBox.Text = _settings.IndependentNoteFolder;
        HotkeyBox.Text = _settings.Hotkey;
        EnableCaptureBox.IsChecked = _settings.EnableScreenCapture;
        ClipboardHistoryBox.IsChecked = _settings.UseClipboardHistory;
        RunAtStartupBox.IsChecked = _settings.RunAtStartup;
        CaptureScopeBox.SelectedIndex = _settings.CaptureScope == CaptureScope.ForegroundWindow ? 1 : 0;

        SendCapturesBox.IsChecked = _settings.SendCapturesToApi;
        ClaudeCliPathBox.Text = _settings.ClaudeCliPath;

        CaptureScopeBox.SelectionChanged += (_, _) => UpdateCaptureScopeHint();
        UpdateCaptureScopeHint();

        SendCapturesBox.IsCheckedChanged += (_, _) => UpdateTransmissionNotice();
        ClaudeCliPathBox.TextChanged += (_, _) => UpdateTransmissionNotice();
        UpdateTransmissionNotice();

        VaultRootBox.TextChanged += (_, _) => Revalidate();
        DailyFolderBox.TextChanged += (_, _) => Revalidate();
        HotkeyBox.TextChanged += (_, _) => Revalidate();

        ClipboardHistoryStatus.Text = StartupTasks.DescribeClipboardHistoryState();
        Revalidate();
    }

    // Do NOT hand-write InitializeComponent here. Avalonia's source generator emits
    // InitializeComponent(bool loadXaml = true, bool attachDevTools = true), and that generated
    // method is what assigns the x:Name fields. A hand-written parameterless overload compiles
    // cleanly, wins the call-site overload resolution, loads the XAML — and leaves every named
    // control null, producing a NullReferenceException on first use with no build warning.

    /// <summary>
    /// Explains the trade-off with the real numbers for this machine rather than in the abstract:
    /// a 5120×1440 ultrawide exceeds the 2576 px long-edge limit vision models downscale to, so a
    /// full-screen grab loses about half its linear resolution and small text stops being legible.
    /// </summary>
    private void UpdateCaptureScopeHint() =>
        CaptureScopeHint.Text = CaptureScopeBox.SelectedIndex == 1
            ? "Sharper and cheaper. On a wide monitor the focused window usually fits under the "
              + "2576px limit that vision models downscale to, so text stays readable."
            : "Captures everything on the monitor. On an ultrawide this gets downscaled hard "
              + "before a model sees it, which makes small text unreadable.";

    /// <summary>
    /// Keeps the warning honest in both directions.
    /// </summary>
    /// <remarks>
    /// The off state gets a reassurance; the on state gets an explicit statement that screen
    /// contents will be transmitted, including customer data if it happens to be on screen. A
    /// checkbox whose consequence is only described when it is off would be a misleading control.
    /// </remarks>
    private void UpdateTransmissionNotice()
    {
        var on = SendCapturesBox.IsChecked ?? false;

        CliPanel.IsVisible = on;

        TransmissionTitle.Text = on
            ? "Captures will be sent off this machine."
            : "Captures never leave this machine.";

        TransmissionBody.Text = on
            ? "When you pick \"detail from current screen\", the screenshot is sent to Claude so it "
              + "can suggest details. Whatever is on screen goes with it, including any customer "
              + "data. If this is a work machine, make sure that is covered by your employer's "
              + "agreement — it is a data-protection question, not just a setting."
            : "Screenshots are shown in the modal for reference and then discarded. Nothing is "
              + "transmitted anywhere.";

        if (!on)
            return;

        // Probe against the path currently typed in the box, not the saved one, so the status
        // reflects what the user is editing rather than what they last committed.
        var probe = _settings.Clone();
        probe.ClaudeCliPath = ClaudeCliPathBox.Text ?? "";

        var cli = new ClaudeCodeDetailExtractor(probe).ResolveCliPath();
        CliStatus.Text = cli is null
            ? "Claude Code not found — suggestions will be skipped. Set the path above."
            : $"Found: {cli}";
        CliStatus.Foreground = new SolidColorBrush(
            cli is null ? Color.Parse("#E5534B") : Color.Parse("#3FB950"));
    }

    private void Revalidate()
    {
        var root = VaultRootBox.Text ?? "";
        var rootOk = root.Length > 0 && Directory.Exists(root);
        VaultStatus.Text = root.Length == 0
            ? "Required — Secretary cannot write anywhere until this is set."
            : rootOk ? "Folder found." : "That folder does not exist.";
        VaultStatus.Foreground = new SolidColorBrush(
            rootOk ? Color.Parse("#3FB950") : Color.Parse("#E5534B"));

        DailyPreview.Text = rootOk
            ? "Today → " + VaultPaths.DailyNoteRelativePath(
                DateOnly.FromDateTime(DateTime.Now), DailyFolderBox.Text ?? "daily")
            : "";

        var hotkeyOk = HotkeySpec.TryParse(HotkeyBox.Text, out var spec);
        HotkeyStatus.Text = hotkeyOk
            ? $"Parsed as {spec.Display}"
            : "Not a valid shortcut — it needs at least one modifier plus a key.";
        HotkeyStatus.Foreground = new SolidColorBrush(
            hotkeyOk ? Color.Parse("#3FB950") : Color.Parse("#E5534B"));
    }

    private async void OnBrowseVault(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select your Obsidian vault root",
            AllowMultiple = false
        });

        var picked = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrEmpty(picked))
            VaultRootBox.Text = picked;
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (!HotkeySpec.TryParse(HotkeyBox.Text, out _))
        {
            SaveStatus.Text = "Fix the hotkey before saving.";
            return;
        }

        _settings.VaultRoot = (VaultRootBox.Text ?? "").Trim();
        _settings.DailyNoteFolder = (DailyFolderBox.Text ?? "daily").Trim();
        _settings.IndependentNoteFolder = (IndependentFolderBox.Text ?? "").Trim();
        _settings.Hotkey = (HotkeyBox.Text ?? "").Trim();
        _settings.EnableScreenCapture = EnableCaptureBox.IsChecked ?? true;
        _settings.CaptureScope = CaptureScopeBox.SelectedIndex == 1
            ? CaptureScope.ForegroundWindow
            : CaptureScope.Screen;
        _settings.SendCapturesToApi = SendCapturesBox.IsChecked ?? false;
        _settings.ClaudeCliPath = (ClaudeCliPathBox.Text ?? "").Trim();
        _settings.UseClipboardHistory = ClipboardHistoryBox.IsChecked ?? false;
        _settings.RunAtStartup = RunAtStartupBox.IsChecked ?? true;

        _store.Save(_settings);
        StartupTasks.ApplyRunAtStartup(_settings.RunAtStartup);
        _onSaved?.Invoke(_settings);

        SaveStatus.Text = "Saved.";
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
