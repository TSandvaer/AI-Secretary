using Secretary.Core;

namespace Secretary.Core.Tests;

public class SettingsTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "secretary-tests", Guid.NewGuid().ToString("N"));

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    [Fact]
    public void Round_trips_every_field()
    {
        var store = new SettingsStore(SettingsPath);
        var original = new SecretarySettings
        {
            // A path with spaces and a cloud-sync-shaped folder name, which is the realistic
            // case; deliberately not anyone's actual vault path.
            VaultRoot = @"C:\Users\example\OneDrive - Contoso\Documents\My Vault\Notes",
            DailyNoteFolder = "daily",
            IndependentNoteFolder = "Documentation notes",
            Hotkey = "Ctrl+Shift+Space",
            TimestampSeparator = "·",
            UseClipboardHistory = true,
            EnableScreenCapture = false,
            SendCapturesToApi = true,
            RunAtStartup = false
        };

        store.Save(original);
        var loaded = store.Load();

        Assert.Equal(original.VaultRoot, loaded.VaultRoot);
        Assert.Equal(original.DailyNoteFolder, loaded.DailyNoteFolder);
        Assert.Equal(original.IndependentNoteFolder, loaded.IndependentNoteFolder);
        Assert.Equal(original.Hotkey, loaded.Hotkey);
        Assert.Equal(original.TimestampSeparator, loaded.TimestampSeparator);
        Assert.True(loaded.UseClipboardHistory);
        Assert.False(loaded.EnableScreenCapture);
        Assert.True(loaded.SendCapturesToApi);
        Assert.False(loaded.RunAtStartup);
    }

    [Fact]
    public void A_rebound_hotkey_survives_a_restart()
    {
        new SettingsStore(SettingsPath).Save(new SecretarySettings { Hotkey = "Ctrl+Alt+J" });

        Assert.Equal("Ctrl+Alt+J", new SettingsStore(SettingsPath).Load().Hotkey);
    }

    [Fact]
    public void Returns_defaults_when_the_file_does_not_exist()
    {
        var loaded = new SettingsStore(SettingsPath).Load();

        Assert.Equal("daily", loaded.DailyNoteFolder);
        Assert.Equal("Ctrl+Alt+N", loaded.Hotkey);
        Assert.Equal("—", loaded.TimestampSeparator);
        Assert.True(loaded.RunAtStartup);
    }

    /// <summary>v1 must never transmit a capture; the shipped default is the guarantee.</summary>
    [Fact]
    public void Defaults_keep_capture_local_and_clipboard_history_off()
    {
        var defaults = new SecretarySettings();

        Assert.False(defaults.SendCapturesToApi);
        Assert.False(defaults.UseClipboardHistory);
        Assert.True(defaults.EnableScreenCapture);
    }

    /// <summary>
    /// Window-scoped capture is the default because the only display on this machine is a
    /// 5120×1440 ultrawide, and vision models downscale anything past 2576 px on the long edge.
    /// A whole-screen grab loses about half its linear resolution; a focused window does not.
    /// </summary>
    [Fact]
    public void Defaults_capture_the_focused_window_rather_than_the_whole_screen()
    {
        Assert.Equal(CaptureScope.ForegroundWindow, new SecretarySettings().CaptureScope);
    }

    [Theory]
    [InlineData(CaptureScope.Screen)]
    [InlineData(CaptureScope.ForegroundWindow)]
    public void Capture_scope_survives_a_round_trip(CaptureScope scope)
    {
        var store = new SettingsStore(SettingsPath);
        store.Save(new SecretarySettings { CaptureScope = scope });

        Assert.Equal(scope, store.Load().CaptureScope);
    }

    [Fact]
    public void A_corrupt_file_yields_defaults_instead_of_blocking_startup()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(SettingsPath, "{ this is not json");

        var loaded = new SettingsStore(SettingsPath).Load();

        Assert.Equal("Ctrl+Alt+N", loaded.Hotkey);
    }

    [Fact]
    public void Save_creates_missing_parent_directories()
    {
        var nested = Path.Combine(_dir, "a", "b", "settings.json");

        new SettingsStore(nested).Save(new SecretarySettings());

        Assert.True(File.Exists(nested));
    }

    [Fact]
    public void Default_path_sits_under_the_roaming_application_data_folder()
    {
        var expected = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Secretary", "settings.json");

        Assert.Equal(expected, SettingsStore.DefaultPath);
    }

    [Fact]
    public void Clone_is_independent_of_the_original()
    {
        var original = new SecretarySettings { Hotkey = "Ctrl+Alt+N" };

        var clone = original.Clone();
        clone.Hotkey = "Ctrl+Alt+M";

        Assert.Equal("Ctrl+Alt+N", original.Hotkey);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
                Directory.Delete(_dir, recursive: true);
        }
        catch (IOException) { }
    }
}
