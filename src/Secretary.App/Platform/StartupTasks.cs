using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Secretary.App.Platform;

/// <summary>
/// Small OS integrations: launch-at-login and reporting whether Windows clipboard history is on.
/// </summary>
/// <remarks>
/// Registry writes are confined to <c>HKEY_CURRENT_USER</c> — no elevation, no machine-wide
/// state, and nothing an ordinary user account cannot undo from Task Manager's Startup tab.
/// </remarks>
public static class StartupTasks
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Secretary";

    /// <summary>Adds or removes the HKCU Run entry pointing at this executable.</summary>
    public static void ApplyRunAtStartup(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
            return;

        ApplyRunAtStartupWindows(enabled);
    }

    [SupportedOSPlatform("windows")]
    private static void ApplyRunAtStartupWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
            if (key is null)
                return;

            if (!enabled)
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
                return;
            }

            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
                key.SetValue(RunValueName, $"\"{exe}\"");
        }
        catch (UnauthorizedAccessException)
        {
            // Policy can lock the Run key on a managed machine. Not fatal — the app still runs,
            // the user just has to start it themselves.
        }
    }

    /// <summary>True when this executable is currently registered to launch at login.</summary>
    public static bool IsRunAtStartupEnabled()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        return IsRunAtStartupEnabledWindows();
    }

    [SupportedOSPlatform("windows")]
    private static bool IsRunAtStartupEnabledWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is not null;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Human-readable state of Windows clipboard history, for the settings screen.
    /// </summary>
    /// <remarks>
    /// History is off on a stock Windows install, so the feature must detect and explain rather
    /// than silently show an empty list. Enabling it also means Windows retains the last 25
    /// copied items — worth saying out loud on a machine that handles customer data.
    /// </remarks>
    public static string DescribeClipboardHistoryState()
    {
        if (!OperatingSystem.IsWindows())
            return "Clipboard history is a Windows feature.";

        return DescribeClipboardHistoryStateWindows();
    }

    [SupportedOSPlatform("windows")]
    private static string DescribeClipboardHistoryStateWindows()
    {
        try
        {
            using var policy = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Policies\Microsoft\Windows\System");
            if (policy?.GetValue("AllowClipboardHistory") is int allowed && allowed == 0)
                return "Clipboard history is disabled by IT policy on this machine.";

            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Clipboard");
            var enabled = key?.GetValue("EnableClipboardHistory") as int?;

            return enabled == 1
                ? "Clipboard history is on. Windows retains your last 25 copied items."
                : "Clipboard history is currently off. Press Win+V once and choose "
                  + "\"Turn on\" to enable it. Note that Windows will then retain your last "
                  + "25 copied items, which on this machine can include customer data.";
        }
        catch (UnauthorizedAccessException)
        {
            return "Could not read the clipboard history setting.";
        }
    }

    /// <summary>Opens a path in the OS file manager (used to reveal a written note).</summary>
    public static void RevealInFileManager(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", $"-R \"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Revealing a file is a convenience; never let it take the app down.
        }
    }
}
