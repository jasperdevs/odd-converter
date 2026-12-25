using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OddConverter.Engine;

/// <summary>
/// Plays a video or sound, so that someone who cuts it hears and sees where. FFmpeg makes pictures and sound of it, and the
/// system plays the sound. Nothing has to be converted before, and every kind of file that can be converted can be played.
/// </summary>
public sealed class Player : IDisposable
{
    /// <summary>A picture of it, with four bytes for each pixel: blue, green, red, and one that means nothing.</summary>
    public sealed record Frame(byte[] Pixels, int Width, int Height);

    /// <summary>How much sound is made at once. The next piece is there before this one ends.</summary>
    private const double Piece = 60;

    private readonly CancellationTokenSource _stop = new();
    private readonly Stopwatch _clock = new();
    private readonly ManualResetEventSlim _begins = new();

    /// <summary>For tests: nobody should hear them.</summary>
    internal static bool IsSilent { get; set; } = Environment.GetEnvironmentVariable("ODDCONVERTER_SILENT") is { Length: > 0 };

    /// <summary>Everything it does, until it ends or is stopped.</summary>
    public Task Work { get; }

    /// <param name="from">Where to begin.</param>
    /// <param name="to">Where to end.</param>
    /// <param name="edit">Turned and mirrored like this. It is not cut, because the window shows what is left out.</param>
    /// <param name="height">The most lines of a picture.</param>
    /// <param name="shown">Called on another thread with each moment, and its picture if there is a new one.</param>
    public Player(Source source, TimeSpan from, TimeSpan to, Edit edit, int height, Action<TimeSpan, Frame?> shown)
    {
        var stop = _stop.Token;
        Work = Task.Run(async () =>
        {
            var info = MediaInfo.Read(source.Path, stop);
            // One that waits for the other would wait forever if that one had nothing to give.
            var ready = new CountdownEvent(1 + (info.Sound is null ? 0 : 1));
            var parts = new List<Task> { Task.Factory.StartNew(() => ShowPictures(source, info, from, to, edit, height, shown, ready, stop), stop, TaskCreationOptions.LongRunning, TaskScheduler.Default) };
            if (info.Sound is { } sound)
                parts.Add(Task.Factory.StartNew(() => PlaySound(source, sound, from, to, ready, stop), stop, TaskCreationOptions.LongRunning, TaskScheduler.Default));
            ready.Wait(stop);
            _clock.Start();
            _begins.Set();
            await Task.WhenAll(parts).ConfigureAwait(false);
        }, stop);
    }

    public void Dispose()
    {
        _stop.Cancel();
        StopSound();
    }

    /// <summary>Waits until it has played for so long.</summary>
    private void WaitFor(TimeSpan time, CancellationToken stop)
    {
        while (time - _clock.Elapsed is { TotalMilliseconds: > 1 } left)
            stop.WaitHandle.WaitOne(left);
        stop.ThrowIfCancellationRequested();
    }

    private void ShowPictures(Source source, MediaInfo info, TimeSpan from, TimeSpan to, Edit edit, int height, Action<TimeSpan, Frame?> shown, CountdownEvent ready, CancellationToken stop)
    {
        double fps = 25;
        if (source.Format.Kind != Kind.Video || info.Video is not { } video)
        {
            ready.Signal();
            _begins.Wait(stop);
            for (var at = TimeSpan.Zero; from + at < to; at += TimeSpan.FromSeconds(1 / fps))
            {
                WaitFor(at, stop);
                shown(from + at, null);
            }

            return;
        }

        fps = Math.Min(30, video.Fps > 0 ? video.Fps : 30);
        bool isReady = false;
        try
        {
            var (arguments, width, lines) = Media.Moving(source, video, from, to, edit with { Crop = null }, height, fps);
            using var program = Begin(arguments, stop);
            var output = program.StandardOutput.BaseStream;
            for (int number = 0; ; number++)
            {
                byte[] pixels = new byte[width * lines * 4];
                if (output.ReadAtLeast(pixels, pixels.Length, throwOnEndOfStream: false) < pixels.Length)
                    break;
                if (!isReady)
                {
                    isReady = true;
                    ready.Signal();
                    _begins.Wait(stop);
                }

                var at = TimeSpan.FromSeconds(number / fps);
                WaitFor(at, stop);
                // One that is too late is left out, so that picture and sound stay together.
                if (_clock.Elapsed - at < TimeSpan.FromSeconds(1.5 / fps))
                    shown(from + at, new Frame(pixels, width, lines));
            }
        }
        finally
        {
            if (!isReady)
                ready.Signal();
        }

        _begins.Wait(stop);
        WaitFor(to - from, stop);
        shown(to, null);
    }

