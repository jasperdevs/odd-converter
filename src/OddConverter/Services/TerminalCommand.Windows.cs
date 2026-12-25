using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace OddConverter.Services;

internal static partial class TerminalCommand
{
    /// <summary>The command has a folder of its own, so that nothing else of the app gets into every terminal.</summary>
    internal static string Folder => Path.Combine(AppContext.BaseDirectory, "cli");

    public static partial bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Root ?? "Environment");
            return Read(key).Split(';').Any(IsOurs);
        }
    }

    private static bool IsOurs(string folder) => folder.Trim().Trim('"').TrimEnd('\\').Equals(Folder, StringComparison.OrdinalIgnoreCase);

    /// <summary>As it is written, with names like %USERPROFILE% left alone.</summary>
    private static string Read(RegistryKey? key) => key?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";

    private static partial void Add()
    {
        if (IsOn)
            return;
        if (!Directory.Exists(Folder) && Root is null)
            throw new DirectoryNotFoundException(Folder);
        using var key = Registry.CurrentUser.CreateSubKey(Root ?? "Environment");
        string now = Read(key);
        Write(key, now.Length == 0 ? Folder : now.TrimEnd(';') + ";" + Folder);
    }

    private static partial void Remove()
    {
        if (!IsOn)
            return;
        using var key = Registry.CurrentUser.CreateSubKey(Root ?? "Environment");
        string rest = string.Join(';', Read(key).Split(';').Where(folder => !IsOurs(folder)));
        if (rest.Length == 0)
            key.DeleteValue("Path", throwOnMissingValue: false);
        else
            Write(key, rest);
    }

    private static void Write(RegistryKey key, string path)
    {
        bool hadOne = key.GetValue("Path") is not null;
        key.SetValue("Path", path, hadOne ? key.GetValueKind("Path") : RegistryValueKind.ExpandString);
        // Explorer reads it again, and every terminal that opens from now on has it.
        if (Root is null)
            SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, 0, "Environment", 0x0002, 1000, out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, nuint first, string second, uint how, uint milliseconds, out nuint result);
}
