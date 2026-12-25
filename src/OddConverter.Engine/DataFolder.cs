namespace OddConverter.Engine;

/// <summary>Where the app and the command line both keep settings, downloaded parts and lists.</summary>
public static class DataFolder
{
    public static string Find()
    {
        if (Environment.GetEnvironmentVariable("ODDCONVERTER_DATA") is { Length: > 0 } folder)
            return folder;
        return BesidePortable(AppContext.BaseDirectory) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify), "OddConverter");
    }

    /// <summary>The portable ZIP keeps everything beside the app, so it can live on a USB stick.</summary>
    /// <param name="folder">Where the app is: "current", with the file .portable beside that. Velopack knows it by the same file.</param>
    internal static string? BesidePortable(string folder)
    {
        var own = new DirectoryInfo(Path.TrimEndingDirectorySeparator(folder));
        return own is { Name: "current", Parent.FullName: var root } && File.Exists(Path.Combine(root, ".portable")) ? Path.Combine(root, "OddConverter Data") : null;
    }
}