    private void PlaySound(Source source, SoundStream sound, TimeSpan from, TimeSpan to, CountdownEvent ready, CancellationToken stop)
    {
        bool isReady = false;
        try
        {
            using var folder = new TemporaryFolder();
            double all = (to - from).TotalSeconds;
            var next = Make(0);
            for (int piece = 0; piece * Piece < all; piece++)
            {
                string file = next.GetAwaiter().GetResult();
                if (!isReady)
                {
                    isReady = true;
                    ready.Signal();
                    _begins.Wait(stop);
                }

                next = (piece + 1) * Piece < all ? Make(piece + 1) : next;
                WaitFor(TimeSpan.FromSeconds(piece * Piece), stop);
                Begin(file, stop);
            }

            WaitFor(to - from, stop);

            Task<string> Make(int piece) => Task.Run(() =>
            {
                string file = Path.Combine(folder.Path, $"{piece}.wav");
                Ffmpeg.Run(["-ss", Ffmpeg.Number(from.TotalSeconds + piece * Piece), "-t", Ffmpeg.Number(Math.Min(Piece, all - piece * Piece)), "-i", "file:" + source.Path, "-map", $"0:{sound.Index}", "-ac", "2", "-ar", "48000", "-c:a", "pcm_s16le", file], null, stop);
                return file;
            }, stop);
        }
        finally
        {
            StopSound(); // or Windows would still read a file that is about to be deleted
            if (!isReady)
                ready.Signal();
        }
    }

    // What the system plays sound with

    private Process? _speaker;

    /// <summary>Windows plays one sound for a program at a time. Only the one it belongs to may stop it.</summary>
    private static Player? _heard;

    private void Begin(string file, CancellationToken stop)
    {
        if (IsSilent)
            return;
        if (OperatingSystem.IsWindows())
        {
            const uint Async = 1, NoDefault = 2, IsFile = 0x20000;
            _heard = this;
            _ = PlaySoundW(file, 0, Async | NoDefault | IsFile);
            return;
        }

        string[] programs = OperatingSystem.IsMacOS() ? ["/usr/bin/afplay"] : ["pw-play", "paplay", "aplay"];
        foreach (var name in programs)
        {
            try
            {
                var info = new ProcessStartInfo(name) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
                info.ArgumentList.Add(file);
                lock (_stop)
                {
                    stop.ThrowIfCancellationRequested();
                    _speaker = Process.Start(info);
                }

                return;
            }
            catch (System.ComponentModel.Win32Exception) { } // this one is not there
        }
    }

    private void StopSound()
    {
        if (OperatingSystem.IsWindows())
        {
            if (Interlocked.CompareExchange(ref _heard, null, this) == this)
                _ = PlaySoundW(null, 0, 0);
            return;
        }

        lock (_stop)
        {
            End(_speaker);
            _speaker = null;
        }
    }

    [DllImport("winmm", CharSet = CharSet.Unicode, ExactSpelling = true)] private static extern int PlaySoundW(string? file, nint module, uint how);

    /// <summary>FFmpeg, with what it makes on its normal output.</summary>
    private static Program Begin(string[] arguments, CancellationToken stop)
    {
        var info = new ProcessStartInfo(Ffmpeg.Program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetTempPath() };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw new ConversionException("This needs FFmpeg.");
        Ffmpeg.EndWithUs.Add(process);
        return new Program(process, stop.Register(() => End(process)));
    }

    private static void End(Process? process)
    {
        try { process?.Kill(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    private sealed class Program(Process process, CancellationTokenRegistration killing) : IDisposable
    {
        public StreamReader StandardOutput => process.StandardOutput;

        public void Dispose()
        {
            killing.Dispose();
            End(process);
            process.Dispose();
        }
    }
}
