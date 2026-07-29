using Secretary.Core;

namespace Secretary.App.Platform;

/// <summary>Registers a system-wide hotkey and raises <see cref="Pressed"/> when it fires.</summary>
public interface IHotkeyService : IDisposable
{
    /// <summary>
    /// Registers <paramref name="spec"/>, replacing any previous registration.
    /// Returns false when the chord is already owned by another process — the common case
    /// being a hotkey another tray app grabbed first.
    /// </summary>
    bool Register(HotkeySpec spec);

    void Unregister();

    /// <summary>Raised on the UI thread when the hotkey fires.</summary>
    event EventHandler? Pressed;
}

/// <summary>Reports where windows and monitors are, in physical pixels.</summary>
public interface IScreenInfoProvider
{
    /// <summary>
    /// Bounds of the window that currently has focus. Must be sampled on the hotkey handler,
    /// before the secretary modal is shown — once the modal opens it *is* the foreground window.
    /// </summary>
    PixelRect GetForegroundWindowRect();

    /// <summary>All monitors, in virtual-desktop coordinates.</summary>
    IReadOnlyList<PixelRect> GetScreens();
}

/// <summary>Grabs the pixels of one monitor.</summary>
public interface IScreenCapture
{
    /// <summary>
    /// Captures <paramref name="screen"/> and returns PNG bytes.
    /// </summary>
    /// <remarks>
    /// In v1 the result never leaves the machine — it is shown in the modal and discarded.
    /// <see cref="SecretarySettings.SendCapturesToApi"/> gates transmission and ships off.
    /// </remarks>
    byte[] CapturePng(PixelRect screen);
}
