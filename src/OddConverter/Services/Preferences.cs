using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using OddConverter.Engine;

namespace OddConverter.Services;

/// <summary>What people can choose in the settings, and what OddConverter remembers from the last time.</summary>
internal sealed class Preferences
{
    public string Language { get; set; } = "auto";
    public double UiScale { get; set; } = 1.0;

    /// <summary>Where results go. Null is beside the originals.</summary>
    public string? Folder { get; set; }

    /// <summary>The folder that was chosen last, to offer it again.</summary>
    public string? LastFolder { get; set; }

    public bool OpenFolderWhenDone { get; set; }
    public bool ShowMessageWhenDone { get; set; } = true;
    public bool RemoveLocation { get; set; }
    public bool UseGraphicsCard { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    public bool ShowNewsAfterUpdate { get; set; } = true;
    public string LastNewsSeen { get; set; } = "";

    /// <summary>The question about the right-click menu was answered, or the menu was switched in the settings.</summary>
    public bool AskedAboutFileMenu { get; set; }

    /// <summary>What someone last made of each kind of file, so that it is chosen the next time.</summary>
    public Dictionary<string, string> LastTargets { get; set; } = [];

    public static Preferences Current { get; private set; } = new();

    /// <summary>Someone changed something. Windows that show it follow.</summary>
    public static event Action? Changed;

    public static void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                Current = JsonSerializer.Deserialize(File.ReadAllText(AppPaths.SettingsFile), PreferencesJson.Default.Preferences) ?? new();
            // A file that someone edited can say null.
            Current.Language ??= "auto";
            Current.LastNewsSeen ??= "";
            Current.LastTargets ??= [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Not lost: the file stays beside the new one.
            Log.Error("settings.load", ex);
            try { File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".broken", overwrite: true); }
            catch (Exception copying) when (copying is IOException or UnauthorizedAccessException) { }
        }
    }

    public static void Change(Action<Preferences> change)
    {
        change(Current);
        Save();
        Changed?.Invoke();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            string partial = AppPaths.SettingsFile + ".new";
            File.WriteAllText(partial, JsonSerializer.Serialize(Current, PreferencesJson.Default.Preferences));
            File.Move(partial, AppPaths.SettingsFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings.save", ex);
        }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(Preferences))]
internal sealed partial class PreferencesJson : JsonSerializerContext;
