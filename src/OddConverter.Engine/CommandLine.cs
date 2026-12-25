using System.Globalization;
using System.Reflection;

namespace OddConverter.Engine;

/// <summary>Converting from a terminal or a script. Every system has the same one.</summary>
public static class CommandLine
{
    private const string Help = """
        Converts pictures, videos, sound, tables and more. Everything stays on this computer.

          oddconvert <files or folders> [options]

          oddconvert photo.heic --to jpg
          oddconvert holiday --to webp --size 1920 --out small
          oddconvert clip.mov --fit 10MB

        Options
          --to FORMAT          What it becomes, such as jpg, mp4 or mp3. Without it, the most likely one.
          --fit SIZE           Not larger than this, such as 10MB or 500KB.
          --quality LEVEL      small, good or best, or a number from 1 to 100.
          --size PIXELS        The longest side of pictures, or the height of videos, such as 1080.
          --out FOLDER         Where results go. Without it, beside the originals.
          --remove-location    Takes out where a photo or video was taken.
          --remove-details     Takes out camera, date, author and location.
          --separate-pdfs      A PDF for each picture, instead of one for all.

        For videos and sound
          --as-is              Copies picture and sound without changing them, if the format can hold them.
          --codec NAME         h264, h265, av1 or vp9.
          --graphics WHEN      auto, never or always: whether the graphics card may help.
          --fps NUMBER         Pictures per second.
          --no-sound           Leaves out the sound.
          --sound-bitrate N    In kbit/s, such as 192.

          --formats            Shows everything that can be converted.
          --quiet              Only says what went wrong or got lost.
          --version, --help

        Originals are never changed or deleted, and nothing is overwritten.
        It ends with 0 when all went well, 1 when a file could not be converted and 2 when it did not understand.
        """;

    public static string Version => typeof(CommandLine).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "";

