namespace OddConverter.Services;

/// <summary>Makes every new terminal know the command "oddconverter". Only for this user, so it needs no administrator.</summary>
internal static partial class TerminalCommand
{
    /// <summary>
    /// The file in which a line is missing before terminals find the command, or null. Nobody's files are changed
    /// without saying so, which the settings do.
    /// </summary>
    public static partial string? LineIsMissingIn { get; }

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
