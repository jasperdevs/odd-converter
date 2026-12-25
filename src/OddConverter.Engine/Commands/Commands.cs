using System.Text;

namespace OddConverter.Engine;

public static partial class CommandLine
{
    private static readonly Option
        Json = new("--json", null, "Writes the answer as JSON, for other programs."),
        Quiet = new("--quiet", null, "Only says what went wrong or got lost.", "-q"),
        ShowsHelp = new("--help", null, "Shows this.", "-h");

    /// <summary>Everything there is. The first one is meant when none is named.</summary>
    internal static readonly Command[] Commands =
    [
        new("convert", "<files or folders> [options]", "Converts files. The word \"convert\" can be left out.",
            ["photo.heic --to jpg", "*.heic --to jpg", "holiday --to webp --size 1920 -o small", "clip.mov --fit 10MB", "*.jpg -o album.pdf", "- --to jpg < photo.heic > photo.jpg"],
            [
                new("--to", "FORMAT", "What it becomes, such as jpg, mp4 or mp3. Without it, the most likely one.", "-t"),
                new("--output", "PLACE", "A folder, a file, or - for the normal output. Without it, beside the originals.", "-o"),
                new("--fit", "SIZE", "Not larger than this, such as 10MB or 500KB."),
                new("--quality", "LEVEL", "small, good or best, or a number from 1 to 100."),
                new("--size", "PIXELS", "The longest side of pictures, or the height of videos, such as 1080."),
                new("--remove-location", null, "Takes out where a photo or video was taken."),
                new("--keep-location", null, "Keeps it, even if the settings say to remove it."),
                new("--remove-details", null, "Takes out camera, date, author and location."),
                new("--separate-pdfs", null, "A PDF for each picture, instead of one for all."),
                new("--as-is", null, "Copies video and sound without changing them, if the format can hold them."),
                new("--codec", "NAME", "h264, h265, av1 or vp9, for videos.", Choices: ["h264", "h265", "av1", "vp9"]),
                new("--fps", "NUMBER", "Pictures per second, for videos."),
                new("--no-sound", null, "Leaves out the sound of a video."),
                new("--sound-bitrate", "NUMBER", "In kbit/s, such as 192."),
                new("--graphics", "WHEN", "auto, never or always: whether the graphics card helps with videos.", Choices: ["auto", "never", "always"]),
                new("--from", "FORMAT", "What comes through the pipe, when that can't be seen, such as csv."),
                new("--no-subfolders", null, "Leaves out what is in folders inside a folder."),
                new("--show", null, "Shows the new files in their folder when it is done."),
                new("--dry-run", null, "Only says what it would make.", "-n"),
                new("--yes", null, "Replaces files that have the name of a result.", "-y", Also: "--force"),
                Quiet, Json, ShowsHelp,
            ], ConvertAsync)
        {
            More = """
                Originals are never changed. When a name is taken, the new file gets a number.
                With - as the file it reads from a pipe. It also writes to one then, unless
                there is an --output.
                """,
        },
        new("formats", "[files] [options]", "Shows what can be converted, or what these files can become.",
            ["formats", "formats photo.heic"], [Json, ShowsHelp], ShowFormatsAsync),
        new("settings", "[name] [value] [options]", "Shows and changes the settings of the app.",
            ["settings", "settings remove-location on", "settings language de", "settings terminal off"], [Json, ShowsHelp], SettingsAsync)
        {
            Words = [.. Settings.Select(setting => setting.Name)],
        },
        new("open", "[files or folders]", "Opens the window of the app, with these files in it.",
            ["open", "open holiday"], [ShowsHelp], OpenAsync),
        new("update", "[options]", "Gets the newest version.",
            ["update", "update --dry-run"], [new("--dry-run", null, "Only says whether there is one.", "-n"), ShowsHelp], (asked, terminal, stop) => AskApp(terminal, stop, "update", asked.Has("--dry-run") ? "check" : "install")),
        new("news", "[version]", "Shows what is new in this version, or in another one.",
            ["news"], [ShowsHelp], (asked, terminal, stop) => AskApp(terminal, stop, "news", asked.Words.FirstOrDefault() ?? Version)),
        new("about", "[options]", "Shows the version, addresses for help, and where OddConverter keeps its things.",
            ["about", "about --json"], [Json, ShowsHelp], AboutAsync),
        new("completions", "<shell>", "Writes what bash, zsh, fish or PowerShell need for the Tab key.",
            ["completions bash > ~/.local/share/bash-completion/completions/oddconverter", "completions zsh > ~/.zfunc/_oddconverter", "completions fish > ~/.config/fish/completions/oddconverter.fish", "completions powershell >> $PROFILE"],
            [ShowsHelp], CompletionsAsync) { Words = ["bash", "zsh", "fish", "powershell"] },
    ];

