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
    public Options Options { get; } = options;

    public State State { get; internal set; }

    /// <summary>From 0 to 1.</summary>
    public double Progress { get; internal set; }

    /// <summary>What was made, usually one file.</summary>
    public IReadOnlyList<string> Files { get; internal set; } = [];

    public long ResultSize { get; internal set; }

    /// <summary>Why it failed, or something worth knowing about the result.</summary>
    public Message? Message { get; internal set; }

    /// <summary>The whole problem, for the log.</summary>
    public Exception? Problem { get; internal set; }

    /// <summary>For pictures of the window: as if it was this far.</summary>
    internal void Pretend(double progress) => (Progress, State) = (progress, progress >= 1 ? State.Done : progress > 0 ? State.Working : State.Waiting);

    public bool IsPageOfOnePdf => Source.Format.Kind == Kind.Picture && Target == Formats.Pdf && Options.OnePdf;

    /// <summary>Whether FFmpeg does this one.</summary>
    public bool NeedsFfmpeg => Source.Format.Kind is Kind.Video or Kind.Sound or Kind.Subtitles || Target.Kind is Kind.Video || Source is { IsAnimated: true, Format.Id: "png" } && Target.Kind == Kind.Picture && Target != Formats.Png && Target != Formats.Jpg;

    /// <summary>Uses the whole processor by itself, so only one of them runs at a time.</summary>
    internal bool IsHeavy => Target.Kind == Kind.Video || Target == Formats.Gif && Source.Format.Kind == Kind.Video;
}

/// <summary>Converts many files, several at once. One that fails does not stop the others.</summary>
public static class Conversion
{
    /// <param name="changed">Called on any thread whenever something about a job is new.</param>
    /// <param name="ffmpegProgress">From 0 to 1, while FFmpeg is downloaded the first time.</param>
    public static async Task RunAsync(IReadOnlyList<Job> jobs, Action<Job>? changed = null, Action<double>? ffmpegProgress = null, CancellationToken stop = default)
    {
        Message? noFfmpeg = null;
        Exception? noFfmpegProblem = null;
        if (jobs.Any(job => job.NeedsFfmpeg) && !Ffmpeg.IsReady)
        {
            try
            {
                await Ffmpeg.GetAsync(ffmpegProgress, stop).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                foreach (var job in jobs)
                    Finish(job, State.Stopped);
                return;
            }
            catch (Exception ex)
            {
                noFfmpeg = Problems.Explain(ex);
                noFfmpegProblem = ex;
            }
        }

        long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes - GC.GetGCMemoryInfo().MemoryLoadBytes;
        // Most of the work on a picture is done by one core.
        int light = Math.Clamp(Environment.ProcessorCount, 1, 16);
        var room = new Room(memory / 10 * 9);
        using var lightGate = new SemaphoreSlim(light);
        using var heavyGate = new SemaphoreSlim(1);
        var pages = jobs.Where(job => job.IsPageOfOnePdf).ToList();
        var work = jobs.Where(job => !job.IsPageOfOnePdf).Select(job => RunOne(job)).ToList();
        if (pages.Count > 0)
            work.Add(RunPdf());
        await Task.WhenAll(work).ConfigureAwait(false);

        async Task RunOne(Job job)
        {
            var gate = job.IsHeavy ? heavyGate : lightGate;
            if (!await Enter(gate).ConfigureAwait(false))
            {
                Finish(job, State.Stopped);
                return;
            }

            long needs = 0;
            try
            {
                if (noFfmpeg is not null && job.NeedsFfmpeg)
                    throw new ConversionException(noFfmpeg, noFfmpegProblem);
                if (job.Source.Format.Kind == Kind.Picture && jobs.Count > 1)
                    needs = await room.TakeAsync(await Task.Run(() => Images.MemoryFor(job.Source, job.Target), stop).ConfigureAwait(false), stop).ConfigureAwait(false);
                Start(job);
                var (files, note) = await Task.Run(() => Convert(job.Source, job.Target, job.Options, done => Report(job, done), stop), stop).ConfigureAwait(false);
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
                room.Give(needs);
                gate.Release();
            }
        }

        async Task RunPdf()
        {
            if (!await Enter(heavyGate).ConfigureAwait(false))
            {
                pages.ForEach(job => Finish(job, State.Stopped));
                return;
            }

            try
            {
                await Task.Run(() => PdfWriter.Join(pages, Start, (job, problem) => Finish(job, State.Failed, [], Problems.Explain(problem), problem), (job, files, note) => Finish(job, State.Done, files, note), stop), stop).ConfigureAwait(false);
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

        async Task<bool> Enter(SemaphoreSlim gate)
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

        void Report(Job job, double done)
        {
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

    internal static (string[] Files, Message? Note) Convert(Source source, Format target, Options options, Action<double> progress, CancellationToken stop)
    {
        if (!File.Exists(source.Path))
            throw new ConversionException(Problems.Missing);
        if (options.LeaveSame && source.Format == target && target.Kind != Kind.Video && options.OnlyChangesFormat)
            throw new NothingToDoException(NothingToDoException.Already(target));
        return source.Format.Kind switch
        {
            Kind.Picture when target == Formats.Pdf => PdfWriter.One(source, options, stop),
            Kind.Picture when target.Kind == Kind.Video || source is { IsAnimated: true, Format.Id: "png" } && target != Formats.Png && target != Formats.Jpg => Media.ConvertAnimation(source, target, options, progress, stop),
            Kind.Picture => Images.Convert(source, target, options, progress, stop),
            Kind.Video or Kind.Sound => Media.Convert(source, target, options, progress, stop),
            Kind.Subtitles => Media.ConvertSubtitles(source, target, options, stop),
            Kind.Document when source.Format == Formats.Pdf => PdfReader.Convert(source, target, options, progress, stop),
            Kind.Document => Texts.Convert(source, options),
            _ => Tables.Convert(source, target, options, stop),
        };
    }

    /// <summary>Whether someone only wants it to be small enough, and it is.</summary>
    internal static bool FitsAlready(Source source, Format target, Options options) =>
        source.Format == target && options.MaxBytes is { } most && source.Size <= most && options == new Options { MaxBytes = most, KeepDates = options.KeepDates, Folder = options.Folder, OnePdf = options.OnePdf, GraphicsCard = options.GraphicsCard, Goal = options.Goal, LeaveSame = options.LeaveSame, FileName = options.FileName, Replace = options.Replace };

    /// <summary>Where the result goes: beside the original, or in the chosen folder, with the folders it was in.</summary>
    internal static string FolderOf(Source source, Options options)
    {
        string own = Path.GetDirectoryName(source.Path)!;
        if (options.Folder is not { Length: > 0 } folder)
            return own;
        return source.Root is null ? folder : Path.GetFullPath(Path.Combine(folder, Path.GetFileName(source.Root.TrimEnd(Path.DirectorySeparatorChar)), Path.GetRelativePath(source.Root, own)));
    }
}
