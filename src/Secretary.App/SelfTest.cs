using System.Diagnostics;
using System.Globalization;
using Secretary.App.Platform;
using Secretary.Core;

namespace Secretary.App;

/// <summary>
/// Headless smoke test of the platform layer, run with <c>Secretary.App.exe --selftest</c>.
/// </summary>
/// <remarks>
/// <para>Exists because the interesting failure modes of this app — a hotkey chord already owned
/// by another process, monitors reported at scaled rather than native resolution, Defender
/// blocking the framebuffer grab — are all runtime behaviours that a compile and a unit test
/// cannot see. Without this you can only find them by launching the GUI and trying it by hand.</para>
/// <para>It creates no window, registers the hotkey only long enough to prove the chord is
/// available, and writes captures nowhere: the PNG is encoded in memory and the byte count
/// reported. Exit code 0 means every check passed.</para>
/// </remarks>
public static class SelfTest
{
    private const int ATTACH_PARENT_PROCESS = -1;

    /// <summary>
    /// The app is built as <c>WinExe</c> so the tray process never flashes a console window.
    /// That also means it starts with no console at all, and <see cref="Console"/> output is
    /// discarded — so for a self-test run we borrow the console of whatever launched us.
    /// </summary>
    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool AttachConsole(int dwProcessId);

    public static int Run(string[] args)
    {
        if (OperatingSystem.IsWindows())
            AttachConsole(ATTACH_PARENT_PROCESS);

        // Extraction is slow, needs the Claude Code CLI, and sends a capture off the machine, so
        // it is a separate opt-in diagnostic rather than part of the routine health check.
        if (args.Contains("--selftest-extract", StringComparer.OrdinalIgnoreCase))
            return RunExtractionProbe();

        var failures = 0;
        var verbose = args.Contains("--verbose", StringComparer.OrdinalIgnoreCase);

        Console.WriteLine("Secretary self-test");
        Console.WriteLine("===================");
        Console.WriteLine($"OS              : {Environment.OSVersion}");
        Console.WriteLine($"Process         : {(Environment.Is64BitProcess ? "x64" : "x86")}");
        Console.WriteLine($"Culture         : {CultureInfo.CurrentCulture.Name} " +
                          $"(paths use InvariantCulture regardless)");
        Console.WriteLine();

        failures += CheckDailyPath();
        failures += CheckSettings();

        if (OperatingSystem.IsWindows())
        {
            failures += CheckScreens(verbose);
            failures += CheckHotkey();
            failures += CheckCapture();
        }
        else
        {
            Console.WriteLine("SKIP  platform checks — not running on Windows");
        }

        Console.WriteLine();
        Console.WriteLine(failures == 0 ? "SELFTEST PASS" : $"SELFTEST FAIL ({failures} check(s))");
        return failures == 0 ? 0 : 1;
    }

    private static int CheckDailyPath()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var relative = VaultPaths.DailyNoteRelativePath(today);
        var englishMonth = today.ToString("MMMM", CultureInfo.InvariantCulture);

