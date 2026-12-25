namespace OddConverter.Services;

/// <summary>Puts text on the clipboard.</summary>
internal static class Copier
{
    /// <summary>For tests: gets the text instead, so the clipboard stays as it is.</summary>
    internal static Action<string>? Instead { get; set; }

    public static async Task<bool> TryCopyAsync(string text)
    {
        try
        {
            if (Instead is not null)
                Instead(text);
            else
#if WINDOWS
                System.Windows.Clipboard.SetDataObject(text, copy: true); // tries again when another app is using it
#else
                await OddSnap.Toolkit.Clipboards.SetText(text);
#endif
            await Task.CompletedTask;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("copy", ex);
            return false;
        }
    }
}
