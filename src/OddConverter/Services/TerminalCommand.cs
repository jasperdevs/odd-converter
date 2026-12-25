namespace OddConverter.Services;

/// <summary>Makes every new terminal know the command "oddconverter". Only for this user, so it needs no administrator.</summary>
internal static partial class TerminalCommand
{
    /// <summary>
    /// The file in which a line is missing before terminals find the command. Nobody's files are changed without a
    /// question, so then the window asks. Null when there is nothing to ask.
    /// </summary>
    public static string? Question => QuestionOfTests ?? (Preferences.Current.AskedAboutTerminal ? null : LineIsMissingIn);

    internal static string? QuestionOfTests { get; set; }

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
    private static partial string? LineIsMissingIn { get; }
    private static partial void Add();
    private static partial void Remove();
}
