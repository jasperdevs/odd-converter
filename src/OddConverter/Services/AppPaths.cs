using System.IO;
using OddConverter.Engine;

namespace OddConverter.Services;

/// <summary>Where OddConverter keeps its settings, its log and the parts it downloads.</summary>
internal static class AppPaths
{
    private static string? _data;

    /// <summary>For tests: everything goes into this folder instead.</summary>
    public static string? Override { get; set; }

    public static string Data => Override ?? (_data ??= DataFolder.Find());

    public static string SettingsFile => Path.Combine(Data, "settings.json");

    /// <summary>Downloaded parts like FFmpeg.</summary>
    public static string Parts => Path.Combine(Data, "parts");
}
