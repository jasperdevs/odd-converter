using Odd.Commands;
using OddConverter.Services;

namespace OddConverter.Engine;

internal static partial class Commands
{
    private static readonly Message NoSuch = "There is no such file or folder.";

    private static async Task ConvertAsync(Run run, AskApp app)
    {
        Preferences.Load();
        var options = OptionsOf(run);
        bool json = run.Has(Option.Json), isDry = run.Has(Option.DryRun);
        var target = run.Value("--to") is { } to ? Makes(to) : run.Value("--preset") is { } preset ? PresetNamed(preset).Target : null;

        // Where from, and where to
        var words = run.Files();
        bool fromPipe = words.Contains("-");
        if (fromPipe && words.Count > 1)
            throw new Mistake("Only one file fits through a pipe, so - has to be the only one.");
        string? output = run.Value("--output");
        bool toPipe = output == "-" || output is null && fromPipe;
        if (toPipe && (json || isDry))
            throw new Mistake($"The new file goes to the normal output, so {(json ? "--json" : "--dry-run")} needs another --output.");
        using var temporary = fromPipe || toPipe ? new TemporaryFolder() : null;
        if (toPipe)
            options = options with { Folder = Path.Combine(temporary!.Path, "out"), KeepDates = false };
        else if (output is not null)
            (options, target) = PlaceFor(output, options, target);

        var paths = fromPipe ? [await ReceiveAsync(run, temporary!).ConfigureAwait(false)] : words;
        // Everything that one pattern found, in the order of a folder.
        if (!fromPipe && run.Words is [var pattern] && pattern.AsSpan().IndexOfAny('*', '?') >= 0)
            paths = [.. paths.Order(NaturalOrder.Default)];
        var sources = Source.Find(paths, (path, reason) => Refuse(path, fromPipe && reason == Problems.Unknown ? "What this is can't be seen. Say it with --from, such as --from csv." : reason == Problems.Missing ? NoSuch : reason), !run.Has("--no-subfolders"), run.Stop).ToList();

        // In a mix, what has the wanted format already is fine.
        bool isMix = sources.Any(source => source.Root is not null) || target is not null && sources.Any(source => source.Format != target);
        var replacing = new Replacing(sources.Select(source => source.Path));
        options = options with { LeaveSame = isMix, Replace = run.Has(Option.Yes) ? replacing : null };
        List<Job> JobsFor(Options with, Action<string, Message> refuse)
        {
            var jobs = new List<Job>();
            foreach (var source in sources)
            {
                var targets = Formats.TargetsOf(source);
                var its = target ?? targets[0];
                if (targets.Contains(its) || source.Format == its && isMix)
                    jobs.Add(new Job(source, its, with with { Number = jobs.Count + 1, Count = sources.Count }));
                else if (source.Root is null)
                    refuse(source.Path, source.Format == its ? new("It is {0} already.", its.Name) : new Message("{0} can't become {1}.", source.Format.Name, its.Name));
            }

            return jobs;
        }

        bool refusedAny = false;
        var jobs = JobsFor(options, (path, reason) => { refusedAny = true; Refuse(path, reason); });
        if (!isDry && CheckPlace(jobs, options, run, toPipe) && options.Replace is null)
            jobs = JobsFor(options with { Replace = replacing }, (_, _) => { });
        if (jobs.Find(job => job.Target.Kind == Kind.Video && !Media.CanHold(job.Target, options.Codec)) is { } wrong)
            throw new Mistake($"{wrong.Target.Name} files can't have {run.Value("--codec")}. {(wrong.Target == Formats.WebM ? "Use vp9 or av1" : "Use h264 or h265")}, or another format.");
        if (jobs.Count == 0)
        {
            if (sources.Count == 0 && paths.Any(Directory.Exists))
                throw new NotDone("There is nothing in there that OddConverter can convert.");
            if (sources.Count > 0 && !refusedAny)
                throw new NotDone($"Nothing in there can become {target!.Name}.");
            return;
        }

        if (run.Has("--estimate"))
        {
            if (jobs.Exists(job => job.NeedsFfmpeg) && !Ffmpeg.IsReady)
                await Ffmpeg.Part.GetAsync(done => run.Progress((long)(done * 1000), 1000, $"Getting {Ffmpeg.Part.Name}, {Ffmpeg.Part.Megabytes} MB, only this once"), run.Stop).ConfigureAwait(false);
            // Videos and sounds that become one have one size.
            if (jobs.Count > 1 && jobs.TrueForAll(job => job.IsPart && job.Target.Kind is Kind.Video or Kind.Sound))
            {
                var (whole, problems) = await Preview.JoinedAsync(jobs, run.Stop).ConfigureAwait(false);
                foreach (var (job, reason) in problems)
                    Failed(run, job.Source.Path, reason, job);
                if (whole is not { Problem: null } all)
                    Failed(run, jobs[0].Source.Path, whole?.Problem ?? "Nobody can tell before it is done.", jobs[0]);
                else
                    run.Result(new(jobs[0].Source.Path, "estimated") { From = jobs[0].Source.Format.Id, To = jobs[0].Target.Id, Bytes = all.Bytes, IsExact = all.IsExact }, Plain.Result, _ => $"{Conversion.NameOfAll(jobs)}{jobs[0].Target.Extension}: {ByteSize.Show(jobs.Sum(job => job.Source.Size))} → about {ByteSize.Show(all.Bytes)}");
                return;
            }

            foreach (var job in jobs)
            {
                if (await Preview.SizeAsync(job.Source, job.Target, job.Options, run.Stop).ConfigureAwait(false) is not { Problem: null } size)
                    Failed(run, job.Source.Path, "Nobody can tell before it is done.", job);
                else
                    run.Result(new(job.Source.Path, "estimated") { From = job.Source.Format.Id, To = job.Target.Id, Bytes = size.Bytes, IsExact = size.IsExact }, Plain.Result, one => $"{one.File}: {ByteSize.Show(job.Source.Size)} → {(size.IsExact ? "" : "about ")}{ByteSize.Show(size.Bytes)}");
            }

            return;
        }

        if (isDry)
        {
            var planned = new HashSet<string>(OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
            foreach (var job in jobs)
                run.Result(new(job.Source.Path, "planned") { From = job.Source.Format.Id, To = job.Target.Id, Output = PlannedFor(job, jobs, planned) }, Plain.Result, one => $"{one.File} → {one.Output}");
            return;
        }

        var made = await RunAsync(jobs, run, toPipe, fromPipe).ConfigureAwait(false);
        if (run.Has("--show") && made is not null)
            await app(["show", made], run.Stop).ConfigureAwait(false);

        void Refuse(string path, Message reason) => Failed(run, fromPipe ? "-" : path, reason);
    }

    /// <summary>For people on the error output, and with --json for programs too.</summary>
    private static void Failed(Run run, string path, Message reason, Job? job = null)
    {
        if (run.Has(Option.Json))
            run.Result(new(path, "failed") { From = job?.Source.Format.Id, To = job?.Target.Id, Error = CodeOf(reason), Message = reason.ToString() }, Plain.Result, _ => "");
        run.Fail(path.Length == 0 ? "\"\"" : path, reason.ToString());
    }

    private static Options OptionsOf(Run run)
    {
        if (run.Has("--as-is") && new[] { "--fit", "--quality", "--size", "--codec", "--fps", "--crop", "--mirror", "--draw-subtitles" }.FirstOrDefault(run.Has) is { } other)
            throw new Mistake($"--as-is changes nothing about the video, so it can't be used with {other}.");
        if (run.Has("--remove-location") && run.Has("--keep-location"))
            throw new Mistake("Either --remove-location or --keep-location, not both.");
        if (run.Has("--join") && run.Has("--separate-pdfs"))
            throw new Mistake("Either --join or --separate-pdfs, not both.");
        var preferences = Preferences.Current;
        var preset = run.Value("--preset") is { } wanted ? PresetNamed(wanted) : null;
        // Where the app saves is its own business. Here it is --output.
        var options = (preset?.ToOptions(preferences, KindOf(preset.For), false) ?? new Options()) with { Folder = null, NamePattern = null, SkipExisting = run.Has("--skip-existing"), LeaveSame = false };
        if (run.Size("--fit") is { } most)
            options = options with { MaxBytes = most };
        if (run.Value("--size") is { } size)
            options = Choices.TryReadSide(size, out int? pixels, out double? share) ? options with { MaxPixels = pixels, Share = share } : throw new Mistake("--size can be a number from 16 to 30000, or a share such as 50%.");
        options = options with
        {
            Fps = run.Number("--fps", 1, 240) ?? options.Fps,
            SoundBitrate = run.Number("--sound-bitrate", 8, 640) ?? options.SoundBitrate,
            RemoveLocation = run.Has("--remove-location") || (preset is null ? preferences.RemoveLocation : options.RemoveLocation) && !run.Has("--keep-location"),
            RemoveDetails = run.Has("--remove-details") || options.RemoveDetails,
            RemoveSound = run.Has("--no-sound") || options.RemoveSound,
            EvenVolume = run.Has("--even-volume") || options.EvenVolume,
            Louder = (int?)run.Number("--louder", 1, 30) ?? options.Louder,
            DrawSubtitles = run.Has("--draw-subtitles") || options.DrawSubtitles,
            OnePdf = !run.Has("--separate-pdfs") && options.OnePdf,
            Join = run.Has("--join") || options.Join,
            Goal = run.Has("--as-is") ? VideoGoal.KeepAsIs : options.Goal,
            Codec = run.Value("--codec") switch { "h264" => VideoCodec.H264, "h265" => VideoCodec.H265, "av1" => VideoCodec.Av1, "vp9" => VideoCodec.Vp9, _ => options.Codec },
            GraphicsCard = run.Value("--graphics") switch { "auto" => GraphicsCard.Auto, "never" => GraphicsCard.Never, "always" => GraphicsCard.Always, _ => preferences.UseGraphicsCard ? GraphicsCard.Auto : GraphicsCard.Never },
            Edit = EditOf(run),
            Pages = run.Value("--pages") is not { } pages ? null : PdfReader.Ranges(pages) is null ? throw new Mistake("--pages can be like 1-3, 7 or 5-.") : pages,
            NamePattern = run.Value("--name") is not { } pattern ? null : Names.Check(pattern) is { } wrong ? throw new Mistake(wrong.ToString()) : pattern,
        };
        return run.Value("--quality")?.ToLowerInvariant() switch
        {
            // Who only wants to have the location out of a JPG doesn't want another picture.
            null => preset is null && options.MaxBytes is null ? options with { KeepPicture = options.RemoveLocation || options.RemoveDetails } : options,
            "same" => options with { Quality = Quality.Best, ExactQuality = null, KeepPicture = true },
            "good" => options with { Quality = Quality.Good, ExactQuality = null },
            "small" => options with { Quality = Quality.Small, ExactQuality = null },
            "best" => options with { Quality = Quality.Best, ExactQuality = null },
            var number when int.TryParse(number, out int exact) && exact is >= 1 and <= 100 => options with { ExactQuality = exact },
            _ => throw new Mistake("--quality can be small, good, best, same or a number from 1 to 100."),
        };
    }

    private static Edit EditOf(Run run)
    {
        TimeSpan? Time(string name) => run.Value(name) is not { } text ? null : Edit.ParseTime(text) ?? throw new Mistake($"{name} can be like 1:23, 0:05.5 or 83.");
        var edit = new Edit
        {
            Start = Time("--start") ?? TimeSpan.Zero,
            End = Time("--end"),
            Turn = run.Value("--turn") switch { "right" => 90, "left" => 270, "half" => 180, _ => 0 },
            Mirror = run.Has("--mirror"),
            Crop = run.Value("--crop") is not { } crop ? null : Crop.Parse(crop) ?? throw new Mistake("--crop can be a shape such as 16:9, or a part such as 800x600+100+50, which is 800 wide, 600 high, 100 from the left and 50 from the top."),
        };
        return edit.End <= edit.Start ? throw new Mistake("--end has to be after --start.") : edit;
    }

    // Presets of their own

    private static Kind KindOf(string key) => key switch { "animation" => Kind.Picture, _ when Enum.TryParse<Kind>(key, ignoreCase: true, out var kind) => kind, _ => Kind.Document };

    private static Choices PresetNamed(string name) => Preferences.Current.Presets.Find(preset => name.Equals(preset.Name, StringComparison.OrdinalIgnoreCase)) ?? throw new Mistake($"There is no preset {name}. \"oddconverter presets\" shows all of them.");

    private static Task PresetsAsync(Run run)
    {
        Preferences.Load();
        if (run.Value("--remove") is { } old)
        {
            var preset = PresetNamed(old);
            Save(preferences => preferences.Presets.Remove(preset));
        }
        else if (run.Value("--add") is { } name)
        {
            var target = Makes(run.Value("--to") ?? throw new Mistake("What should it make? Say it with --to, such as --to jpg."));
            string? quality = run.Value("--quality"), size = run.Value("--size");
            if (size is not null && !Choices.TryReadSide(size, out _, out _))
                throw new Mistake("--size can be a number from 16 to 30000, or a share such as 50%.");
            int? exact = int.TryParse(quality, out int number) && number is >= 1 and <= 100 ? number : null;
            if (quality is not (null or "small" or "good" or "best") && exact is null)
                throw new Mistake("--quality can be small, good, best or a number from 1 to 100.");
            var fit = run.Size("--fit");
            var preset = new Choices
            {
                Name = name, To = target.Id, For = target.Kind.ToString().ToLowerInvariant(), Side = size, Quality = exact, Size = fit is null ? new Choices().Size : run.Value("--fit")!,
                Way = fit is not null ? Preset.Fit.Name : quality switch { "small" => Preset.Small.Name, "best" => Preset.Best.Name, _ => null },
            };
            Save(preferences =>
            {
                preferences.Presets.RemoveAll(other => name.Equals(other.Name, StringComparison.OrdinalIgnoreCase));
                preferences.Presets.Add(preset);
            });
        }
        else
        {
            foreach (var preset in Preferences.Current.Presets)
                run.Result(new(preset.Name!, Describe(preset)), Plain.NameAndValue, one => $"{one.Name}: {one.Value}");
        }

        return Task.CompletedTask;

        static void Save(Action<Preferences> change)
        {
            if (!Preferences.Change(change))
                throw new NotDone($"The settings could not be saved in {AppPaths.Data}.");
        }
    }

    /// <summary>What a preset does, as options.</summary>
    private static string Describe(Choices preset) => string.Join(' ', WordsFor(preset.Target!, preset.ToOptions(new Preferences(), KindOf(preset.For), false), new Preferences()));

    /// <summary>The command that does the same as the window would.</summary>
    internal static string Write(IReadOnlyList<Source> sources, Format target, Options options, Preferences preferences)
    {
        const int many = 20;
        var words = new List<string>();
        var single = sources.Where(source => source.Root is null).ToList();
        words.AddRange(sources.Select(source => source.Root).OfType<string>().Distinct());
        // The list of them would be longer than some terminals allow.
        words.AddRange(single.GroupBy(source => (Path.GetDirectoryName(source.Path), Path.GetExtension(source.Path))).SelectMany(same => same.Count() > many ? [Path.Combine(same.Key.Item1!, "*" + same.Key.Item2)] : same.Select(source => source.Path)));
        words.AddRange(WordsFor(target, options, preferences));
        return Quoting.Line("oddconverter", words);
    }

    private static List<string> WordsFor(Format target, Options options, Preferences preferences)
    {
        List<string> words = ["--to", target.Id];
        void Add(bool when, params string[] more) => words.AddRange(when ? more : []);
        Add(options.Folder is not null, "--output", options.Folder + (options.Folder is { } folder && !Path.EndsInDirectorySeparator(folder) ? "/" : ""));
        Add(options.MaxBytes is not null, "--fit", options.MaxBytes + "B");
        Add(options.ExactQuality is not null || options.Quality != Quality.Good, "--quality", options.KeepPicture ? "same" : options.ExactQuality?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? options.Quality.ToString().ToLowerInvariant());
        Add(target == Formats.Jpg && options is { Quality: Quality.Good, ExactQuality: null, MaxBytes: null, KeepPicture: false, LeaveSame: false } && (options.RemoveLocation || options.RemoveDetails), "--quality", "good");
        Add(!options.KeepsSize, "--size", options.Share is { } share ? FormattableString.Invariant($"{share * 100:0.##}%") : $"{options.MaxPixels}");
        Add(options.RemoveLocation, "--remove-location");
        Add(!options.RemoveLocation && preferences.RemoveLocation, "--keep-location");
        Add(options.RemoveDetails, "--remove-details");
        Add(!options.OnePdf && target == Formats.Pdf, "--separate-pdfs");
        Add(options.Goal == VideoGoal.KeepAsIs, "--as-is");
        Add(options.Codec != VideoCodec.Auto, "--codec", options.Codec.ToString().ToLowerInvariant());
        Add(options.Fps is not null, "--fps", FormattableString.Invariant($"{options.Fps}"));
        Add(options.RemoveSound, "--no-sound");
        Add(options.SoundBitrate is not null, "--sound-bitrate", $"{options.SoundBitrate}");
        Add(options.EvenVolume, "--even-volume");
        Add(options.Louder > 0, "--louder", $"{options.Louder}");
        Add(options.DrawSubtitles, "--draw-subtitles");
        Add(options.Join, "--join");
        Add(options.Edit.Start > TimeSpan.Zero, "--start", Edit.Time(options.Edit.Start));
        Add(options.Edit.End is not null, "--end", Edit.Time(options.Edit.End ?? default));
        Add(options.Edit.Turn != 0, "--turn", options.Edit.Turn switch { 90 => "right", 270 => "left", _ => "half" });
        Add(options.Edit.Mirror, "--mirror");
        Add(options.Edit.Crop is not null, "--crop", $"{options.Edit.Crop}");
        Add(options.Pages is not null, "--pages", options.Pages ?? "");
        Add(options.NamePattern is not null, "--name", options.NamePattern ?? "");
        Add(options.SkipExisting, "--skip-existing");
        return words;
    }

    private static Format Makes(string name) => Formats.Find(name) is { Writes: true } format ? format : throw new Mistake($"OddConverter can't make {name} files. \"oddconverter formats\" shows what it can make.");

    /// <summary>A folder, or a file when it ends like one.</summary>
    private static (Options, Format?) PlaceFor(string output, Options options, Format? target)
    {
        string extension = Path.GetExtension(output).TrimStart('.');
        bool isFolder = Path.EndsInDirectorySeparator(output) || output.EndsWith('/') || Directory.Exists(output) || extension.Length is 0 or > 5 || !extension.All(char.IsAsciiLetterOrDigit) || !extension.Any(char.IsAsciiLetter);
        string full = Path.GetFullPath(output);
        if (isFolder)
            return (options with { Folder = full }, target);
        if (Formats.Find(extension) is not { Writes: true } made)
            throw new Mistake($"OddConverter can't make {extension} files. If {output} is a folder, end it with /.");
        if (target is not null && target != made)
            throw new Mistake($"{output} would be {made.Name}, but --to says {target.Name}.");
        return (options with { Folder = Path.GetDirectoryName(full), FileName = Path.GetFileName(full) }, made);
    }

    /// <returns>With leave to replace the file that is there, if someone gave it.</returns>
    private static bool CheckPlace(List<Job> jobs, Options options, Run run, bool toPipe)
    {
        if (jobs.Count > 1 && (toPipe || options.FileName is not null) && !jobs.TrueForAll(job => job.IsPart))
            throw new Mistake($"{jobs.Count} files can't all go into one. Use a folder for --output.");
        if (options.FileName is not { } name || jobs.Count == 0 || Path.Combine(options.Folder!, name) is var path && !File.Exists(path))
            return false;
        if (jobs.Exists(job => job.Source.Path.Equals(path, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase)))
            throw new Mistake($"{name} is the original, and originals are never changed. Choose another name.");
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly))
            throw new Mistake($"{path} is read-only, so it can't be replaced.");
        run.Confirm($"Replace {path}?");
        return true;
    }

    private static bool IsText(Format format) => format.Kind is Kind.Data or Kind.Subtitles || format == Formats.Csv || format == Formats.Tsv || format == Formats.Html || format == Formats.Text;

    private static async Task<string> ReceiveAsync(Run run, TemporaryFolder folder)
    {
        var format = run.Value("--from") is not { } kind ? null : Formats.Find(kind) ?? throw new Mistake($"OddConverter doesn't know {kind} files. \"oddconverter formats\" shows what it knows.");
        string path = Path.Combine(folder.Path, "pipe" + format?.Extension);
        // Waiting for a pipe can't be stopped, so nobody waits for that.
        await Task.Run(async () =>
        {
            await using var from = run.OpenRead("-");
            await using var to = File.Create(path);
            await from.CopyToAsync(to, run.Stop).ConfigureAwait(false);
        }, run.Stop).WaitAsync(run.Stop).ConfigureAwait(false);
        return path;
    }

    /// <summary>Converts, and tells about it as it goes.</summary>
    /// <returns>The first new file.</returns>
    private static async Task<string?> RunAsync(List<Job> jobs, Run run, bool toPipe, bool fromPipe)
    {
        if (toPipe && !IsText(jobs[0].Target) && run.IsForPeople())
            throw new Mistake($"{jobs[0].Target.Name} files are no text to read here. Use --output, or send it on with > or |.");
        var told = new HashSet<string>();
        var gate = new Lock();
        int finished = 0;
        long before = 0, after = 0;
        string? first = null, whole = null;
        using (jobs.Count > 10 || jobs.Exists(job => job.IsHeavy) ? StayAwake.While() : null)
        {
            await Conversion.RunAsync(jobs, job =>
            {
                lock (gate)
                {
                    if (job.State != State.Working)
                    {
                        finished++;
                        Tell(job);
                    }

                    run.Progress((long)((finished + (job.State == State.Working ? job.Progress : 0)) * 1000), jobs.Count * 1000L, jobs.Count > 1 ? $"{finished} of {jobs.Count}  {job.Source.Name}" : job.Source.Name);
                }
            }, (part, done) => run.Progress((long)(done * 1000), 1000, $"Getting {part.Name}, {part.Megabytes} MB, only this once"), run.Stop).ConfigureAwait(false);
        }

        if (run.Stop.IsCancellationRequested && jobs.Count > 1)
            run.Note($"{jobs.Count(job => job.State == State.Done)} of {jobs.Count} files are done.");
        run.Stop.ThrowIfCancellationRequested();
        if (whole is not null)
            await SendAsync(whole, jobs[0].Target, run).ConfigureAwait(false);
        else if (told.Count > 0)
            run.Note($"{(told.Count == 1 ? "1 new file" : $"{told.Count} new files")}, {ByteSize.Show(before)} → {ByteSize.Show(after)}.");
        return first;

        void Tell(Job job)
        {
            string name = fromPipe ? "-" : job.Source.Path;
            IReadOnlyList<string> files = job.State switch
            {
                State.Done => job.Files,
                // Whoever names a file wants to have it, even if it was right before.
                State.Skipped when toPipe => [job.Source.Path],
                State.Skipped when job.Options.FileName is not null => [Copy(job)],
                _ => [],
            };
            if (job.State == State.Failed)
            {
                Failed(run, name, job.Message!, job);
                return;
            }

            if (toPipe)
            {
                if (files.Count > 1)
                    Failed(run, name, new("It became {0} files, so they can't go into one. Use a folder for --output.", files.Count));
                else
                    whole = files.FirstOrDefault();
            }
            else
            {
                var result = new Result(name, job.State == State.Skipped ? "unchanged" : "converted") { From = job.Source.Format.Id, To = job.Target.Id, Message = job.Message?.ToString(), IsLoss = job.Message is null ? null : job.Message.IsLoss };
                if (files.Count == 0 && run.Has(Option.Json))
                    run.Result(result, Plain.Result, _ => "");
                before += files.Count > 0 ? job.Source.Size : 0;
                foreach (var file in files)
                {
                    // Every page of a PDF names it, and people want to see it once.
                    long size = new FileInfo(file).Length;
                    bool isNew = told.Add(file);
                    if (isNew || run.Has(Option.Json))
                        run.Result(result with { Output = file, Bytes = size }, Plain.Result, one => one.Output!);
                    after += isNew ? size : 0;
                    first ??= file;
                }

                run.Out.Flush(); // the next program can begin with it
            }

            if (job.Message is { } note && (files.Count == 0 || note.IsLoss || !toPipe && !job.IsPart))
                run.Note($"{name}: {note}");
        }

        string Copy(Job job)
        {
            using var file = new SafeFile(job.Options.Folder!, job.Target.Extension);
            File.Copy(job.Source.Path, file.Path, overwrite: true);
            return file.Keep(job.Source, job.Options, job.Target.Extension, run.Stop);
        }
    }

    /// <summary>Through the pipe. Text can be read right here too.</summary>
    private static async Task SendAsync(string path, Format format, Run run)
    {
        try
        {
            await run.SaveAsync("-", async to =>
            {
                await using var from = File.OpenRead(path);
                await from.CopyToAsync(to, run.Stop).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (Mistake) when (IsText(format))
        {
            run.Out.WriteLine((await File.ReadAllTextAsync(path, run.Stop).ConfigureAwait(false)).TrimEnd());
        }
    }

    /// <summary>Known before a long video is converted for nothing.</summary>
    private static bool IsForPeople(this Run run) => ReferenceEquals(run.Out, Console.Out) && !Console.IsOutputRedirected;

    /// <summary>The name a result would get, as far as anyone can tell without making it.</summary>
    private static string PlannedFor(Job job, List<Job> jobs, HashSet<string> planned)
    {
        var (folder, name) = job.IsPart ? PdfWriter.PlaceFor([.. jobs.Where(other => other.IsPart && other.Target == job.Target)]) : (Conversion.FolderOf(job.Source, job.Options), job.Options.NameFor(job.Source));
        string extension = job.Options.FileName is { } own ? Path.GetExtension(own) : job.Target.Extension;
        string path = Path.Combine(folder, name + extension);
        for (int number = 2; job.Options.Replace is null && Path.Exists(path) || path.Equals(job.Source.Path, StringComparison.OrdinalIgnoreCase) || !job.IsPart && planned.Contains(path); number++)
            path = Path.Combine(folder, $"{name} ({number}){extension}");
        planned.Add(path);
        return path;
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
        _ when problem == Problems.TooSmall || problem.Text.StartsWith("It would be", StringComparison.Ordinal) || Media.IsAboutSize(problem) => "cannot-fit",
        _ when problem == Problems.Unknown => "unknown-format",
        _ when problem.Text.Contains("can't become", StringComparison.Ordinal) || problem.Text.EndsWith("already.", StringComparison.Ordinal) => "cannot-become",
        _ => "other",
    };

    private static Task ShowFormatsAsync(Run run)
    {
        if (run.Words.Count > 0 || run.Has(Option.FilesFrom))
        {
            ShowTargets(run);
            return Task.CompletedTask;
        }

        static bool Reads(Format format) => format != Formats.Text && format != Formats.Html;
        if (run.Has(Option.Json))
        {
            foreach (var format in Formats.All)
                run.Result(new(format.Id, format.Name, format.Kind.ToString().ToLowerInvariant(), [.. format.Extensions], Reads(format), format.Writes), Plain.KnownFormat, _ => "");
            return Task.CompletedTask;
        }

        foreach (var kind in Formats.All.Where(format => Reads(format) || format.Writes).GroupBy(format => format.Kind))
        {
            run.Out.WriteLine(kind.Key switch { Kind.Picture => "Pictures", Kind.Table => "Tables", Kind.Document => "Documents", _ => kind.Key.ToString() });
            run.Out.WriteLine("  Reads   " + string.Join(", ", kind.Where(Reads).Select(format => format.Name)));
            run.Out.WriteLine("  Makes   " + string.Join(", ", kind.Where(format => format.Writes).Select(format => format.Name)));
        }

        return Task.CompletedTask;
    }

    /// <summary>What these files really are, and what each can become, the most likely first.</summary>
    private static void ShowTargets(Run run)
    {
        foreach (var source in Source.Find([.. run.Files()], Refuse, stop: run.Stop))
            run.Result(new(source.Path, source.Format.Id, source.Size, source.IsAnimated, [.. Formats.TargetsOf(source).Select(format => format.Id)], null, null), Plain.Possible, one => $"{one.File}: {source.Format.Name} → {string.Join(", ", one.Targets!)}");

        void Refuse(string path, Message problem)
        {
            var reason = problem == Problems.Missing ? NoSuch : problem;
            if (run.Has(Option.Json))
                run.Result(new(path, null, null, null, null, CodeOf(reason), reason.ToString()), Plain.Possible, _ => "");
            run.Fail(path, reason.ToString());
        }
    }
}
