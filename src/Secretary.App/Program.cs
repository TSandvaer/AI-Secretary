using Avalonia;
using Avalonia.Controls;

namespace Secretary.App;

internal static class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static int Main(string[] args)
    {
        // Headless diagnostics: --selftest exercises the platform layer (monitors, hotkey
        // availability, framebuffer capture) and exits, without creating any window.
        if (args.Contains("--selftest", StringComparer.OrdinalIgnoreCase)
            || args.Contains("--selftest-extract", StringComparer.OrdinalIgnoreCase))
            return SelfTest.Run(args);

        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
            return 0;
        }
        catch (Exception ex)
        {
            // This app is built as WinExe so the tray process never flashes a console. That also
            // means an exception during startup has nowhere to go: the process simply vanishes and
            // double-clicking the exe appears to do nothing at all. Persist it instead.
            CrashLog.Write(ex);
            return 1;
        }
    }

    /// <summary>
    /// <see cref="ShutdownMode.OnExplicitShutdown"/> is load-bearing: this app owns no main
    /// window, and under the default OnLastWindowClose the process would exit the moment the
    /// secretary modal is dismissed. The tray icon is the app's lifetime.
    /// </summary>
    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
