using System.Diagnostics;
using System.IO;

namespace OddConverter.Services;

/// <summary>Opens folders and pages with what the system uses for them.</summary>
internal static class Opener
{
    /// <summary>For tests: gets what would be opened instead.</summary>
    internal static Action<string>? Instead { get; set; }

    /// <summary>The folder with this file in it chosen, or the folder itself.</summary>
    public static void Show(string path)
    {
        if (Instead is not null)
            Instead(path);
        else if (OperatingSystem.IsWindows())
            Start("explorer.exe", Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"");
        else if (OperatingSystem.IsMacOS())
            Start("open", Directory.Exists(path) ? [path] : ["-R", path]);
        else if (Directory.Exists(path))
            Start("xdg-open", [path]);
        else
            ShowOnLinux(path);
    }

    public static void Page(string address)
    {
        if (Instead is not null)
            Instead(address);
        else if (OperatingSystem.IsWindows())
            Try(() => Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose());
        else
            Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", [address]);
    }

    private static void ShowOnLinux(string path) => Task.Run(() =>
    {
        // Every file manager answers to this and shows the file. Without one, at least its folder opens.
        var info = new ProcessStartInfo("dbus-send", ["--session", "--print-reply", "--dest=org.freedesktop.FileManager1", "/org/freedesktop/FileManager1", "org.freedesktop.FileManager1.ShowItems", "array:string:" + new Uri(path).AbsoluteUri.Replace(",", "%2C", StringComparison.Ordinal), "string:"]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        try
        {
            using var process = Process.Start(info);
            if (process is not null && process.WaitForExit(5000) && process.ExitCode == 0)
                return;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }

        Start("xdg-open", [Path.GetDirectoryName(path)!]);
    });

    private static void Start(string program, string[] arguments) => Try(() => Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })?.Dispose());
    private static void Start(string program, string arguments) => Try(() => Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false })?.Dispose());

    private static void Try(Action open)
    {
        try { open(); }
        catch (Exception ex) { Log.Error("open", ex); }
    }
}