        var ok = relative.Contains(englishMonth, StringComparison.Ordinal);
        Report(ok, "daily-note path", relative);
        return ok ? 0 : 1;
    }

    private static int CheckSettings()
    {
        var store = new SettingsStore();
        var settings = store.Load();
        var vaultOk = !string.IsNullOrWhiteSpace(settings.VaultRoot) && Directory.Exists(settings.VaultRoot);

        Console.WriteLine($"{(vaultOk ? "PASS" : "WARN")}  settings          : {store.Path}");
        Console.WriteLine($"      vault root        : " +
            (string.IsNullOrWhiteSpace(settings.VaultRoot) ? "(not configured yet)" : settings.VaultRoot));
        Console.WriteLine($"      hotkey            : {settings.Hotkey}");
        Console.WriteLine($"      send captures     : {settings.SendCapturesToApi} (must be False in v1)");

        // An unconfigured vault is expected before first run, so it warns rather than fails.
        // A capture-transmission flag that is somehow on is a real failure.
        return settings.SendCapturesToApi ? 1 : 0;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int CheckScreens(bool verbose)
    {
        var provider = new WindowsScreenInfoProvider();
        var screens = provider.GetScreens();
        var foreground = provider.GetForegroundWindowRect();
        var index = ScreenSelector.IndexOfScreenFor(foreground, screens);

        var ok = screens.Count > 0;
        Report(ok, "monitors", $"{screens.Count} detected");

        if (verbose || ok)
        {
            for (var i = 0; i < screens.Count; i++)
            {
                var s = screens[i];
                Console.WriteLine($"      screen {i}          : {s.Width}x{s.Height} at ({s.X},{s.Y})");
            }
        }

        Console.WriteLine($"      foreground window : {foreground.Width}x{foreground.Height} " +
                          $"at ({foreground.X},{foreground.Y}) -> screen {index}");
        return ok ? 0 : 1;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int CheckHotkey()
    {
        var settings = new SettingsStore().Load();
        var spec = HotkeySpec.TryParse(settings.Hotkey, out var parsed) ? parsed : HotkeySpec.Default;

        try
        {
            using var service = new WindowsHotkeyService(action => action());
            var registered = service.Register(spec);
            service.Unregister();

            Report(registered, "hotkey", registered
                ? $"{spec.Display} is available and was registered"
                : $"{spec.Display} is ALREADY OWNED by another process — pick another in Settings");

            return registered ? 0 : 1;
        }
        catch (InvalidOperationException ex)
        {
            Report(false, "hotkey", ex.Message);
            return 1;
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static int CheckCapture()
    {
        var provider = new WindowsScreenInfoProvider();
        var screens = provider.GetScreens();
        if (screens.Count == 0)
        {
            Report(false, "capture", "no monitors to capture");
            return 1;
        }

        // Honour the configured scope so this check reflects what the app would actually grab,
        // rather than always reporting a full-screen capture.
        var settings = new SettingsStore().Load();
        var index = ScreenSelector.IndexOfScreenFor(provider.GetForegroundWindowRect(), screens);
        var screen = screens[index >= 0 ? index : 0];

        var target = settings.CaptureScope == CaptureScope.ForegroundWindow
            ? ScreenSelector.ClampTo(provider.GetForegroundWindowRect(), screen)
            : screen;

        var sw = Stopwatch.StartNew();

        try
        {
            var png = new WindowsScreenCapture().CapturePng(target);
            sw.Stop();

            var ok = png.Length > 0;

            // 2576 px is the long-edge limit vision models downscale to; anything past it loses
            // resolution before a model ever sees it, which is what makes small text unreadable.
            const int visionLongEdgeCap = 2576;
            var longEdge = Math.Max(target.Width, target.Height);
            var fits = longEdge <= visionLongEdgeCap;

            Report(ok, "capture", ok
                ? $"scope={settings.CaptureScope}, {target.Width}x{target.Height} -> " +
                  $"{png.Length / 1024:N0} KB PNG in {sw.ElapsedMilliseconds} ms " +
                  "(held in memory, never written or transmitted)"
                : "produced no bytes");

            Console.WriteLine($"      vision downscale  : long edge {longEdge}px vs {visionLongEdgeCap}px cap — " +
                (fits ? "fits, no resolution lost"
                      : $"WOULD BE DOWNSCALED to ~{visionLongEdgeCap}px ({100 - (visionLongEdgeCap * 100 / longEdge)}% linear loss)"));

            return ok ? 0 : 1;
        }
        catch (Exception ex)
        {
            // A Defender block surfaces here rather than as a silent black image.
            Report(false, "capture", $"{ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// End-to-end probe of chip extraction: captures a screen, invokes the Claude Code CLI, and
    /// prints the exact command, the raw response and the parsed chips.
    /// </summary>
    /// <remarks>
    /// Exists because the CLI invocation is the one part of this app that cannot be verified by a
    /// unit test or a compile — the flags, the working-directory rules for file reads, and the
    /// shape of the response are all things you can only learn by running it. Printing the raw
    /// stdout/stderr means a wrong flag is a five-second diagnosis instead of a guess.
    ///
    /// This sends a capture off the machine, so it refuses to run unless the user has opted in.
    /// </remarks>
    private static int RunExtractionProbe()
    {
        Console.WriteLine("Secretary extraction probe");
        Console.WriteLine("==========================");

        var settings = new SettingsStore().Load();

        if (!settings.SendCapturesToApi)
        {
            Console.WriteLine("REFUSED  AI suggestions are switched off.");
            Console.WriteLine("         Enable \"Let a model read my captures\" in Settings first.");
            Console.WriteLine("         This probe transmits a screenshot, so it will not run without that.");
            return 1;
        }

        if (!OperatingSystem.IsWindows())
        {
            Console.WriteLine("SKIP     capture is Windows-only");
            return 0;
        }

        var extractor = new ClaudeCodeDetailExtractor(settings);

        var cli = extractor.ResolveCliPath();
        Console.WriteLine($"cli              : {cli ?? "NOT FOUND"}");
        Console.WriteLine($"args template    : {(string.IsNullOrWhiteSpace(settings.ClaudeCliArguments) ? SecretarySettings.DefaultClaudeCliArguments : settings.ClaudeCliArguments)}");
        Console.WriteLine($"timeout          : {settings.ExtractionTimeoutSeconds}s");
        Console.WriteLine($"capture scope    : {settings.CaptureScope}");
        Console.WriteLine();

        if (cli is null)
            return 1;

        var png = CaptureForProbe(settings);
        if (png.Length == 0)
        {
            Console.WriteLine("FAIL     could not capture anything to send");
            return 1;
        }

        Console.WriteLine($"captured         : {png.Length / 1024:N0} KB — sending now, this takes a while…");
        Console.WriteLine();

        var stopwatch = Stopwatch.StartNew();
        var chips = extractor.ExtractAsync(png, CancellationToken.None).GetAwaiter().GetResult();
        stopwatch.Stop();

        Console.WriteLine($"elapsed          : {stopwatch.Elapsed.TotalSeconds:F1}s");
        Console.WriteLine($"chips parsed     : {chips.Count}");
        foreach (var chip in chips)
            Console.WriteLine($"   [{chip.Label}] -> {chip.Text}");

        Console.WriteLine();
        Console.WriteLine("--- raw diagnostics ---");
        Console.WriteLine(extractor.LastDiagnostics);

        var ok = chips.Count > 0;
        Console.WriteLine();
        Console.WriteLine(ok
            ? "EXTRACTION PASS"
            : "EXTRACTION FAIL — see the raw diagnostics above for the CLI's own output");
        return ok ? 0 : 1;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static byte[] CaptureForProbe(SecretarySettings settings)
    {
        var provider = new WindowsScreenInfoProvider();
        var screens = provider.GetScreens();
        if (screens.Count == 0)
            return [];

        var index = ScreenSelector.IndexOfScreenFor(provider.GetForegroundWindowRect(), screens);
        var screen = screens[index >= 0 ? index : 0];

        var region = settings.CaptureScope == CaptureScope.ForegroundWindow
            ? ScreenSelector.ClampTo(provider.GetForegroundWindowRect(), screen)
            : screen;

        return new WindowsScreenCapture().CapturePng(region);
    }

    private static void Report(bool ok, string label, string detail) =>
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {label,-18}: {detail}");
}