    private static int ShowHelp(string? name, Terminal terminal)
    {
        if (name is null)
        {
            terminal.Out.WriteLine(Help());
            return Done;
        }

        var command = Commands.FirstOrDefault(command => command.Name == name) ?? throw new UsageException($"There is no command {name}.");
        var text = new StringBuilder(command.About).Append("\n\n  oddconverter ").Append(command == Commands[0] ? "" : command.Name + " ").Append(command.Usage).Append("\n\nExamples\n");
        foreach (var example in command.Examples)
            text.Append("  oddconverter ").Append(example).Append('\n');
        if (command.Name == "settings")
        {
            text.Append("\nNames\n");
            foreach (var setting in Settings)
                text.Append(Line(setting.Name, $"{setting.About} {setting.Values}"));
        }

        text.Append("\nOptions\n");
        foreach (var option in command.Options)
            text.Append(Line($"{(option.Short is null ? "    " : option.Short + ", ")}{option.Name}{(option.Value is null ? "" : " " + option.Value)}", option.About));
        if (command.More is not null)
            text.Append('\n').Append(command.More.ReplaceLineEndings("\n")).Append('\n');
        terminal.Out.WriteLine(text.ToString().TrimEnd('\n').ReplaceLineEndings());
        return Done;
    }

    /// <summary>In two columns, for a terminal that is 80 letters wide.</summary>
    private static string Line(string left, string right)
    {
        const int start = 26, width = 79;
        var text = new StringBuilder("  " + left.PadRight(start - 3) + " ");
        int at = text.Length;
        foreach (var word in right.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (at + word.Length > width)
            {
                text.Append('\n').Append(' ', start);
                at = start;
            }

            text.Append(word).Append(' ');
            at += word.Length + 1;
        }

        return string.Join('\n', text.ToString().Split('\n').Select(line => line.TrimEnd())) + "\n";
    }

    private static string Help()
    {
        var text = new StringBuilder("Converts pictures, videos, sound, tables and more. Nothing leaves this computer.\n\nExamples\n");
        foreach (var example in Commands[0].Examples)
            text.Append("  oddconverter ").Append(example).Append('\n');
        text.Append("\nCommands\n");
        foreach (var command in Commands)
            text.Append(Line(command.Name, command.About));
        text.Append("""

            "oddconverter convert --help" shows how to choose quality, size and folder.

            It ends with
              0    when all went well
              1    when something could not be done, such as a damaged file
              2    when it did not understand
              130  when it was stopped

            """);
        return text.ToString().TrimEnd().ReplaceLineEndings();
    }

