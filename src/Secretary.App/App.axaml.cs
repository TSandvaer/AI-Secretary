using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using Secretary.App.Platform;
using Secretary.App.Views;
using Secretary.Core;

// Avalonia has its own PixelRect. Core's is the platform-independent one used by
// ScreenSelector, so it is aliased rather than renamed.
using ScreenRect = Secretary.Core.PixelRect;

namespace Secretary.App;

public partial class App : Application
{
    private readonly SettingsStore _store = new();

    private SecretarySettings _settings = new();
    private IHotkeyService? _hotkeys;
    private IScreenInfoProvider? _screenInfo;
    private IScreenCapture? _capture;
    private TrayIcon? _trayIcon;
    private SecretaryModal? _openModal;
    private SettingsWindow? _openSettings;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        try
        {
            _settings = _store.Load();

            // First run: the vault path is the one thing we cannot guess, so send the user
            // straight to Settings rather than failing silently on their first capture.
            var firstRun = string.IsNullOrWhiteSpace(_settings.VaultRoot);

            BuildTrayIcon();

            if (OperatingSystem.IsWindows())
            {
                _screenInfo = new WindowsScreenInfoProvider();
                _capture = new WindowsScreenCapture();
                SetUpHotkey();
            }

            desktop.ShutdownRequested += (_, _) => Teardown();

            if (firstRun)
                ShowSettings();
        }
        catch (Exception ex)
        {
            // Avalonia can swallow exceptions raised during framework initialisation, which
            // would leave the process alive but with no tray icon and no explanation — the
            // worst possible failure mode. Log and surface it instead.
            CrashLog.Write(ex);
            throw;
        }