    public static async Task<int> RunAsync(IReadOnlyList<string> arguments, TextWriter output, TextWriter errors, bool isTerminal, CancellationToken stop)
    {
        var paths = new List<string>();
        var options = new Options();
        string? to = null;
        bool quiet = false, onlyFiles = false;
        try
        {
            if (arguments.Count == 0 || arguments.Contains("--help") || arguments.Contains("-h"))
            {
                output.WriteLine(Help);
                return arguments.Count == 0 ? 2 : 0;
            }

            for (int i = 0; i < arguments.Count; i++)
            {
                string argument = arguments[i];
                if (onlyFiles || argument.Length < 2 || argument[0] != '-' || File.Exists(argument))
                {
                    paths.AddRange(Expand(argument));
                    continue;
                }

                var parts = argument.Split('=', 2);
                string Value() => (parts.Length == 2 ? parts[1] : ++i < arguments.Count ? arguments[i] : "") is { Length: > 0 } value ? value : throw new FormatException($"{parts[0]} needs a value.");
                int Number(int from, int until) => int.TryParse(Value(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number >= from && number <= until ? number : throw new FormatException($"{parts[0]} needs a number from {from} to {until}.");
                T One<T>(params (string Name, T Value)[] choices)
                {
                    string value = Value();
                    foreach (var choice in choices)
                        if (choice.Name.Equals(value, StringComparison.OrdinalIgnoreCase))
                            return choice.Value;
                    throw new FormatException($"{parts[0]} can be {string.Join(", ", choices.Select(choice => choice.Name))}.");
                }

                switch (parts[0])
                {
                    case "--": onlyFiles = true; break;
                    case "--to": to = Value(); break;
                    case "--fit": options = options with { MaxBytes = ByteSize.Parse(Value()) ?? throw new FormatException("--fit needs a size, such as 10MB.") }; break;
                    case "--quality":
                        string quality = Value();
                        options = quality.ToLowerInvariant() switch
                        {
                            "small" => options with { Quality = Quality.Small },
                            "good" => options with { Quality = Quality.Good },
                            "best" => options with { Quality = Quality.Best },
                            _ when int.TryParse(quality, out int exact) && exact is >= 1 and <= 100 => options with { ExactQuality = exact },
                            _ => throw new FormatException("--quality can be small, good, best or a number from 1 to 100."),
                        };
                        break;
                    case "--size": options = options with { MaxPixels = Number(16, 30_000) }; break;
                    case "--out": options = options with { Folder = Path.GetFullPath(Value()) }; break;
                    case "--remove-location": options = options with { RemoveLocation = true }; break;
                    case "--remove-details": options = options with { RemoveDetails = true }; break;
                    case "--separate-pdfs": options = options with { OnePdf = false }; break;
                    case "--as-is": options = options with { Goal = VideoGoal.KeepAsIs }; break;
                    case "--codec": options = options with { Codec = One(("h264", VideoCodec.H264), ("h265", VideoCodec.H265), ("av1", VideoCodec.Av1), ("vp9", VideoCodec.Vp9)) }; break;
                    case "--graphics": options = options with { GraphicsCard = One(("auto", GraphicsCard.Auto), ("never", GraphicsCard.Never), ("always", GraphicsCard.Always)) }; break;
                    case "--fps": options = options with { Fps = Number(1, 240) }; break;
                    case "--no-sound": options = options with { RemoveSound = true }; break;
                    case "--sound-bitrate": options = options with { SoundBitrate = Number(8, 640) }; break;
                    case "--quiet": quiet = true; break;
                    case "--version": output.WriteLine("OddConverter " + Version); return 0;
                    case "--formats": ShowFormats(output); return 0;
                    default: throw new FormatException($"There is no {parts[0]}. --help shows what there is.");
                }
            }

            if (paths.Count == 0)
                throw new FormatException("Which files? Write them behind the command.");
            if (to is not null && Formats.Find(to) is not { Writes: true })
                throw new FormatException($"OddConverter can't make {to} files. --formats shows what it can make.");
        }
        catch (FormatException ex)
        {
            errors.WriteLine(ex.Message);
            return 2;
        }

        int failed = 0;
        var jobs = new List<Job>();
        foreach (var source in Source.Find(paths, (path, reason) => Fail(path, reason.ToString()), stop: stop))
        {
            var targets = Formats.TargetsOf(source);
            var target = to is null ? targets[0] : Formats.Find(to)!;
            if (targets.Contains(target))
                jobs.Add(new Job(source, target, source.Root is null ? options : options with { LeaveSame = true })); // in a folder, what is one already stays
            else if (source.Root is null || targets.Count == 0)
                Fail(source.Path, source.Format == target ? $"It is {target.Name} already." : $"{source.Format.Name} can't become {target.Name}.");
        }

        if (jobs.Count == 0)
        {
            if (failed == 0)
                errors.WriteLine("There is nothing to convert.");
            return 1;
        }

        var gate = new object();
        int finished = 0, shown = 0;
        await Conversion.RunAsync(jobs, job =>
        {
            lock (gate)
            {
                if (job.State == State.Working)
                {
                    Show($"{finished}/{jobs.Count}  {job.Progress * 100,3:0}%  {job.Source.Name}");
                    return;
                }

                finished++;
                Clear();
                if (job.State == State.Failed)
                    Fail(job.Source.Path, job.Message!.ToString());
                else if (quiet && job.Message is { IsLoss: true } lost)
                    errors.WriteLine($"{job.Source.Path}: {lost}");
                else if (job.State == State.Skipped && !quiet)
                    output.WriteLine($"{job.Source.Name}: {job.Message}");
                else if (job.State == State.Done && !quiet && job.IsPageOfOnePdf)
                    output.WriteLine($"{Path.GetRelativePath(Environment.CurrentDirectory, job.Files[0])}  {(job.Message is { } page ? $"{page}: " : "")}{job.Source.Name}");
                else if (job.State == State.Done && !quiet)
                    output.WriteLine($"{Path.GetRelativePath(Environment.CurrentDirectory, job.Files.Count > 1 ? Path.GetDirectoryName(job.Files[0])! : job.Files[0])}  {ByteSize.Show(job.Source.Size)} → {ByteSize.Show(job.ResultSize)}{(job.Message is { } note ? $"  ({note})" : "")}");
            }
        }, done => { lock (gate) Show($"Getting FFmpeg, {Ffmpeg.DownloadMegabytes} MB: {done * 100:0}%"); }, stop).ConfigureAwait(false);
        Clear();
        return stop.IsCancellationRequested ? 130 : failed > 0 ? 1 : 0;

        void Fail(string path, string reason)
        {
            failed++;
            errors.WriteLine($"{(path.Length == 0 ? "\"\"" : path)}: {reason}");
        }

        void Show(string text)
        {
            if (!isTerminal || quiet)
                return;
            text = text.Length > 78 ? text[..78] : text;
            output.Write("\r" + text.PadRight(shown));
            shown = text.Length;
        }

        void Clear()
        {
            if (shown > 0)
                output.Write("\r" + new string(' ', shown) + "\r");
            shown = 0;
        }
    }

    /// <summary>Windows leaves *.jpg to the programs.</summary>
    private static IEnumerable<string> Expand(string path)
    {
        string name = Path.GetFileName(path), folder = Path.GetDirectoryName(path) is { Length: > 0 } above ? above : ".";
        if (!OperatingSystem.IsWindows() || !name.Contains('*', StringComparison.Ordinal) && !name.Contains('?', StringComparison.Ordinal) || !Directory.Exists(folder))
            return [path];
        return Directory.GetFiles(folder, name).Order(StringComparer.CurrentCultureIgnoreCase);
    }

    private static void ShowFormats(TextWriter output)
    {
        foreach (var kind in Formats.All.GroupBy(format => format.Kind))
        {
            output.WriteLine(kind.Key switch { Kind.Picture => "Pictures", Kind.Table => "Tables", Kind.Document => "Documents", _ => kind.Key.ToString() });
            output.WriteLine("  Reads   " + string.Join(", ", kind.Where(format => format != Formats.Text && format != Formats.Html).Select(format => format.Name)));
            output.WriteLine("  Makes   " + string.Join(", ", kind.Where(format => format.Writes).Select(format => format.Name)));
        }
    }
}
