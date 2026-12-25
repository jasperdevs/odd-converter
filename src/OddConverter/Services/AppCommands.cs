using System.Diagnostics;
using System.IO;
using System.Text;
using OddConverter.Engine;
using OddSnap.Services;

namespace OddConverter.Services;

/// <summary>What the command line asks the app to do, because the engine alone can't.</summary>
internal static class AppCommands
{
    public static async Task<(int Code, string Text)> RunAsync(string[] question, CancellationToken stop)
    {
        try
        {
            return question switch
            {
                ["file-menu", var wanted] => Switch(wanted, FileMenu.IsOn, FileMenu.TrySet, asked => asked.AskedAboutFileMenu = true),
                ["terminal", var wanted] => Switch(wanted, TerminalCommand.IsOn, TerminalCommand.TrySet, asked => asked.AskedAboutTerminal = true),
                ["update", var how] => await UpdateAsync(install: how == "install").ConfigureAwait(false),
                ["news", var version] => await NewsAsync(version).WaitAsync(stop).ConfigureAwait(false),
                ["show", var path] => Show(path),
                ["open", .. var files] => Open(files),
                _ => (2, "The app does not know this."),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Error("command", ex);
            return (1, Problems.Explain(ex).ToString());
        }
    }

    /// <param name="remember">Then the window doesn't ask about it any more.</param>
    private static (int, string) Switch(string wanted, bool isOn, Func<bool, bool> set, Action<Preferences> remember)
    {
        if (wanted == "status")
            return (0, isOn ? "on" : "off");
        Preferences.Change(remember);
        return set(wanted == "on") ? (0, "") : (1, $"It did not work. The reason is in {Log.Folder}.");
    }

    private static async Task<(int, string)> UpdateAsync(bool install)
    {
        if (!Updates.CanUpdate)
            return (1, $"This copy was not installed, so it can't update itself. Get the newest version here: {Links.Website}");
        if (install && !SingleInstance.TryBeFirst())
            return (1, "OddConverter is open. Close it first, or update in its settings.");
        if (install && Unfinished.IsAnyoneBusy(AppPaths.Data))
            return (1, "OddConverter is converting files. Try again when it is done.");
        if (await Updates.FindAsync().ConfigureAwait(false) is not { } version)
            return (0, Updates.Status.ToString());
        if (!install)
            return (0, $"There is a new version: {version}.");
        await Updates.CheckAsync().ConfigureAwait(false);
        if (Updates.Ready is null)
            return (1, Updates.Status.ToString());
        Updates.ApplyOnExit();
        return (0, $"Installing version {version}. It is ready in a moment.");
    }

    private static async Task<(int, string)> NewsAsync(string version)
    {
        var notes = await Updates.LoadNotesAsync(version.TrimStart('v')).ConfigureAwait(false);
        if (notes.Count == 0)
            return (1, $"There is nothing about version {version}. All versions are here: {Links.Releases}");
        var text = new StringBuilder();
        foreach (var note in notes)
            text.AppendLine(note.IsHeading ? $"\n{note.Text}" : $"- {note.Label}{(note.Label.Length > 0 ? " " : "")}{note.Text}");
        return (0, text.ToString());
    }

    private static (int, string) Show(string path)
    {
        Opener.Show(path);
        return (0, "");
    }

    /// <summary>The window stays when the terminal closes, and nothing that reads from the terminal waits for it.</summary>
    private static (int, string) Open(string[] files)
    {
        var info = OperatingSystem.IsWindows()
            ? new ProcessStartInfo(FileMenu.Program, files) { UseShellExecute = true }
            : new ProcessStartInfo("/bin/sh", ["-c", "nohup \"$0\" \"$@\" > /dev/null 2>&1 < /dev/null &", FileMenu.Program, .. files]) { UseShellExecute = false };
        Process.Start(info)?.Dispose();
        return (0, "");
    }
}