    private static Task<int> CompletionsAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        string names = string.Join(' ', Commands.Select(command => command.Name)), formats = string.Join(' ', Formats.All.Where(format => format.Writes).Select(format => format.Id));
        string options = string.Join(' ', Commands[0].Options.Select(option => option.Name));
        string Of(Command command) => string.Join(' ', command.Words.Concat(command.Options.Select(option => option.Name)));
        // What can come behind an option: a format, or one of a few words.
        var values = Commands[0].Options.Where(option => option.Value is not null).Select(option => (option, Words: option.Choices ?? (option.Value == "FORMAT" ? formats.Split(' ') : option.Name == "--quality" ? ["small", "good", "best"] : null))).Where(pair => pair.Words is not null).ToList();
        var others = Commands.Skip(1).ToList();
        string script = asked.Words.FirstOrDefault() switch
        {
            "bash" => $$"""
                # OddConverter in bash
                _oddconverter() {
                  local word="${COMP_WORDS[COMP_CWORD]}" before="${COMP_WORDS[COMP_CWORD-1]}"
                  case "$before" in
                {{Lines(values, pair => $"    {Both(pair.option)}) COMPREPLY=($(compgen -W \"{string.Join(' ', pair.Words!)}\" -- \"$word\")); return ;;")}}
                  esac
                  case "${COMP_WORDS[1]}" in
                {{Lines(others, command => $"    {command.Name}) COMPREPLY=($(compgen -W \"{Of(command)}\" -- \"$word\") $(compgen -f -- \"$word\")); return ;;")}}
                  esac
                  if [[ $word == -* ]]; then
                    COMPREPLY=($(compgen -W "{{options}}" -- "$word"))
                  else
                    COMPREPLY=($(compgen -f -- "$word"))
                    [[ $COMP_CWORD -eq 1 ]] && COMPREPLY+=($(compgen -W "{{names}}" -- "$word"))
                  fi
                }
                complete -o filenames -F _oddconverter oddconverter
                """,
            "zsh" => $$"""
                #compdef oddconverter
                # OddConverter in zsh
                _oddconverter() {
                  case "${words[CURRENT-1]}" in
                {{Lines(values, pair => $"    {Both(pair.option)}) compadd -- {string.Join(' ', pair.Words!)}; return ;;")}}
                  esac
                  if (( CURRENT > 2 )); then
                    case "${words[2]}" in
                {{Lines(others, command => $"      {command.Name}) compadd -- {Of(command)}; _files; return ;;")}}
                    esac
                  fi
                  if [[ "${words[CURRENT]}" == -* ]]; then
                    compadd -- {{options}}
                  else
                    (( CURRENT == 2 )) && compadd -- {{names}}
                    _files
                  fi
                }
                if [ "$funcstack[1]" = "_oddconverter" ]; then _oddconverter "$@"; else compdef _oddconverter oddconverter; fi
                """,
            "fish" => $$"""
                # OddConverter in fish
                {{Lines(Commands, command => $"complete -c oddconverter -n __fish_use_subcommand -a {command.Name} -d '{command.About.Replace("'", "\\'", StringComparison.Ordinal)}'")}}
                {{Lines(others.Where(command => command.Words.Length > 0), command => $"complete -c oddconverter -f -n '__fish_seen_subcommand_from {command.Name}' -a '{string.Join(' ', command.Words)}'")}}
                {{Lines(Commands[0].Options, option => $"complete -c oddconverter -l {option.Name[2..]}{(option.Short is null ? "" : " -s " + option.Short[1..])}{(option.Value is null ? "" : values.FirstOrDefault(pair => pair.option == option).Words is { } words ? $" -x -a '{string.Join(' ', words)}'" : " -r")} -d '{option.About.Replace("'", "\\'", StringComparison.Ordinal)}'")}}
                """,
            "powershell" => $$"""
                # OddConverter in PowerShell
                Register-ArgumentCompleter -Native -CommandName oddconverter -ScriptBlock {
                    param($word, $line, $at)
                    $words = @($line.CommandElements | ForEach-Object { "$_" })
                    $before = if ($word) { $words[-2] } else { $words[-1] }
                    $found = switch -Exact ($before) {
                {{Lines(values.SelectMany(pair => (string[])[pair.option.Name, .. pair.option.Short is null ? Array.Empty<string>() : [pair.option.Short]], (pair, name) => (pair.Words, name)), pair => $"        '{pair.name}' {{ '{string.Join("', '", pair.Words!)}' }}")}}
                    }
                    if (-not $found -and $words.Count -gt 1) {
                        $found = switch -Exact ($words[1]) {
                {{Lines(others, command => $"            '{command.Name}' {{ '{Of(command).Replace(" ", "', '", StringComparison.Ordinal)}' }}")}}
                        }
                    }
                    if (-not $found) {
                        $found = if ($word -like '-*') { '{{options.Replace(" ", "', '", StringComparison.Ordinal)}}' } elseif ($words.Count -le 2) { '{{names.Replace(" ", "', '", StringComparison.Ordinal)}}' }
                    }
                    $found | Where-Object { $_ -like "$word*" } | ForEach-Object { [System.Management.Automation.CompletionResult]::new($_, $_, 'ParameterValue', $_) }
                }
                """,
            _ => throw new UsageException("Which shell? It can be bash, zsh, fish or powershell."),
        };
        terminal.Out.Write(script.ReplaceLineEndings("\n") + "\n");
        return Task.FromResult(Done);

        static string Both(Option option) => option.Short is null ? option.Name : $"{option.Name}|{option.Short}";
        static string Lines<T>(IEnumerable<T> all, Func<T, string> line) => string.Join('\n', all.Select(line));
    }
}
