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

    /// <summary>What it says about itself in the settings.</summary>
    public static partial string Note { get; }

    public static partial bool IsOn { get; }
    private static partial void Add();
    private static partial void Remove();
}
