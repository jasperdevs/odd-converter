using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace OddConverter.Engine;

/// <summary>What the command line reads and writes, so that tests can look at it.</summary>
public sealed record Terminal(TextReader InText, TextWriter Out, TextWriter Errors)
{
    /// <summary>What comes through a pipe, or null when nobody sends anything.</summary>
    public Func<Stream>? In { get; init; }

    /// <summary>For a result that goes on through a pipe.</summary>
    public Func<Stream>? OutBytes { get; init; }

    public bool ShowsOut { get; init; }
    public bool ShowsErrors { get; init; }

    /// <summary>
    /// What only the app can do: the right-click menu, updates, its windows. On macOS and Linux that is this program, on
    /// Windows the one beside it.
    /// </summary>
    public Func<string[], CancellationToken, Task<(int Code, string Text)>> App { get; init; } = (_, _) => Task.FromResult((1, "This needs the app, and it is not here."));
}

/// <summary>
/// Everything the app can do, from a terminal or a script. docs/COMMAND-LINE.md describes it, and a test holds that
/// against the windows of the app.
/// </summary>
public static partial class CommandLine
{
    internal const int Done = 0, NotAll = 1, NotUnderstood = 2, Stopped = 130;

    public static string Version => typeof(CommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    /// <summary>For the program itself: with the real terminal, and Ctrl+C.</summary>
    public static int Run(string[] arguments, Func<string[], CancellationToken, Task<(int, string)>> app)
    {
        using var stopping = new CancellationTokenSource();
        // The first one cleans up. Pressing it again ends at once.
        void Stop(PosixSignalContext signal)
        {
            signal.Cancel = !stopping.IsCancellationRequested;
            stopping.Cancel();
        }

        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var end = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
        using var hangUp = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Stop);
        var plain = new UTF8Encoding(false);
        try
        {
            if (OperatingSystem.IsWindows())
                (Console.OutputEncoding, Console.InputEncoding) = (plain, plain);
        }
        catch (IOException) { } // no terminal
        var terminal = new Terminal(Console.In, new StreamWriter(Console.OpenStandardOutput(), plain) { AutoFlush = true }, new StreamWriter(Console.OpenStandardError(), plain) { AutoFlush = true })
        {
            In = Console.IsInputRedirected ? Console.OpenStandardInput : null,
            OutBytes = Console.OpenStandardOutput,
            ShowsOut = !Console.IsOutputRedirected,
            ShowsErrors = !Console.IsErrorRedirected,
            App = app,
        };
        Unfinished.CleanUp(DataFolder.Find());
        return RunAsync(arguments, terminal, stopping.Token).GetAwaiter().GetResult();
    }

    public static async Task<int> RunAsync(IReadOnlyList<string> arguments, Terminal terminal, CancellationToken stop)
    {
        try
        {
            if (arguments.Count == 0)
            {
                terminal.Errors.WriteLine(Help());
                return NotUnderstood;
            }

            if (arguments[0] == "--version")
            {
                terminal.Out.WriteLine("OddConverter " + Version);
                return Done;
            }

            if (arguments[0] is "help" or "--help" or "-h")
                return ShowHelp(arguments.Count > 1 ? arguments[1] : null, terminal);
            var command = Commands.FirstOrDefault(command => command.Name == arguments[0]);
            var rest = arguments.Skip(command is null ? 0 : 1).ToList();
            command ??= Commands[0];
            if (rest.TakeWhile(argument => argument != "--").Any(argument => argument is "--help" or "-h"))
                return ShowHelp(command.Name, terminal);
            return await command.Run(Read(command, rest), terminal, stop).ConfigureAwait(false);
        }
        catch (UsageException ex)
        {
            terminal.Errors.WriteLine(ex.Message);
            return NotUnderstood;
        }
        catch (OperationCanceledException)
        {
            return Stopped;
        }
        catch (IOException ex) when (IsClosed(ex))
        {
            return Stopped; // whoever read this has seen enough, like "head"
        }
    }

    private static bool IsClosed(IOException problem) => OperatingSystem.IsWindows() ? (problem.HResult & 0xFFFF) is 109 or 232 : problem.HResult == 32;

    /// <summary>It was asked for something that makes no sense.</summary>
    private sealed class UsageException(string message) : Exception(message);

    /// <param name="Value">What comes behind it, such as FORMAT. Null when nothing does.</param>
    /// <param name="Choices">All that can come behind it.</param>
    internal sealed record Option(string Name, string? Value, string About, string? Short = null, string[]? Choices = null, string? Also = null);

    internal sealed record Command(string Name, string Usage, string About, string[] Examples, Option[] Options, Func<Asked, Terminal, CancellationToken, Task<int>> Run)
    {
        /// <summary>What can come behind it, for help and completions.</summary>
        public string[] Words { get; init; } = [];
        public string? More { get; init; }
    }

    /// <summary>What someone typed.</summary>
    internal sealed record Asked(List<string> Words, Dictionary<string, string> Options)
    {
        public bool Has(string option) => Options.ContainsKey(option);
        public string? Get(string option) => Options.GetValueOrDefault(option);

        public int? Number(string option, int least, int most) => Get(option) is not { } text ? null
            : int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int number) && number >= least && number <= most ? number
            : throw new UsageException($"{option} needs a number from {least} to {most}.");
    }

    private static Asked Read(Command command, List<string> arguments)
    {
        var asked = new Asked([], []);
        for (int i = 0; i < arguments.Count; i++)
        {
            string argument = arguments[i];
            if (argument == "--")
            {
                asked.Words.AddRange(arguments.Skip(i + 1).Select(name => name == "-" ? "./-" : name));
                break;
            }

            if (argument.Length < 2 || argument[0] != '-' || File.Exists(argument) || command.Name == "settings" && asked.Words.Count > 0 && double.TryParse(argument, out _))
            {
                asked.Words.Add(argument);
                continue;
            }

            var parts = argument.Split('=', 2);
            var option = command.Options.FirstOrDefault(option => option.Name == parts[0] || option.Short == parts[0] || option.Also == parts[0])
                ?? throw new UsageException($"There is no {parts[0]}{(command == Commands[0] ? "" : $" for {command.Name}")}. \"oddconverter {(command == Commands[0] ? "" : command.Name + " ")}--help\" shows what there is.");
            if (option.Value is null)
            {
                if (parts.Length == 2)
                    throw new UsageException($"{option.Name} takes no value.");
                asked.Options[option.Name] = "";
                continue;
            }

            string value = parts.Length == 2 ? parts[1] : ++i < arguments.Count ? arguments[i] : "";
            if (value.Length == 0)
                throw new UsageException($"{option.Name} needs a value.");
            if (option.Choices is { } choices)
                value = choices.FirstOrDefault(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase)) ?? throw new UsageException($"{option.Name} can be {string.Join(", ", choices)}.");
            asked.Options[option.Name] = value;
        }

        return asked;
    }
}
