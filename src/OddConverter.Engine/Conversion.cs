namespace OddConverter.Engine;

public enum State
{
    Waiting, Working, Done,
    /// <summary>Nothing was made, because the original is as good already. The message says why.</summary>
    Skipped,
    Failed, Stopped,
}

/// <summary>One file and what it becomes.</summary>
public sealed class Job(Source source, Format target, Options options)
{
    public Source Source { get; } = source;
    public Format Target { get; } = target;
    public Options Options { get; internal set; } = options;

    public State State { get; internal set; }

    /// <summary>From 0 to 1.</summary>
    public double Progress { get; internal set; }

    /// <summary>What was made, usually one file.</summary>
    public IReadOnlyList<string> Files { get; internal set; } = [];

    public long ResultSize { get; internal set; }

    /// <summary>How large the new picture or video is in pixels, if that was to change.</summary>
    public (int Width, int Height)? Pixels { get; private set; }

    internal void Measure(IReadOnlyList<string> files)
    {
        if (files.Count == 1 && !IsPart && Target.Kind is Kind.Picture or Kind.Video && Target != Formats.Ico && (!Options.KeepsSize || Options.MaxBytes is not null))
            Pixels = Preview.PixelsOf(files[0], Target);
    }

    /// <summary>Why it failed, or something worth knowing about the result.</summary>
    public Message? Message { get; internal set; }

    /// <summary>The whole problem, for the log.</summary>
    public Exception? Problem { get; internal set; }

    /// <summary>For pictures of the window: as if it was this far.</summary>
    internal void Pretend(double progress) => (Progress, State) = (progress, progress >= 1 ? State.Done : progress > 0 ? State.Working : State.Waiting);

    public bool IsPageOfOnePdf => Target == Formats.Pdf && (Source.Format.Kind == Kind.Picture ? Options.OnePdf : Source.Format == Formats.Pdf && Options.Join);

    /// <summary>Whether its result is one file together with others.</summary>
    public bool IsPart => IsPageOfOnePdf || Options.Join && Source.Format.Kind is Kind.Video or Kind.Sound && Target.Kind is Kind.Video or Kind.Sound;

    private readonly CancellationTokenSource _stopped = new();
    internal CancellationToken Stopped => _stopped.Token;

    /// <summary>Stops only this one. What is part of something with others can't be left out anymore.</summary>
    public void Stop()
    {
        if (!IsPart)
            _stopped.Cancel();
    }

    /// <summary>Someone wants no locations anymore, and this one waits. What is being made already can't be changed.</summary>
    /// <returns>Whether it was in time.</returns>
    public bool RemoveLocation()
    {
        if (State != State.Waiting)
            return false;
        Options = Options with { RemoveLocation = true };
        return true;
    }

    internal double? Work { get; set; }

    /// <summary>How much work it is, in comparison to others.</summary>
    internal double Weight => Work ?? Math.Max(50_000, Source.Size) * (Source.Format.Kind == Kind.Video && Target.Kind == Kind.Sound ? 0.05 : 1);

    /// <summary>Whether FFmpeg does this one.</summary>
    public bool NeedsFfmpeg => Source.Format.Kind is Kind.Video or Kind.Sound or Kind.Subtitles || Target.Kind is Kind.Video || Source is { IsAnimated: true, Format.Id: "png" } && Target.Kind == Kind.Picture && Target != Formats.Png && Target != Formats.Jpg;

    /// <summary>Whether Pandoc does this one.</summary>
    public bool NeedsPandoc => Documents.NeedsPandoc(Source.Format, Target);

    /// <summary>Uses the whole processor by itself, so only one of them runs at a time.</summary>
    internal bool IsHeavy => Target.Kind == Kind.Video || Target == Formats.Gif && Source.Format.Kind == Kind.Video;
}

