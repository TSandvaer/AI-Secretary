using System.Diagnostics;
using System.Text;
using Secretary.Core;

namespace Secretary.App.Platform;

/// <summary>Turns a capture into one-click chips.</summary>
public interface IDetailExtractor
{
    /// <summary>
    /// Extracts candidate details from a capture. Returns an empty list on any failure — a
    /// timeout, a missing CLI, an unparseable response — because chips are a convenience and
    /// must never obstruct writing the note by hand.
    /// </summary>
    Task<IReadOnlyList<DetailChip>> ExtractAsync(byte[] capturePng, CancellationToken cancellationToken);

    /// <summary>Raw stdout/stderr of the last run, for the <c>--selftest-extract</c> diagnostic.</summary>
    string LastDiagnostics { get; }
}

/// <summary>
/// Extracts chips by shelling out to the Claude Code CLI.
/// </summary>
/// <remarks>
/// <para><b>Why the CLI and not the API.</b> This reuses the Claude Code subscription credential
/// that already exists on the machine, so the feature needs no API key, no card, and no second
/// commercial relationship. The cost is latency: Claude Code boots a full agent environment per
/// invocation. That is affordable here and nowhere else in this app — extraction runs *after* the
/// modal is already open and the user is already typing, so chips arriving several seconds late
/// are merely late, not blocking.</para>
///
/// <para><b>Working directory.</b> The capture is written into a temporary folder and the CLI is
/// launched with that folder as its working directory, with the image referenced by bare filename.
/// Claude Code gates file reads outside its working tree, and in print mode there is no way to
/// answer a permission prompt — so an absolute path to a temp file elsewhere would stall until the
/// timeout. Keeping the image inside the working directory avoids the question entirely.</para>
///
/// <para><b>This is the transmission path.</b> Invoking this sends the capture off the machine.
/// Callers must check <see cref="SecretarySettings.SendCapturesToApi"/> first; this class does not
/// check it, because a class that silently does nothing is harder to debug than one that is simply
/// not called.</para>
/// </remarks>
public sealed class ClaudeCodeDetailExtractor : IDetailExtractor
{
    private readonly SecretarySettings _settings;

    public ClaudeCodeDetailExtractor(SecretarySettings settings) =>
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));

    public string LastDiagnostics { get; private set; } = "(not run)";

    /// <summary>
    /// Locates the Claude Code executable: the configured override, then the per-user install
    /// location, then whatever is on PATH.
    /// </summary>
    public string? ResolveCliPath()
    {
        if (!string.IsNullOrWhiteSpace(_settings.ClaudeCliPath) && File.Exists(_settings.ClaudeCliPath))
            return _settings.ClaudeCliPath;

        var exeName = OperatingSystem.IsWindows() ? "claude.exe" : "claude";

        var userInstall = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "bin", exeName);

        if (File.Exists(userInstall))
            return userInstall;

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry is not worth failing over.
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<DetailChip>> ExtractAsync(
        byte[] capturePng, CancellationToken cancellationToken)
    {
        if (capturePng.Length == 0)
        {
            LastDiagnostics = "no capture bytes supplied";
            return [];
        }

        var cli = ResolveCliPath();
        if (cli is null)
        {
            LastDiagnostics = "claude CLI not found (checked settings override, ~/.local/bin, PATH)";
            return [];
        }

        var workDir = Path.Combine(Path.GetTempPath(), "secretary-extract-" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(workDir);

            const string imageName = "capture.png";
            await File.WriteAllBytesAsync(Path.Combine(workDir, imageName), capturePng, cancellationToken);

            var response = await RunCliAsync(cli, workDir, imageName, cancellationToken);
            return ChipExtraction.ParseResponse(response);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   or InvalidOperationException or OperationCanceledException)
        {
            LastDiagnostics = $"{ex.GetType().Name}: {ex.Message}";
            return [];
        }
        finally
        {
            // The capture must not outlive the call, whatever happened.
            TryDeleteDirectory(workDir);
        }
    }

    private async Task<string?> RunCliAsync(
        string cli, string workDir, string imageName, CancellationToken cancellationToken)
    {
        var prompt = ChipExtraction.BuildPrompt(imageName);

        var startInfo = new ProcessStartInfo
        {
            FileName = cli,
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        // Kept as a settings-driven template rather than hard-coded arguments: the exact flags the
        // CLI wants for a non-interactive, single-tool run are the most likely thing to need
        // adjusting, and changing a JSON string beats recompiling to find out.
        foreach (var arg in BuildArguments(prompt))
            startInfo.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = startInfo };

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

        if (!process.Start())
        {
            LastDiagnostics = "failed to start the claude CLI process";
            return null;
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        // Nothing is expected on stdin; closing it stops the CLI waiting on a pipe that never ends.
        process.StandardInput.Close();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _settings.ExtractionTimeoutSeconds)));

        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            LastDiagnostics =
                $"timed out after {_settings.ExtractionTimeoutSeconds}s\n" +
                $"--- partial stdout ---\n{stdout}\n--- stderr ---\n{stderr}";
            return null;
        }

        LastDiagnostics =
            $"exit code {process.ExitCode}\ncli: {cli}\nargs: {string.Join(' ', BuildArguments("<prompt>"))}\n" +
            $"--- stdout ---\n{stdout}\n--- stderr ---\n{stderr}";

        return process.ExitCode == 0 ? stdout.ToString() : null;
    }

    /// <summary>
    /// Builds the CLI argument list from the configured template, substituting the prompt.
    /// </summary>
    /// <remarks>
    /// Arguments are passed via <see cref="ProcessStartInfo.ArgumentList"/>, so each element is
    /// escaped by the runtime and a prompt containing quotes or newlines cannot break out into the
    /// command line.
    /// </remarks>
    private IEnumerable<string> BuildArguments(string prompt)
    {
        var template = string.IsNullOrWhiteSpace(_settings.ClaudeCliArguments)
            ? SecretarySettings.DefaultClaudeCliArguments
            : _settings.ClaudeCliArguments;

        foreach (var token in template.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            yield return token == "{prompt}" ? prompt : token;
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                                   or System.ComponentModel.Win32Exception)
        {
            // Already gone, or not ours to kill.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A scanner holding the file briefly is not worth surfacing; the temp folder is
            // reclaimed by the OS regardless.
        }
    }
}
