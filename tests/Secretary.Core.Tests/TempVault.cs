using Secretary.Core;

namespace Secretary.Core.Tests;

/// <summary>
/// A throwaway vault directory under the OS temp path, deleted on dispose.
/// Tests never touch a real Obsidian vault.
/// </summary>
public sealed class TempVault : IDisposable
{
    public TempVault()
    {
        Root = Path.Combine(Path.GetTempPath(), "secretary-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public SecretarySettings Settings(Action<SecretarySettings>? configure = null)
    {
        var s = new SecretarySettings { VaultRoot = Root };
        configure?.Invoke(s);
        return s;
    }

    /// <summary>Reads a vault-relative file; returns null when absent.</summary>
    public string? Read(string relativePath)
    {
        var full = Path.Combine(Root, relativePath);
        return File.Exists(full) ? File.ReadAllText(full) : null;
    }

    /// <summary>Seeds a vault-relative file, creating parent directories.</summary>
    public void Write(string relativePath, string content)
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // A scanner still holding a handle must not fail the test run.
        }
    }
}
