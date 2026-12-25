namespace OddConverter.Services;

/// <summary>"Convert with OddConverter" in the right-click menu of files and folders. Every system has its own way for that.</summary>
internal static partial class FileMenu
{
    internal const string Text = "Convert with OddConverter";

    /// <summary>What starts OddConverter. The same after an update.</summary>
    internal static string Program =>
        Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Environment.ProcessPath ?? "";

    /// <summary>Where the system keeps it, for tests.</summary>
    internal static string? Root { get; set; }

    public static bool TrySet(bool on)
    {
        try
        {
            if (on)
                Add();
            else
                Remove();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("file-menu", ex);
            return false;
        }
    }

    /// <summary>OddConverter was moved, or is an AppImage with another name now, so the menu would start nothing.</summary>
    public static void RefreshIfMoved()
    {
        try
        {
            if (PointsNowhere)
                TrySet(true);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warning("file-menu", ex.Message);
        }
    }

    /// <summary>Whether the menu is there, but the program it starts is not.</summary>
    private static partial bool PointsNowhere { get; }

    /// <summary>What it says about itself in the settings.</summary>
    public static partial string Note { get; }

    public static partial bool IsOn { get; }
    private static partial void Add();
    private static partial void Remove();
}
