using Microsoft.Win32;
using OddConverter.Engine;

namespace OddConverter.Services;

internal static partial class FileMenu
{
    private const string Verb = "OddConverter";

    public static partial string Note => "In Windows 11 it is under “Show more options”, or hold Shift while you right-click.";

    private static string Classes => Root ?? @"Software\Classes";

    /// <summary>Only for this user, so it needs no administrator. Files that can't be converted don't get it.</summary>
    private static IEnumerable<string> Places =>
        Formats.All.Where(format => format != Formats.Text && format != Formats.Html).SelectMany(format => format.Extensions).Select(extension => $@"{Classes}\SystemFileAssociations\.{extension}\shell\{Verb}")
            .Append($@"{Classes}\Directory\shell\{Verb}");

    public static partial bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Places.First() + @"\command");
            return key?.GetValue(null) is string command && command.Contains(Program, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static partial bool PointsNowhere
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Places.First() + @"\command");
            return key?.GetValue(null) is string command && command.Split('"') is ["", var program, ..] && !System.IO.File.Exists(program);
        }
    }

    private static partial void Add()
    {
        string text = OddSnap.Services.LocalizationService.Translate(Text);
        foreach (var place in Places)
        {
            using var key = Registry.CurrentUser.CreateSubKey(place);
            key.SetValue(null, text);
            key.SetValue("Icon", $"\"{Program}\"");
            key.SetValue("MultiSelectModel", "Player"); // without this it is gone when more than 15 are chosen
            using var command = key.CreateSubKey("command");
            command.SetValue(null, $"\"{Program}\" \"%1\"");
        }
    }

    /// <summary>After an update there may be more formats, or another folder.</summary>
    public static void Refresh()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Places.First() + @"\command");
        if (key is not null)
            TrySet(true);
    }

    private static partial void Remove()
    {
        foreach (var place in Places)
            Registry.CurrentUser.DeleteSubKeyTree(place, throwOnMissingSubKey: false);
    }
}
