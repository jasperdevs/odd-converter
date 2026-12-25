namespace OddConverter.Services;

/// <summary>Makes every new terminal know the command "oddconverter". Only for this user, so it needs no administrator.</summary>
internal static partial class TerminalCommand
{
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
            Log.Error("terminal", ex);
            return false;
        }
    }

    public static partial bool IsOn { get; }
    private static partial void Add();
    private static partial void Remove();
}