/// <summary>Converts many files, several at once. One that fails does not stop the others.</summary>
public static class Conversion
{
    /// <param name="changed">Called on any thread whenever something about a job is new.</param>
    /// <param name="gettingPart">Which part is downloaded the first time, and how far that is, from 0 to 1.</param>
    public static async Task RunAsync(IReadOnlyList<Job> jobs, Action<Job>? changed = null, Action<Part, double>? gettingPart = null, CancellationToken stop = default, Pause? pause = null)
    {
        Pause.Current = pause;
        var all = stop;
        // Which part is not there, and why.
        var missing = new Dictionary<Part, (Message, Exception)>();
        Part? PartFor(Job job) => job.NeedsFfmpeg && !Ffmpeg.IsReady ? Ffmpeg.Part : job.NeedsPandoc && !Documents.IsReady ? Documents.Pandoc : null;
        void Check(Job job)
        {
            if (PartFor(job) is { } part && missing.TryGetValue(part, out var why))
                throw new ConversionException(why.Item1, why.Item2);
        }

        foreach (var part in jobs.Select(PartFor).OfType<Part>().Distinct().ToList())
        {
            try
            {
                await part.GetAsync(done => gettingPart?.Invoke(part, done), all).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                foreach (var job in jobs)
                    Finish(job, State.Stopped);
                return;
            }
            catch (Exception ex)
            {
                missing[part] = (Problems.Explain(ex), ex);
            }
        }

        // Before anything is made, because two files of the same name would keep each other from becoming something.
        var isThere = jobs.Where(job => job.Options.SkipExisting && !job.IsPart && HasResult(job)).ToHashSet();
        await Task.Run(() => Order(jobs.Where(job => !job.IsPart && !isThere.Contains(job))), CancellationToken.None).ConfigureAwait(false);
        // Only the time that is left needs this, so it must not take long.
        await Task.Run(() => Parallel.ForEach(jobs.Where(job => job.Target.Kind == Kind.Video && job.Source.Format.Kind == Kind.Video && Ffmpeg.IsReady).Take(200), new ParallelOptions { MaxDegreeOfParallelism = 4 },
            (job, state) =>
            {
                if (!all.IsCancellationRequested)
                    job.Work = Media.WorkFor(job.Source, job.Target, job.Options, default);
            }), CancellationToken.None).ConfigureAwait(false);
        using var way = GiveWay.While();
        long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetGCMemoryInfo().MemoryLoadBytes;
        // Most of the work on a picture is done by one core.
        int light = Math.Clamp(Environment.ProcessorCount, 1, 16);
        var room = new Room(memory / 10 * 9);
        using var lightGate = new SemaphoreSlim(light);
        using var heavyGate = new SemaphoreSlim(1);
        var work = jobs.Where(job => !job.IsPart).Select(job => RunOne(job)).ToList();
        work.AddRange(jobs.Where(job => job.IsPart).GroupBy(job => (job.Options.Group, job.Target)).Select(together => RunTogether([.. together])));
        await Task.WhenAll(work).ConfigureAwait(false);

        async Task RunOne(Job job, CancellationToken stop = default)
        {
            var both = CancellationTokenSource.CreateLinkedTokenSource(all, job.Stopped);
            stop = both.Token;
            var gate = job.IsHeavy ? heavyGate : lightGate;
            if (!await Enter(gate, stop).ConfigureAwait(false))
            {
                both.Dispose();
                Finish(job, State.Stopped);
                return;
            }

            long needs = 0;
            Task? unheard = null;
            try
            {
                if (pause is not null)
                    await Task.Run(() => pause.Wait(stop), stop).ConfigureAwait(false);
                if (isThere.Contains(job))
                    throw new NothingToDoException(NothingToDoException.IsThere);
                Check(job);
                if (job.Source.Format.Kind == Kind.Picture && jobs.Count > 1)
                    needs = await room.TakeAsync(await Task.Run(() => Images.MemoryFor(job.Source, job.Target), stop).ConfigureAwait(false), stop).ConfigureAwait(false);
                Start(job);
                var making = OnItsOwn(() => Convert(job.Source, job.Target, job.Options, done => Report(job, done, stop), stop));
                // Nothing can stop the encoder of a picture, and one for AVIF can take a minute on a slow computer. Nobody has to
                // wait for that: it only ends by itself, and what it made is never written.
                if (job.Source.Format.Kind == Kind.Picture && !await EndsSoon(making, stop).ConfigureAwait(false))
                {
                    unheard = making;
                    throw new OperationCanceledException(stop);
                }

                var (files, note) = await making.ConfigureAwait(false);
                await Task.Run(() => job.Measure(files), CancellationToken.None).ConfigureAwait(false);
                Finish(job, State.Done, files, note);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                Finish(job, State.Stopped);
            }
            catch (NothingToDoException ex)
            {
                Finish(job, State.Skipped, [], ex.Reason);
            }
            catch (Exception ex)
            {
                Finish(job, State.Failed, [], Problems.Explain(ex), ex);
            }
            finally
            {
                if (unheard is null)
                    End();
                else
                    LetEnd(unheard, End);
                gate.Release();
            }

            void End()
            {
                room.Give(needs);
                both.Dispose();
            }
        }

        async Task RunTogether(List<Job> pages, CancellationToken stop = default)
        {
            stop = all;
            if (!await Enter(heavyGate, stop).ConfigureAwait(false))
            {
                pages.ForEach(job => Finish(job, State.Stopped));
                return;
            }

            try
            {
                pages.ForEach(Check);
                void Fail(Job job, Exception problem) => Finish(job, State.Failed, [], Problems.Explain(problem), problem);
                void Done(Job job, string[] files, Message? note) => Finish(job, State.Done, files, note);
                await OnItsOwn(() =>
                {
                    if (pages[0].Target == Formats.Pdf)
                        PdfWriter.Join(pages, Start, Fail, Done, stop);
                    else
                        Media.Join(pages, Start, Fail, done => pages.ForEach(job => { if (job.State == State.Working) Report(job, done, stop); }), Done, stop);
                    return true;
                }).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                foreach (var job in pages.Where(job => job.State is State.Waiting or State.Working))
                    Finish(job, State.Stopped);
            }
            catch (Exception ex)
            {
                foreach (var job in pages.Where(job => job.State is State.Waiting or State.Working))
                    Finish(job, State.Failed, [], Problems.Explain(ex), ex);
            }
            finally
            {
                heavyGate.Release();
            }
        }

        async Task<bool> Enter(SemaphoreSlim gate, CancellationToken stop)
        {
            try
            {
                await gate.WaitAsync(stop).ConfigureAwait(false);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        void Start(Job job)
        {
            job.State = State.Working;
            changed?.Invoke(job);
        }

        void Report(Job job, double done, CancellationToken stop)
        {
            pause?.Wait(stop);
            stop.ThrowIfCancellationRequested();
            done = Math.Clamp(done, 0, 1);
            if (done - job.Progress < 0.002)
                return;
            job.Progress = done;
            changed?.Invoke(job);
        }

        void Finish(Job job, State state, IReadOnlyList<string>? files = null, Message? message = null, Exception? problem = null)
        {
            job.Files = files ?? [];
            job.ResultSize = job.Files.Sum(file => { try { return new FileInfo(file).Length; } catch (IOException) { return 0; } });
            job.Message = message;
            job.Problem = problem;
            job.Progress = state is State.Done or State.Skipped ? 1 : job.Progress;
            job.State = state;
            changed?.Invoke(job);
        }
    }

    /// <returns>False if someone stopped it, and it is still not over a second later.</returns>
    private static async Task<bool> EndsSoon(Task work, CancellationToken stop)
    {
        try
        {
            await ((Task)work.ContinueWith(_ => { }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default)).WaitAsync(stop).ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException)
        {
            return await Task.WhenAny(work, Task.Delay(1000, CancellationToken.None)).ConfigureAwait(false) == work;
        }
    }

    private static int _unheard;

    /// <summary>How many still end by themselves although nobody waits for them.</summary>
    internal static int Unheard => Volatile.Read(ref _unheard);

    private static void LetEnd(Task work, Action end)
    {
        Interlocked.Increment(ref _unheard);
        var way = GiveWay.While();
        work.ContinueWith(ended =>
        {
            _ = ended.Exception; // that it was stopped is known
            end();
            way.Dispose();
            Interlocked.Decrement(ref _unheard);
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    /// <summary>
    /// Work of many seconds gets a thread of its own. The threads that .NET shares are only as many as there are cores, and
    /// while photos took all of them, nothing else moved: not the list, and not "Cancel". What people do goes first.
    /// </summary>
    private static Task<T> OnItsOwn<T>(Func<T> work)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                result.SetResult(work());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Conversion" }.Start();
        return result.Task;
    }

    internal static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if (!File.Exists(source.Path))
            throw new ConversionException(Problems.Missing);
        if (JpegDetails.IsEnough(source, target, options))
        {
            var jpg = Images.ReadFile(source.Path);
            PdfWriter.CheckWhole(jpg);
            if (JpegDetails.Remove(jpg, options.RemoveDetails) is { } clean)
                return ([Images.Save(clean, source, target, options, stop)], null);
        }

        try
        {
            return Make(source, target, options, progress, stop);
        }
        catch (NothingToDoException ex) when (ex.Reason != NothingToDoException.IsThere && IsWantedElsewhere(source, target, options))
        {
            // Who gives a name or a folder to all of them wants to find all of them there.
            using var file = new SafeFile(FolderOf(source, options), target.Extension);
            File.Copy(source.Path, file.Path, overwrite: true);
            return ([file.Keep(source, options, target.Extension, stop)], ex.Reason);
        }
    }

    // A number that it only got because of others is not a wish.
    private static bool IsWantedElsewhere(Source source, Format target, Options options) =>
        !Path.GetFullPath(Path.Combine(FolderOf(source, options), (options with { Among = null }).NameFor(source) + (options.FileName is { } own ? Path.GetExtension(own) : target.Extension)))
            .Equals(Path.ChangeExtension(Path.GetFullPath(source.Path), target.Extension), StringComparison.OrdinalIgnoreCase);

    /// <summary>Files that would all get the same name are numbered in their order, and not in the one in which they are done.</summary>
    private static void Order(IEnumerable<Job> jobs)
    {
        foreach (var same in Named(jobs).Where(same => same.Count > 1))
            foreach (var (job, name) in same)
                job.Options = job.Options with { Among = name };
    }

    /// <summary>What results will be called, with the numbers they get because a name is taken.</summary>
    public static IReadOnlyDictionary<Job, string> NamesOf(IEnumerable<Job> jobs) => Named(jobs).SelectMany(same => same).ToDictionary(one => one.Job, one => one.Name);

    /// <summary>What the one file of all of them will be called.</summary>
    public static string NameOfAll(IReadOnlyList<Job> jobs)
    {
        var (folder, name) = PdfWriter.PlaceFor(jobs);
        string free = name;
        for (int number = 2; Path.Exists(Path.Combine(folder, free + jobs[0].Target.Extension)) && jobs[0].Options.Replace is null; number++)
            free = $"{name} ({number})";
        return free;
    }

    /// <summary>Those that would all have the same name together, each with its own.</summary>
    private static List<List<(Job Job, string Name)>> Named(IEnumerable<Job> jobs)
    {
        var named = jobs.Where(job => job.Options.FileName is null).AsParallel().AsOrdered().Select(job => (Job: job, Folder: FolderOf(job.Source, job.Options), Name: job.Options.NameFor(job.Source))).ToList();
        List<List<(Job, string)>> all = [];
        foreach (var same in named.GroupBy(one => Path.Combine(one.Folder, one.Name) + one.Job.Target.Extension, StringComparer.OrdinalIgnoreCase))
        {
            List<(Job, string)> own = [];
            int number = 0;
            foreach (var (job, folder, name) in same)
            {
                string free;
                do
                    free = ++number == 1 ? name : $"{name} ({number})";
                while (Directory.Exists(Path.Combine(folder, free)) || File.Exists(Path.Combine(folder, free + job.Target.Extension)) && job.Options.Replace is null);
                own.Add((job, free));
            }

            all.Add(own);
        }

        return all;
    }

    private static (string[] Files, Message? Note) Make(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if ((options.LeaveSame || options.KeepPicture) && source.Format == target && target.Kind != Kind.Video && options.OnlyChangesFormat)
            throw new NothingToDoException(NothingToDoException.Already(target));
        return source.Format.Kind switch
        {
            Kind.Picture when target == Formats.Pdf => PdfWriter.One(source, options, stop),
            Kind.Picture when target.Kind == Kind.Video || source is { IsAnimated: true, Format.Id: "png" } && target != Formats.Png && target != Formats.Jpg => Media.ConvertAnimation(source, target, options, progress, stop),
            Kind.Picture => Images.Convert(source, target, options, progress, stop),
            Kind.Video or Kind.Sound => Media.Convert(source, target, options, progress, stop),
            Kind.Subtitles => Media.ConvertSubtitles(source, target, options, stop),
            Kind.Document when source.Format == Formats.Pdf => PdfReader.Convert(source, target, options, progress, stop),
            Kind.Document => Documents.Convert(source, target, options, progress, stop),
            Kind.Table when target == Formats.Pdf => Documents.Convert(source, target, options, progress, stop),
            _ => Tables.Convert(source, target, options, stop),
        };
    }

    /// <summary>Why nothing is made of a file that has the format already, or was converted before. Null if something is.</summary>
    public static Message? WhyLeft(Job job)
    {
        var (source, target, options) = (job.Source, job.Target, job.Options);
        if (options.SkipExisting && !job.IsPart && HasResult(job))
            return NothingToDoException.IsThere;
        if (source.Format != target || job.IsPart)
            return null;
        // To keep a video as it is, in the format that it has, is nothing to do either.
        if (target.Kind == Kind.Video && options.Goal == VideoGoal.KeepAsIs)
            return Ffmpeg.IsReady ? Media.WhyLeft(source, target, options) : null;
        if (!options.LeaveSame)
            return null;
        if (target.Kind != Kind.Video)
            return options.OnlyChangesFormat ? NothingToDoException.Already(target) : null;
        return options.OnlyChangesFormat && Ffmpeg.IsReady ? Media.WhyLeft(source, target, options) : null;
    }

    private static bool HasResult(Job job)
    {
        string path = Path.Combine(FolderOf(job.Source, job.Options), job.Options.NameFor(job.Source));
        string file = path + (job.Options.FileName is { } own ? Path.GetExtension(own) : job.Target.Extension);
        // The name of the original is taken by itself, so the result has a number.
        if (file.Equals(job.Source.Path, StringComparison.OrdinalIgnoreCase))
            return File.Exists($"{path} (2){Path.GetExtension(file)}");
        // What has many pages became a folder.
        return File.Exists(file) || Directory.Exists(path);
    }

    /// <summary>Whether someone only wants it to be small enough, and it is.</summary>
    internal static bool FitsAlready(Source source, Format target, Options options) =>
        source.Format == target && options.MaxBytes is { } most && source.Size <= most && options == new Options { MaxBytes = most, KeepDates = options.KeepDates, Folder = options.Folder, OnePdf = options.OnePdf, GraphicsCard = options.GraphicsCard, Goal = options.Goal, LeaveSame = options.LeaveSame, FileName = options.FileName, Replace = options.Replace, Group = options.Group, NamePattern = options.NamePattern, SkipExisting = options.SkipExisting, Number = options.Number, Count = options.Count };

    /// <summary>Where the result goes: beside the original, or in the chosen folder, with the folders it was in.</summary>
    internal static string FolderOf(Source source, Options options)
    {
        string own = Path.GetDirectoryName(source.Path)!;
        if (options.Folder is not { Length: > 0 } folder)
            return own;
        return source.Root is null ? folder : Path.GetFullPath(Path.Combine(folder, Path.GetFileName(source.Root.TrimEnd(Path.DirectorySeparatorChar)), Path.GetRelativePath(source.Root, own)));
    }
}
