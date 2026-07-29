using System.Globalization;
using System.Text;

namespace Secretary.App;

/// <summary>
/// Last-resort crash reporting for a windowless process.
/// </summary>
/// <remarks>
/// A <c>WinExe</c> has no console, so an unhandled exception before the tray icon exists makes
/// the process disappear with no feedback whatsoever — double-clicking the executable simply
/// does nothing. This writes the exception somewhere findable and, on Windows, puts a message
/// box on screen so the failure is not silent.
/// </remarks>
public static class CrashLog
{
    /// <summary><c>%APPDATA%\Secretary\crash.log</c>.</summary>
    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Secretary",
        "crash.log");

    public static void Write(Exception ex)
    {
        var report = Describe(ex);

        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            File.AppendAllText(Path, report, Encoding.UTF8);
        }
        catch (Exception)
        {
            // If even logging fails there is nothing useful left to do; still try the dialog.
        }

        ShowDialog(report);
    }

    private static string Describe(Exception ex)
    {
        var sb = new StringBuilder();
        sb.AppendLine("================================================================");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Secretary crash — {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"OS       : {Environment.OSVersion}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Runtime  : {Environment.Version}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Exe      : {Environment.ProcessPath}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Culture  : {CultureInfo.CurrentCulture.Name}");
        sb.AppendLine();

        // Walk the whole chain — Avalonia wraps startup failures, so the inner exception is
        // almost always the one that names the real problem.
        var depth = 0;
        for (var current = ex; current is not null; current = current.InnerException, depth++)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"--- {(depth == 0 ? "Exception" : $"Inner exception {depth}")}: {current.GetType().FullName}");
            sb.AppendLine(current.Message);
            if (!string.IsNullOrWhiteSpace(current.StackTrace))
                sb.AppendLine(current.StackTrace);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void ShowDialog(string report)
    {
        if (!OperatingSystem.IsWindows())
            return;

        try
        {
            // Trimmed so the dialog stays readable; the full report is in the log file.
            var lines = report.Split(Environment.NewLine);
            var summary = string.Join(Environment.NewLine, lines.Take(20));

            NativeMessageBox.Show(
                $"Secretary failed to start.{Environment.NewLine}{Environment.NewLine}" +
                $"{summary}{Environment.NewLine}{Environment.NewLine}Full details: {Path}",
                "Secretary — startup failure");
        }
        catch (Exception)
        {
            // A failed dialog must not mask the original crash.
        }
    }
}

/// <summary>Minimal MessageBox P/Invoke — avoids taking a WinForms dependency for one dialog.</summary>
internal static class NativeMessageBox
{
    private const uint MB_OK = 0x0;
    private const uint MB_ICONERROR = 0x10;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void Show(string text, string caption) =>
        MessageBoxW(IntPtr.Zero, text, caption, MB_OK | MB_ICONERROR);
}