        base.OnFrameworkInitializationCompleted();
    }

    // ---- tray ----

    private void BuildTrayIcon()
    {
        var menu = new NativeMenu();

        var addNote = new NativeMenuItem("Add a note…");
        addNote.Click += (_, _) => SafeShowModal();
        menu.Add(addNote);

        menu.Add(new NativeMenuItemSeparator());

        var settingsItem = new NativeMenuItem("Settings…");
        settingsItem.Click += (_, _) => SafeShowSettings();
        menu.Add(settingsItem);

        var quit = new NativeMenuItem("Quit Secretary");
        quit.Click += (_, _) =>
        {
            Teardown();
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown();
        };
        menu.Add(quit);

        _trayIcon = new TrayIcon
        {
            Icon = LoadTrayIcon(),
            ToolTipText = "Secretary",
            Menu = menu,
            IsVisible = true
        };

        _trayIcon.Clicked += (_, _) => SafeShowModal();

        TrayIcon.SetIcons(this, [_trayIcon]);
    }

    /// <summary>
    /// Loads the tray icon, returning null rather than throwing.
    /// </summary>
    /// <remarks>
    /// Catches everything deliberately. The asset URI, the resource being embedded, and the ICO
    /// itself being decodable are three separate things that can fail, each with a different
    /// exception type — and none of them is a good reason for the whole app to refuse to start.
    /// A tray icon with no image is still clickable.
    /// </remarks>
    private static WindowIcon? LoadTrayIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Secretary.App/Assets/tray.ico"));
            return new WindowIcon(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    // ---- hotkey ----

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void SetUpHotkey()
    {
        _hotkeys = new WindowsHotkeyService(action => Dispatcher.UIThread.Post(action));
        _hotkeys.Pressed += (_, _) => SafeShowModal();
        RegisterConfiguredHotkey();
    }

    private void RegisterConfiguredHotkey()
    {
        if (_hotkeys is null || _trayIcon is null)
            return;

        var spec = HotkeySpec.TryParse(_settings.Hotkey, out var parsed) ? parsed : HotkeySpec.Default;

        // A failed registration almost always means another process already owns the chord.
        _trayIcon.ToolTipText = _hotkeys.Register(spec)
            ? $"Secretary — {spec.Display}"
            : $"Secretary — {spec.Display} is unavailable, pick another in Settings";
    }

    // ---- windows ----

    /// <summary>
    /// Opens the capture modal on the monitor holding the window the user was working in.
    /// </summary>
    /// <remarks>
    /// Ordering is the subtlest part of this app: the foreground window is sampled and the screen
    /// captured <b>before</b> the modal is constructed. Once the modal exists it is itself the
    /// foreground window, so doing either afterwards would resolve to — and photograph — the modal.
    /// </remarks>
    /// <summary>
    /// Opens the modal, absorbing any failure.
    /// </summary>
    /// <remarks>
    /// This is the entry point for the hotkey and the tray menu, and it runs on the dispatcher —
    /// so an exception escaping it propagates out of the message loop and terminates the process.
    /// A tray app expected to sit running all day must never die because one note attempt failed;
    /// the user would just find it silently gone. Log, tell them, stay alive.
    /// </remarks>
    private void SafeShowModal()
    {
        try
        {
            ShowModal();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            _openModal = null;
        }
    }

    private void ShowModal()
    {
        if (_openModal is not null)
        {
            _openModal.Activate();
            return;
        }

        // Nothing can be written without a vault, so send the user where they can set one
        // rather than opening a modal whose Save button is guaranteed to fail.
        if (string.IsNullOrWhiteSpace(_settings.VaultRoot) || !Directory.Exists(_settings.VaultRoot))
        {
            ShowSettings();
            return;
        }

        var targetScreen = ResolveTargetScreen();

        // Capture region is resolved before the modal exists, for the same reason the screen is.
        var captureRegion = _settings.CaptureScope == CaptureScope.ForegroundWindow
            ? ScreenSelector.ClampTo(_screenInfo?.GetForegroundWindowRect() ?? default, targetScreen)
            : targetScreen;

        var capture = TryCapture(captureRegion);

        // Only constructed when the user has opted in — the extractor is the transmission path.
        var extractor = _settings.SendCapturesToApi
            ? new ClaudeCodeDetailExtractor(_settings)
            : null;

        var modal = new SecretaryModal(_settings, capture, extractor);
        _openModal = modal;
        modal.Closed += (_, _) => _openModal = null;

        PositionOn(modal, targetScreen);
        modal.Show();
        modal.Activate();
    }

    private ScreenRect ResolveTargetScreen()
    {
        if (_screenInfo is null)
            return default;

        var screens = _screenInfo.GetScreens();
        if (screens.Count == 0)
            return default;

        var index = ScreenSelector.IndexOfScreenFor(_screenInfo.GetForegroundWindowRect(), screens);
        return screens[index >= 0 ? index : 0];
    }

    private byte[]? TryCapture(ScreenRect screen)
    {
        if (!_settings.EnableScreenCapture || _capture is null || screen.Width <= 0)
            return null;

        try
        {
            return _capture.CapturePng(screen);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException or OutOfMemoryException)
        {
            // A capture failure must never stop the user typing a note by hand.
            return null;
        }
    }

    /// <summary>
    /// Centres <paramref name="window"/> on <paramref name="screen"/>.
    /// </summary>
    /// <remarks>
    /// Window Width/Height are DIPs while <see cref="Window.Position"/> is physical pixels, so the
    /// size is scaled by the target monitor's DPI factor before centring. Skip that and the modal
    /// drifts off-centre on any screen that isn't at 100%.
    /// </remarks>
    private void PositionOn(Window window, ScreenRect screen)
    {
        if (screen.Width <= 0 || screen.Height <= 0)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var scaling = window.Screens?.All
            .FirstOrDefault(s => s.Bounds.X == screen.X && s.Bounds.Y == screen.Y)?.Scaling ?? 1.0;

        var (x, y) = ScreenSelector.CenterOn(
            screen,
            (int)(window.Width * scaling),
            (int)(window.Height * scaling));

        window.Position = new PixelPoint(x, y);
    }

    /// <summary>Same reasoning as <see cref="SafeShowModal"/> — a tray click must not be fatal.</summary>
    private void SafeShowSettings()
    {
        try
        {
            ShowSettings();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex);
            _openSettings = null;
        }
    }

    private void ShowSettings()
    {
        if (_openSettings is not null)
        {
            _openSettings.Activate();
            return;
        }

        var window = new SettingsWindow(_store, _settings, saved =>
        {
            _settings = saved;
            RegisterConfiguredHotkey();
        });

        _openSettings = window;
        window.Closed += (_, _) => _openSettings = null;
        window.Show();
        window.Activate();
    }

    private void Teardown()
    {
        _hotkeys?.Dispose();
        _hotkeys = null;

        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
