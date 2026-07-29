using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Secretary.Core;

namespace Secretary.App.Platform;

/// <summary>
/// Global hotkey via a message-only window on its own pump thread.
/// </summary>
/// <remarks>
/// <para>Why a hand-rolled window rather than hooking Avalonia's: <c>RegisterHotKey</c> delivers
/// <c>WM_HOTKEY</c> to a specific HWND, and Avalonia 11.3 exposes no supported way to intercept
/// a window's WndProc (<c>Win32Properties</c> does not exist in this version — verified by
/// reflection). A message-only window we own is version-independent and has no UI side effects.</para>
/// <para>The pump runs on a dedicated thread so hotkey delivery is unaffected by whatever the
/// UI thread is doing. <see cref="Pressed"/> is marshalled back via the <c>post</c> callback
/// supplied at construction.</para>
/// </remarks>
[SupportedOSPlatform("windows")]
public sealed class WindowsHotkeyService : IHotkeyService
{
    private const int HotkeyId = 1;
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(3);

    private readonly Action<Action> _post;
    private readonly ManualResetEventSlim _windowReady = new(false);
    private readonly ManualResetEventSlim _operationDone = new(false);
    private readonly object _sync = new();

    // Rooted for the lifetime of the service: the CLR does not keep a delegate alive just
    // because unmanaged code holds a pointer to it, and a collected WndProc crashes the pump.
    private readonly NativeMethods.WndProc _wndProcDelegate;

    private readonly Thread _pumpThread;
    private readonly string _className = "SecretaryHotkeyWindow_" + Guid.NewGuid().ToString("N");

    private IntPtr _hwnd;
    private HotkeySpec _pendingSpec;
    private bool _pendingResult;
    private bool _registered;
    private volatile bool _disposed;

    public WindowsHotkeyService(Action<Action> post)
    {
        _post = post ?? throw new ArgumentNullException(nameof(post));
        _wndProcDelegate = WndProc;

        _pumpThread = new Thread(PumpThreadMain)
        {
            IsBackground = true,
            Name = "Secretary hotkey pump"
        };
        _pumpThread.SetApartmentState(ApartmentState.STA);
        _pumpThread.Start();

        if (!_windowReady.Wait(OperationTimeout))
            throw new InvalidOperationException("Timed out creating the hotkey message window.");
    }

    public event EventHandler? Pressed;

    /// <summary>True once a chord has been successfully registered.</summary>
    public bool IsRegistered => _registered;

    public bool Register(HotkeySpec spec)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!spec.IsValid)
            return false;

        lock (_sync)
        {
            _pendingSpec = spec;
            _operationDone.Reset();

            if (!NativeMethods.PostMessage(_hwnd, NativeMethods.WM_APP_REGISTER, IntPtr.Zero, IntPtr.Zero))
                return false;

            if (!_operationDone.Wait(OperationTimeout))
                return false;

            _registered = _pendingResult;
            return _pendingResult;
        }
    }

    public void Unregister()
    {
        if (_disposed || _hwnd == IntPtr.Zero)
            return;

        lock (_sync)
        {
            _operationDone.Reset();
            if (NativeMethods.PostMessage(_hwnd, NativeMethods.WM_APP_UNREGISTER, IntPtr.Zero, IntPtr.Zero))
                _operationDone.Wait(OperationTimeout);

            _registered = false;
        }
    }

    private void PumpThreadMain()
    {
        var hInstance = NativeMethods.GetModuleHandle(null);

        var wndClass = new NativeMethods.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEX>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = hInstance,
            lpszClassName = _className
        };

        if (NativeMethods.RegisterClassEx(ref wndClass) == 0)
        {
            _windowReady.Set();
            return;
        }

        _hwnd = NativeMethods.CreateWindowEx(
            0, _className, null, 0, 0, 0, 0, 0,
            NativeMethods.HWND_MESSAGE, IntPtr.Zero, hInstance, IntPtr.Zero);

        _windowReady.Set();

        if (_hwnd == IntPtr.Zero)
            return;

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case NativeMethods.WM_HOTKEY when wParam.ToInt32() == HotkeyId:
                // Hand off to the UI thread; never do work on the pump thread.
                var handler = Pressed;
                if (handler is not null)
                    _post(() => handler(this, EventArgs.Empty));
                return IntPtr.Zero;

            case NativeMethods.WM_APP_REGISTER:
                NativeMethods.UnregisterHotKey(hWnd, HotkeyId);
                _pendingResult = NativeMethods.RegisterHotKey(
                    hWnd, HotkeyId, (uint)_pendingSpec.Modifiers, _pendingSpec.VirtualKey);
                _operationDone.Set();
                return IntPtr.Zero;

            case NativeMethods.WM_APP_UNREGISTER:
                NativeMethods.UnregisterHotKey(hWnd, HotkeyId);
                _operationDone.Set();
                return IntPtr.Zero;

            case NativeMethods.WM_DESTROY:
                NativeMethods.UnregisterHotKey(hWnd, HotkeyId);
                NativeMethods.PostQuitMessage(0);
                return IntPtr.Zero;
        }

        return NativeMethods.DefWindowProc(hWnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.PostMessage(_hwnd, NativeMethods.WM_DESTROY, IntPtr.Zero, IntPtr.Zero);
            _pumpThread.Join(OperationTimeout);
            _hwnd = IntPtr.Zero;
        }

        _windowReady.Dispose();
        _operationDone.Dispose();
    }
}
