using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using OddConverter.Services;

namespace OddConverter.Engine;

public static partial class CommandLine
{
    private static readonly JsonSerializerOptions Readable = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly Message NoSuch = "There is no such file or folder.";

    /// <summary>A file that could not even be tried.</summary>
    private sealed record Refused(string Path, Message Reason);

    private static async Task<int> ConvertAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        if (asked.Words.Count == 0)
            throw new UsageException("Which files? For example: oddconverter photo.heic --to jpg");
        Preferences.Load();
        var options = OptionsOf(asked);
        bool quiet = asked.Has("--quiet"), json = asked.Has("--json"), isDry = asked.Has("--dry-run");
        var target = asked.Get("--to") is { } to ? Makes(to) : null;

        // Where from, and where to
        bool fromPipe = asked.Words.Contains("-");
        if (fromPipe && asked.Words.Count > 1)
            throw new UsageException("Only one file fits through a pipe, so - has to be the only one.");
        string? output = asked.Get("--output");
        bool toPipe = output == "-" || output is null && fromPipe;
        if (toPipe && (json || isDry))
            throw new UsageException($"The new file goes to the normal output, so {(json ? "--json" : "--dry-run")} needs another --output.");
        using var temporary = fromPipe || toPipe ? new TemporaryFolder() : null;
        if (toPipe)
            options = options with { Folder = Path.Combine(temporary!.Path, "out"), KeepDates = false };
        else if (output is not null)
            (options, target) = PlaceFor(output, options, target);

        var refused = new List<Refused>();
        var paths = fromPipe ? [await ReceiveAsync(asked.Get("--from"), temporary!, terminal, stop).ConfigureAwait(false)] : asked.Words.SelectMany(word => Expand(word, refused)).ToList();
        var sources = Source.Find(paths, (path, reason) => refused.Add(new(path, fromPipe && reason == Problems.Unknown ? "What this is can't be seen. Say it with --from, such as --from csv." : reason == Problems.Missing ? NoSuch : reason)), !asked.Has("--no-subfolders"), stop).ToList();

        // In a mix, what has the wanted format already is fine.
        bool isMix = sources.Any(source => source.Root is not null) || target is not null && sources.Any(source => source.Format != target);
        options = options with { LeaveSame = isMix };
        if (asked.Has("--yes"))
            options = options with { Replace = new Replacing(sources.Select(source => source.Path)) };
        var jobs = new List<Job>();
        foreach (var source in sources)
        {
            var targets = Formats.TargetsOf(source);
            var its = target ?? targets[0];
            if (targets.Contains(its) || source.Format == its && isMix)
                jobs.Add(new Job(source, its, options));
            else if (source.Root is null)
                refused.Add(new(source.Path, source.Format == its ? new("It is {0} already.", its.Name) : new Message("{0} can't become {1}.", source.Format.Name, its.Name)));
        }

