using System.IO;

namespace OddConverter.Services;

/// <summary>Where OddConverter keeps its settings, its log and the parts it downloads.</summary>
internal static class AppPaths
{
    private const string Name = "OddConverter";
    private static string? _data;

    /// <summary>For tests and for a portable copy: everything goes into this folder instead.</summary>
    public static string? Override { get; set; } = Environment.GetEnvironmentVariable("ODDCONVERTER_DATA") is { Length: > 0 } folder ? folder : null;

    public static string Data => Override ?? (_data ??= Find());

    public static string SettingsFile => Path.Combine(Data, "settings.json");

    /// <summary>Downloaded parts like FFmpeg.</summary>
    public static string Parts => Path.Combine(Data, "parts");

    private static string Find()
    {
        // The portable ZIP keeps everything beside the program, so it can live on a USB stick.
        try
        {
            if (Velopack.Locators.VelopackLocator.IsCurrentSet && Velopack.Locators.VelopackLocator.Current is { CurrentlyInstalledVersion: not null, IsPortable: true, RootAppDir: { } root })
                return Path.Combine(root, Name + " Data");
        }
        catch (Exception)
        {
            // Not started through the installer (development, tests).
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), Name);
    }
}
