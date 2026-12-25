using System.IO;

namespace OddConverter.Services;

internal static partial class TerminalCommand
{
    private const string Mark = "# OddConverter";

    private static string Home => Root ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static string Folder => Path.Combine(Home, ".local", "bin");
    internal static string Script => Path.Combine(Folder, "oddconverter");

    public static partial bool IsOn => IsOurs;

    private static bool IsOurs => File.Exists(Script) && File.ReadAllText(Script).Contains(Mark, StringComparison.Ordinal);

    /// <summary>After an update the app is where it was. After someone moved it, the command would find nothing.</summary>
    public static void RefreshIfMoved()
    {
        if (IsOurs && !File.ReadAllText(Script).Contains(ForShell(FileMenu.Program), StringComparison.Ordinal))
            TrySet(true);
    }

    private static partial void Add()
    {
        if (File.Exists(Script) && !IsOurs)
            throw new IOException($"{Script} belongs to something else.");
        Directory.CreateDirectory(Folder);
        string program = ForShell(FileMenu.Program);
        File.WriteAllText(Script, $"#!/bin/sh\n{Mark} made this. Its settings can take it out again.\nif [ ! -x {program} ]; then\n  echo \"OddConverter was moved or deleted. Open it once, and this works again.\" >&2\n  exit 127\nfi\nexec {program} --cli \"$@\"\n");
        if (!OperatingSystem.IsWindows()) // only its tests run there
            File.SetUnixFileMode(Script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);

        var (file, line) = ForNewTerminals();
        string there = File.Exists(file) ? File.ReadAllText(file) : "";
        if (there.Contains(Mark, StringComparison.Ordinal) || Root is null && (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':').Contains(Folder))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.AppendAllText(file, (there.Length > 0 && !there.EndsWith('\n') ? "\n" : "") + line + " " + Mark + "\n");
    }

    private static partial void Remove()
    {
        if (IsOurs)
            File.Delete(Script);
        foreach (var file in (string[])[".zshrc", ".bashrc", ".bash_profile", ".profile", ".config/fish/conf.d/oddconverter.fish"])
        {
            string path = Path.Combine(Home, file);
            if (!File.Exists(path) || File.ReadAllText(path) is var text && !text.Contains(Mark, StringComparison.Ordinal))
                continue;
            string rest = string.Concat(text.Split('\n').Where(line => !line.EndsWith(Mark, StringComparison.Ordinal)).Select(line => line + "\n"))[..^1];
            if (rest.Length == 0)
                File.Delete(path);
            else
                File.WriteAllText(path, rest);
        }
    }

    /// <summary>What the shell of this user reads in every new terminal, and the line that makes it look in the folder.</summary>
    private static (string File, string Line) ForNewTerminals()
    {
        const string line = "case \":$PATH:\" in *\":$HOME/.local/bin:\"*) ;; *) export PATH=\"$HOME/.local/bin:$PATH\" ;; esac";
        string shell = Path.GetFileName(Environment.GetEnvironmentVariable("SHELL") is { Length: > 0 } own ? own : OperatingSystem.IsMacOS() ? "zsh" : "bash");
        return shell switch
        {
            "zsh" => (Path.Combine(Home, ".zshrc"), line),
            "fish" => (Path.Combine(Home, ".config", "fish", "conf.d", "oddconverter.fish"), "fish_add_path ~/.local/bin"),
            "bash" => (Path.Combine(Home, OperatingSystem.IsMacOS() ? ".bash_profile" : ".bashrc"), line), // a terminal on a Mac is a login
            _ => (Path.Combine(Home, ".profile"), line),
        };
    }

    private static string ForShell(string path) => "'" + path.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
