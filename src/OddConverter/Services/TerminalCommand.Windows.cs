using System.IO;
using Microsoft.Win32;
using Odd.Commands;

namespace OddConverter.Services;

internal static partial class TerminalCommand
{
    /// <summary>It has a folder of its own, so that nothing else of the app gets into every terminal.</summary>
    private static string Program => Path.Combine(AppContext.BaseDirectory, "command", "oddconverter.exe");

    public static partial bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey("Environment");
            return (key?.GetValue("Path") as string ?? "").Split(';').Any(folder => folder.Trim('"').TrimEnd('\\').Equals(Path.GetDirectoryName(Program), StringComparison.OrdinalIgnoreCase));
        }
    }

    private static partial string? LineIsMissingIn => null;

    private static partial void Add() => OnPath.Add("oddconverter", Program);

    private static partial void Remove() => OnPath.Remove("oddconverter", Program);
}