        CheckPlace(jobs, options, terminal, toPipe);
        foreach (var (path, reason) in refused)
            terminal.Errors.WriteLine($"{(fromPipe ? "-" : path.Length == 0 ? "\"\"" : path)}: {reason}");
        if (jobs.Count == 0 && refused.Count == 0)
            terminal.Errors.WriteLine("There is nothing in there that OddConverter can convert.");

        var results = isDry ? jobs.ToDictionary(job => job, job => (IReadOnlyList<string>)[PlannedFor(job, jobs)]) : await RunAsync(jobs, terminal, quiet, json, toPipe, stop).ConfigureAwait(false);
        if (json)
            WriteJson(jobs, results, refused, isDry, terminal);
        else if (isDry)
            foreach (var (job, files) in results)
                terminal.Out.WriteLine($"{Near(job.Source.Path)} → {Near(files[0])}");
        if (asked.Has("--show") && !isDry && results.Values.FirstOrDefault(files => files.Count > 0) is { } made)
            await terminal.App(["show", made[0]], stop).ConfigureAwait(false);
        return jobs.Exists(job => job.State == State.Stopped) ? Stopped : jobs.Count == 0 || refused.Count > 0 || jobs.Exists(job => job.State == State.Failed) ? NotAll : Done;
    }

    private static Options OptionsOf(Asked asked)
    {
        if (asked.Has("--as-is") && new[] { "--fit", "--quality", "--size", "--codec", "--fps" }.FirstOrDefault(asked.Has) is { } other)
            throw new UsageException($"--as-is changes nothing about the video, so it can't be used with {other}.");
        if (asked.Has("--remove-location") && asked.Has("--keep-location"))
            throw new UsageException("Either --remove-location or --keep-location, not both.");
        var preferences = Preferences.Current;
        var options = new Options
        {
            MaxBytes = asked.Get("--fit") is { } fit ? ByteSize.Parse(fit) ?? throw new UsageException("--fit needs a size, such as 10MB.") : null,
            MaxPixels = asked.Number("--size", 16, 30_000),
            Fps = asked.Number("--fps", 1, 240),
            SoundBitrate = asked.Number("--sound-bitrate", 8, 640),
            RemoveLocation = asked.Has("--remove-location") || preferences.RemoveLocation && !asked.Has("--keep-location"),
            RemoveDetails = asked.Has("--remove-details"),
            RemoveSound = asked.Has("--no-sound"),
            OnePdf = !asked.Has("--separate-pdfs"),
            Goal = asked.Has("--as-is") ? VideoGoal.KeepAsIs : VideoGoal.PlaysEverywhere,
            Codec = asked.Get("--codec") switch { "h264" => VideoCodec.H264, "h265" => VideoCodec.H265, "av1" => VideoCodec.Av1, "vp9" => VideoCodec.Vp9, _ => VideoCodec.Auto },
            GraphicsCard = asked.Get("--graphics") switch { "auto" => GraphicsCard.Auto, "never" => GraphicsCard.Never, "always" => GraphicsCard.Always, _ => preferences.UseGraphicsCard ? GraphicsCard.Auto : GraphicsCard.Never },
        };
        return asked.Get("--quality")?.ToLowerInvariant() switch
        {
            null or "good" => options,
            "small" => options with { Quality = Quality.Small },
            "best" => options with { Quality = Quality.Best },
            var number when int.TryParse(number, out int exact) && exact is >= 1 and <= 100 => options with { ExactQuality = exact },
            _ => throw new UsageException("--quality can be small, good, best or a number from 1 to 100."),
        };
    }

    /// <summary>The command that does the same as the window would.</summary>
    internal static string Write(IReadOnlyList<Source> sources, Format target, Options options, Preferences preferences)
    {
        const int many = 20;
        var words = new List<string> { "oddconverter" };
        var single = sources.Where(source => source.Root is null).ToList();
        words.AddRange(sources.Select(source => source.Root).OfType<string>().Distinct().Select(Quoted));
        // The list of them would be longer than some terminals allow.
        words.AddRange(single.GroupBy(source => (Path.GetDirectoryName(source.Path), Path.GetExtension(source.Path))).SelectMany(same => same.Count() > many ? [Quoted(Path.Combine(same.Key.Item1!, "*" + same.Key.Item2))] : same.Select(source => Quoted(source.Path))));
        words.AddRange(["--to", target.Id]);
        void Add(bool when, params string[] more) => words.AddRange(when ? more : []);
        Add(options.Folder is not null, "--output", Quoted(options.Folder + (options.Folder is { } folder && !Path.EndsInDirectorySeparator(folder) ? "/" : "")));
        Add(options.MaxBytes is not null, "--fit", options.MaxBytes + "B");
        Add(options.ExactQuality is not null || options.Quality != Quality.Good, "--quality", options.ExactQuality?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? options.Quality.ToString().ToLowerInvariant());
        Add(options.MaxPixels is not null, "--size", $"{options.MaxPixels}");
        Add(options.RemoveLocation, "--remove-location");
        Add(!options.RemoveLocation && preferences.RemoveLocation, "--keep-location");
        Add(options.RemoveDetails, "--remove-details");
        Add(!options.OnePdf && target == Formats.Pdf, "--separate-pdfs");
        Add(options.Goal == VideoGoal.KeepAsIs, "--as-is");
        Add(options.Codec != VideoCodec.Auto, "--codec", options.Codec.ToString().ToLowerInvariant());
        Add(options.Fps is not null, "--fps", FormattableString.Invariant($"{options.Fps}"));
        Add(options.RemoveSound, "--no-sound");
        Add(options.SoundBitrate is not null, "--sound-bitrate", $"{options.SoundBitrate}");
        return string.Join(' ', words);
    }

    /// <summary>For PowerShell and cmd on Windows, and for every shell on the others.</summary>
    private static string Quoted(string path) =>
        !OperatingSystem.IsWindows() ? "'" + path.Replace("'", "'\\''", StringComparison.Ordinal) + "'"
        : path.AsSpan().IndexOfAny('$', '`') >= 0 ? "'" + path.Replace("'", "''", StringComparison.Ordinal) + "'"
        : $"\"{path}\"";

    private static Format Makes(string name) => Formats.Find(name) is { Writes: true } format ? format : throw new UsageException($"OddConverter can't make {name} files. \"oddconverter formats\" shows what it can make.");

    /// <summary>A folder, or a file when it ends like one.</summary>
    private static (Options, Format?) PlaceFor(string output, Options options, Format? target)
    {
        string extension = Path.GetExtension(output).TrimStart('.');
        bool isFolder = Path.EndsInDirectorySeparator(output) || output.EndsWith('/') || Directory.Exists(output) || extension.Length is 0 or > 5 || !extension.All(char.IsAsciiLetterOrDigit) || !extension.Any(char.IsAsciiLetter);
        string full = Path.GetFullPath(output);
        if (isFolder)
            return (options with { Folder = full }, target);
        if (Formats.Find(extension) is not { Writes: true } made)
            throw new UsageException($"OddConverter can't make {extension} files. If {output} is a folder, end it with /.");
        if (target is not null && target != made)
            throw new UsageException($"{output} would be {made.Name}, but --to says {target.Name}.");
        return (options with { Folder = Path.GetDirectoryName(full), FileName = Path.GetFileName(full) }, made);
    }

    private static void CheckPlace(List<Job> jobs, Options options, Terminal terminal, bool toPipe)
    {
        if (jobs.Count > 1 && (toPipe || options.FileName is not null) && !jobs.TrueForAll(job => job.IsPageOfOnePdf))
            throw new UsageException($"{jobs.Count} files can't all go into one. Use a folder for --output.");
        if (toPipe && terminal.ShowsOut && jobs.Count > 0 && !IsText(jobs[0].Target))
            throw new UsageException($"{jobs[0].Target.Name} files are no text to read here. Use --output, or send it on with > or |.");
        if (options.FileName is not { } name || jobs.Count == 0 || Path.Combine(options.Folder!, name) is var path && !File.Exists(path))
            return;
        if (jobs.Exists(job => job.Source.Path.Equals(path, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
            throw new UsageException($"{name} is the original, and originals are never changed. Choose another name.");
        if (options.Replace is null)
            throw new UsageException($"There is a file {name} already. --yes replaces it.");
    }

    private static bool IsText(Format format) => format.Kind is Kind.Data or Kind.Subtitles || format == Formats.Csv || format == Formats.Tsv || format == Formats.Html || format == Formats.Text;

    private static async Task<string> ReceiveAsync(string? kind, TemporaryFolder folder, Terminal terminal, CancellationToken stop)
    {
        var format = kind is null ? null : Formats.Find(kind) ?? throw new UsageException($"OddConverter doesn't know {kind} files. \"oddconverter formats\" shows what it knows.");
        if (terminal.In is not { } open)
            throw new UsageException("Nothing comes through a pipe. For example: oddconverter - --to jpg < photo.heic > photo.jpg");
        string path = Path.Combine(folder.Path, "pipe" + format?.Extension);
        // Waiting for a pipe can't be stopped, so nobody waits for that.
        await Task.Run(async () =>
        {
            await using var from = open();
            await using var to = File.Create(path);
            await from.CopyToAsync(to, stop).ConfigureAwait(false);
        }, stop).WaitAsync(stop).ConfigureAwait(false);
        return path;
    }

    /// <summary>Converts, and tells about it as it goes.</summary>
    /// <returns>What was made of each.</returns>
    private static async Task<Dictionary<Job, IReadOnlyList<string>>> RunAsync(List<Job> jobs, Terminal terminal, bool quiet, bool json, bool toPipe, CancellationToken stop)
    {
        var results = jobs.ToDictionary(job => job, _ => (IReadOnlyList<string>)[]);
        if (jobs.Count == 0)
            return results;
        var gate = new object();
        var told = new HashSet<string>();
        int finished = 0, shown = 0;
        bool saidFfmpeg = false;
        using var reader = CancellationTokenSource.CreateLinkedTokenSource(stop); // who reads the answer may leave, like "head"
        using (jobs.Count > 10 || jobs.Exists(job => job.IsHeavy) ? StayAwake.While() : null)
        {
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
                    Tell(job);
                }
            }, done =>
            {
                lock (gate)
                {
                    if (!saidFfmpeg && !quiet && !terminal.ShowsErrors)
                        terminal.Errors.WriteLine($"Getting FFmpeg, {Ffmpeg.DownloadMegabytes} MB, only this once.");
                    saidFfmpeg = true;
                    Show($"Getting FFmpeg, {Ffmpeg.DownloadMegabytes} MB, only this once: {done * 100:0}%");
                }
            }, reader.Token).ConfigureAwait(false);
        }

        Clear();
        if (toPipe && results.Values.FirstOrDefault(files => files.Count > 0) is { } whole)
        {
            await using var from = File.OpenRead(whole[0]);
            await using var to = terminal.OutBytes!();
            await from.CopyToAsync(to, stop).ConfigureAwait(false);
        }

        if (reader.IsCancellationRequested)
            terminal.Errors.WriteLine($"Stopped. Nothing half finished is left. {jobs.Count(job => job.State == State.Done)} of {jobs.Count} were done.");
        return results;

        void Tell(Job job)
        {
            string name = toPipe && job.Source.Name.StartsWith("pipe", StringComparison.Ordinal) ? "-" : Near(job.Source.Path);
            switch (job.State)
            {
                case State.Failed:
                    terminal.Errors.WriteLine($"{name}: {job.Message}");
                    return;
                case State.Skipped:
                    // Whoever names a file wants to have it, even if it was right before.
                    if (toPipe)
                        results[job] = [job.Source.Path];
                    else if (job.Options.FileName is not null)
                        results[job] = [Copy(job)];
                    else if (!quiet)
                        terminal.Errors.WriteLine($"{name}: {job.Message}");
                    break;
                case State.Done:
                    if (toPipe && job.Files.Count > 1)
                    {
                        (job.State, job.Message) = (State.Failed, new("It became {0} files, so they can't go into one. Use a folder for --output.", job.Files.Count));
                        terminal.Errors.WriteLine($"{name}: {job.Message}");
                        return;
                    }

                    results[job] = job.Files;
                    if (job.Message is { } note && (note.IsLoss || !quiet && !json && !toPipe && job.IsPageOfOnePdf == false && !terminal.ShowsOut))
                        terminal.Errors.WriteLine($"{name}: {note}");
                    break;
            }

            if (results[job].Count == 0 || quiet || json || toPipe)
                return;
            string made = results[job].Count > 1 ? Path.GetDirectoryName(results[job][0])! : results[job][0];
            if (!told.Add(made))
                return;
            // People also want to know how large it is. Programs want the name and nothing else.
            Say(!terminal.ShowsOut ? Near(made) : job.IsPageOfOnePdf ? $"{Near(made)}  {ByteSize.Show(job.ResultSize)}" : $"{Near(made)}  {ByteSize.Show(job.Source.Size)} → {ByteSize.Show(job.ResultSize)}{(job.Message is { IsLoss: false } more ? $"  ({more})" : "")}");
        }

        void Say(string line)
        {
            try { terminal.Out.WriteLine(line); }
            catch (IOException) { reader.Cancel(); }
        }

        string Copy(Job job)
        {
            using var file = new SafeFile(job.Options.Folder!, job.Target.Extension);
            File.Copy(job.Source.Path, file.Path, overwrite: true);
            return file.Keep(job.Source, job.Options, job.Target.Extension, stop);
        }

        void Show(string text)
        {
            if (!terminal.ShowsErrors || quiet)
                return;
            text = text.Length > 78 ? text[..78] : text;
            terminal.Errors.Write("\r" + text.PadRight(shown));
            shown = text.Length;
        }

        void Clear()
        {
            if (shown > 0)
                terminal.Errors.Write("\r" + new string(' ', shown) + "\r");
            shown = 0;
        }
    }

    /// <summary>The name a result would get, as far as anyone can tell without making it.</summary>
    private static string PlannedFor(Job job, List<Job> jobs)
    {
        var (folder, name) = job.IsPageOfOnePdf ? PdfWriter.PlaceFor([.. jobs.Where(other => other.IsPageOfOnePdf)]) : (Conversion.FolderOf(job.Source, job.Options), job.Options.NameFor(job.Source));
        string extension = job.Options.FileName is { } own ? Path.GetExtension(own) : job.Target.Extension;
        string path = Path.Combine(folder, name + extension);
        for (int number = 2; job.Options.Replace is null && Path.Exists(path) || path.Equals(job.Source.Path, StringComparison.OrdinalIgnoreCase); number++)
            path = Path.Combine(folder, $"{name} ({number}){extension}");
        return path;
    }

    private static void WriteJson(List<Job> jobs, Dictionary<Job, IReadOnlyList<string>> results, List<Refused> refused, bool isDry, Terminal terminal)
    {
        string StateOf(Job job) => isDry ? "planned" : job.State switch { State.Done => "converted", State.Skipped => "unchanged", State.Failed => "failed", _ => "stopped" };
        var files = new JsonArray();
        foreach (var job in jobs)
        {
            var one = new JsonObject
            {
                ["source"] = job.Source.Path,
                ["from"] = job.Source.Format.Id,
                ["to"] = job.Target.Id,
                ["state"] = StateOf(job),
                ["files"] = new JsonArray([.. results[job].Select(file => (JsonNode)file)]),
                ["sourceSize"] = job.Source.Size,
                ["size"] = job.ResultSize,
            };
            if (job.Message is { } message)
            {
                one["message"] = message.ToString();
                if (job.State == State.Failed)
                    one["problem"] = CodeOf(message);
                else
                    one["isLoss"] = message.IsLoss;
            }

            files.Add(one);
        }

        foreach (var (path, reason) in refused)
            files.Add(new JsonObject { ["source"] = path, ["state"] = "failed", ["files"] = new JsonArray(), ["message"] = reason.ToString(), ["problem"] = CodeOf(reason) });
        int Count(string state) => jobs.Count(job => StateOf(job) == state);
        terminal.Out.WriteLine(new JsonObject
        {
            ["converted"] = Count("converted"), ["unchanged"] = Count("unchanged"), ["failed"] = Count("failed") + refused.Count, ["stopped"] = Count("stopped"), ["planned"] = Count("planned"),
            ["files"] = files,
        }.ToJsonString(Readable));
    }

    /// <summary>For programs, which can't rely on a sentence.</summary>
    internal static string CodeOf(Message problem) => problem switch
    {
        _ when problem == Problems.Damaged => "damaged",
        _ when problem == Problems.Empty => "empty",
        _ when problem == Problems.Full => "disk-full",
        _ when problem == Problems.InUse => "in-use",
        _ when problem == Problems.Missing || problem == NoSuch => "missing",
        _ when problem == Problems.NoAccess => "no-access",
        _ when problem == Problems.NoSaving => "cannot-save",
        _ when problem == Problems.TooSmall || problem.Text.StartsWith("It would be", StringComparison.Ordinal) => "cannot-fit",
        _ when problem == Problems.Unknown => "unknown-format",
        _ when problem.Text.Contains("can't become", StringComparison.Ordinal) || problem.Text.EndsWith("already.", StringComparison.Ordinal) => "cannot-become",
        _ => "other",
    };

    private static string Near(string path) => Path.GetRelativePath(Environment.CurrentDirectory, path) is var near && near.StartsWith("..", StringComparison.Ordinal) ? path : near;

    /// <summary>Windows leaves *.jpg to the programs, and so does every shell when it is quoted. ** is any number of folders.</summary>
    private static IEnumerable<string> Expand(string word, List<Refused> refused)
    {
        if (word.IndexOfAny(['*', '?']) < 0 || !OperatingSystem.IsWindows() && Path.Exists(word))
            return [word];
        string pattern = OperatingSystem.IsWindows() ? word.Replace('/', '\\') : word;
        string root = Path.GetPathRoot(pattern)!;
        var parts = pattern[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        IEnumerable<string> folders = [root];
        var how = new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true };
        foreach (var part in parts[..^1])
            folders = part == "**" ? folders.SelectMany(folder => Folders(folder, "*", new EnumerationOptions { AttributesToSkip = how.AttributesToSkip | FileAttributes.ReparsePoint, IgnoreInaccessible = true, RecurseSubdirectories = true }).Prepend(folder))
                : part.IndexOfAny(['*', '?']) < 0 ? folders.Select(folder => Path.Combine(folder, part))
                : folders.SelectMany(folder => Folders(folder, part, how));
        var found = folders.Where(folder => folder.Length == 0 || Directory.Exists(folder)).SelectMany(folder => Directory.EnumerateFiles(folder.Length == 0 ? "." : folder, parts[^1], how).Select(file => folder.Length == 0 ? file[2..] : file)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (found.Count == 0)
            refused.Add(new(word, NoSuch));
        return found;

        static IEnumerable<string> Folders(string folder, string name, EnumerationOptions how) =>
            folder.Length > 0 && !Directory.Exists(folder) ? [] : Directory.EnumerateDirectories(folder.Length == 0 ? "." : folder, name, how).Select(found => folder.Length == 0 ? found[2..] : found);
    }

    private static Task<int> ShowFormatsAsync(Asked asked, Terminal terminal, CancellationToken stop)
    {
        var kinds = Formats.All.Where(format => format != Formats.Text && format != Formats.Html || format.Writes).GroupBy(format => format.Kind);
        if (asked.Words.Count > 0)
            return Task.FromResult(ShowTargets(asked, terminal, stop));
        if (asked.Has("--json"))
        {
            var all = new JsonArray();
            foreach (var format in Formats.All)
                all.Add(new JsonObject { ["id"] = format.Id, ["name"] = format.Name, ["kind"] = format.Kind.ToString().ToLowerInvariant(), ["extensions"] = new JsonArray([.. format.Extensions.Select(extension => (JsonNode)extension)]), ["reads"] = format != Formats.Text && format != Formats.Html, ["makes"] = format.Writes });
            terminal.Out.WriteLine(all.ToJsonString(Readable));
            return Task.FromResult(Done);
        }

        foreach (var kind in kinds)
        {
            terminal.Out.WriteLine(kind.Key switch { Kind.Picture => "Pictures", Kind.Table => "Tables", Kind.Document => "Documents", _ => kind.Key.ToString() });
            terminal.Out.WriteLine("  Reads   " + string.Join(", ", kind.Where(format => format != Formats.Text && format != Formats.Html).Select(format => format.Name)));
            terminal.Out.WriteLine("  Makes   " + string.Join(", ", kind.Where(format => format.Writes).Select(format => format.Name)));
        }

        return Task.FromResult(Done);
    }

    /// <summary>What these files really are, and what each can become, the most likely first.</summary>
    private static int ShowTargets(Asked asked, Terminal terminal, CancellationToken stop)
    {
        var refused = new List<Refused>();
        var sources = Source.Find(asked.Words.SelectMany(word => Expand(word, refused)).ToList(), (path, reason) => refused.Add(new(path, reason == Problems.Missing ? NoSuch : reason)), stop: stop).ToList();
        if (asked.Has("--json"))
            terminal.Out.WriteLine(new JsonArray([.. sources.Select(source => (JsonNode)new JsonObject { ["source"] = source.Path, ["format"] = source.Format.Id, ["size"] = source.Size, ["isAnimated"] = source.IsAnimated, ["targets"] = new JsonArray([.. Formats.TargetsOf(source).Select(format => (JsonNode)format.Id)]) })]).ToJsonString(Readable));
        else
            foreach (var source in sources)
                terminal.Out.WriteLine($"{Near(source.Path)}: {source.Format.Name} → {string.Join(", ", Formats.TargetsOf(source).Select(format => format.Id))}");
        foreach (var (path, reason) in refused)
            terminal.Errors.WriteLine($"{path}: {reason}");
        return refused.Count > 0 || sources.Count == 0 ? NotAll : Done;
    }
}
