using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace OddConverter.Engine;

/// <summary>
/// FFmpeg, which does video and sound. It is a program of its own, and OddConverter gets it when it is first needed: from the
/// package imageio-ffmpeg on PyPI, which holds one file that runs by itself. The address and the SHA-256 are fixed, so
/// everyone has exactly the same one. It is under GPL v3; THIRD-PARTY-NOTICES says where its source is.
/// </summary>
public static partial class Ffmpeg
{
    private const string Host = "https://files.pythonhosted.org/packages/";
    private const string Package = "imageio_ffmpeg-0.8.2-py3-none-";

    internal sealed record Build(string Address, string Hash, int Megabytes);

    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>The folder it is kept in.</summary>
    public static string Folder { get; set; } = Path.Combine(DataFolder.Find(), "parts");

    private static string OwnPath => Path.Combine(Folder, "ffmpeg-0.8.2", OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");

    /// <summary>Another one to use, for tests and for people who have their own.</summary>
    public static string? Override { get; set; } = Environment.GetEnvironmentVariable("ODDCONVERTER_FFMPEG") is { Length: > 0 } path ? path : null;

    public static bool IsReady => Override is not null || File.Exists(OwnPath);

    /// <summary>How much has to be downloaded.</summary>
    public static int DownloadMegabytes => Find(RuntimeInformation.ProcessArchitecture).Megabytes;

    internal static string Program => Override ?? (File.Exists(OwnPath) ? OwnPath : FromSystem() ?? throw new ConversionException("This needs FFmpeg."));

    internal static Build Find(Architecture processor) => (OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "mac" : "linux", processor) switch
    {
        ("win", Architecture.X64) => new($"{Host}d9/07/73b19acba7237928a8199c5526d9370b842bf51db457c4cbe835d7d2b9cd/{Package}win_amd64.whl", "c5d528e1daa9c17c71d7a600c31e1a0983ca739a20dd014159b2b7431b0b1ea7", 39),
        ("win", Architecture.Arm64) => new($"{Host}7f/d3/577da0f5ad1f7baec1e7c2052bf6a837de4799b634754a36374348da0184/{Package}win_arm64.whl", "bfff5584740caa1e84375f53d3e7dc2dd12051d5c56e3bc3611c76c6e2300c76", 38),
        ("mac", Architecture.Arm64) => new($"{Host}dc/4d/6dd3d55215c69761ffcdd5042ac761cc8b70f2777f363e0e7850336523d0/{Package}macosx_12_0_arm64.whl", "113f7c0b6ea4bbc67005ddb0d8b63ed27a35b01c13c79ea9c459442f627aa4f3", 23),
        ("mac", Architecture.X64) => new($"{Host}9a/ba/3fec33193ac1ac28eb1a096d753955fa1db6cb09affc9eb935f3f6abbb2f/{Package}macosx_10_13_x86_64.whl", "f9cbd6416cf0238f0e94167d91b3326b22d4588eeae1fd788c2e7cac9fc0c7c5", 27),
        ("linux", Architecture.Arm64) => new($"{Host}1f/bb/215ed2738b3bc7ecfd2021d6017fcecfdd596615ff2ee4316e04ddd34868/{Package}manylinux_2_28_aarch64.whl", "adc2265a001ea60b92b11898c01e47a4d1f3ff8443d7d5992c8e907dbfe8da92", 61),
        ("linux", Architecture.X64) => new($"{Host}5d/14/3b70aad546d18016d41ab45f41046ea0ab857a9b353fdf12f3f07a7a6f15/{Package}manylinux_2_28_x86_64.whl", "4749aa8d7c46c0c194373e97d0dba0b8cee66cd1c4fcea84a91ac37d46f79dc1", 68),
        _ => throw new ConversionException("FFmpeg does not come for this processor."),
    };

    /// <summary>Downloads it if it is not there yet. Without a connection, one that the system has does too.</summary>
    public static async Task GetAsync(Action<double>? progress, CancellationToken stop)
    {
        await Gate.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (IsReady)
                return;
            try
            {
                await DownloadAsync(progress, stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && FromSystem() is not null)
            {
                // Then that one is used this time.
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task DownloadAsync(Action<double>? progress, CancellationToken stop)
    {
        var build = Find(RuntimeInformation.ProcessArchitecture);
        string target = OwnPath, partial = $"{target}.{Guid.NewGuid():N}.part";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        // Nobody else has the file open, and it is gone when this is done or the program ends.
        await using var package = new FileStream(partial + ".zip", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            await FetchAsync(build.Address, package, build.Megabytes * 1_000_000L, TimeSpan.FromSeconds(45), progress, stop).ConfigureAwait(false);
            package.Position = 0;
            if (!System.Convert.ToHexString(await SHA256.HashDataAsync(package, stop).ConfigureAwait(false)).Equals(build.Hash, StringComparison.OrdinalIgnoreCase))
                throw new ConversionException("The download was damaged. Try again.");
            package.Position = 0;
            using var files = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
            var program = files.Entries.Single(entry => entry.FullName.StartsWith("imageio_ffmpeg/binaries/ffmpeg-", StringComparison.Ordinal));
            await using (var from = program.Open())
            await using (var to = File.Create(partial))
                await from.CopyToAsync(to, stop).ConfigureAwait(false);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(partial, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            SafeFile.WhenFree(() => File.Move(partial, target, overwrite: true), stop);
            progress?.Invoke(1);
        }
        finally
        {
            File.Delete(partial);
        }
    }

    /// <param name="patience">How long nothing at all may arrive, from the first moment on.</param>
    internal static async Task FetchAsync(string address, Stream to, long length, TimeSpan patience, Action<double>? progress, CancellationToken stop)
    {
        using var waiting = CancellationTokenSource.CreateLinkedTokenSource(stop);
        waiting.CancelAfter(patience);
        try
        {
            using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, waiting.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            length = response.Content.Headers.ContentLength ?? length;
            await using var source = await response.Content.ReadAsStreamAsync(waiting.Token).ConfigureAwait(false);
            var buffer = new byte[1 << 16];
            for (int read; (read = await source.ReadAsync(buffer, waiting.Token).ConfigureAwait(false)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, read), stop).ConfigureAwait(false);
                progress?.Invoke(Math.Min(0.97, 0.97 * to.Length / length));
                waiting.CancelAfter(patience);
            }
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            throw new HttpRequestException("Nothing arrived for too long.");
        }
    }

    private static string? FromSystem()
    {
        string name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        string[] more = OperatingSystem.IsWindows() ? [] : ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"];
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Concat(more)
            .Where(Path.IsPathRooted).Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    internal static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static HashSet<string>? _encoders;

    /// <summary>Not every system's FFmpeg can write everything: the one for Windows on Arm has no VP9.</summary>
    internal static bool Has(string encoder)
    {
        if (_encoders is null)
        {
            var found = new HashSet<string>();
            Start(["-hide_banner", "-encoders"], null, null, TimeSpan.FromMinutes(1), CancellationToken.None, line =>
            {
                var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (words.Length > 1)
                    found.Add(words[1]);
            });
            _encoders = found;
        }

        return _encoders.Contains(encoder);
    }

    /// <summary>What FFmpeg says about a file, as text.</summary>
    internal static string Describe(string path, CancellationToken stop)
    {
        var (_, errors) = Start(["-hide_banner", "-nostdin", "-i", "file:" + path], null, null, TimeSpan.FromMinutes(1), stop);
        return errors;
    }

    /// <summary>Runs it until it is done.</summary>
    /// <param name="progress">How far into the result it is.</param>
    /// <returns>Whether all could be read. It ends well even when parts of a file are damaged.</returns>
    /// <exception cref="FfmpegException">It failed.</exception>
    internal static bool Run(IEnumerable<string> arguments, Action<TimeSpan>? progress, CancellationToken stop, string? folder = null)
    {
        var (code, errors) = Start(["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-progress", "pipe:1", "-nostats", .. arguments], progress, folder, null, stop);
        if (code != 0)
            throw new FfmpegException(errors);
        // Many a good MP3 has a cut-off piece of sound at its end.
        var damage = Damage().Matches(errors);
        return damage.Count == 0 || damage is [{ Value: var only }] && only.Contains("mp3", StringComparison.Ordinal);
    }

    [GeneratedRegex(@"^.*(Error submitting packet to decoder|Decoding error:|error while decoding|corrupt decoded frame|invalid as first byte of an EBML).*$", RegexOptions.Multiline)] private static partial Regex Damage();

    /// <summary>How long a file is that does not say so itself, like what browsers record.</summary>
    internal static TimeSpan Measure(string path, CancellationToken stop)
    {
        var length = TimeSpan.Zero;
        Run(["-i", "file:" + path, "-map", "0:v?", "-map", "0:a?", "-c", "copy", "-f", "null", "-"], done => length = done, stop);
        return length;
    }

    private static (int Code, string Errors) Start(IEnumerable<string> arguments, Action<TimeSpan>? progress, string? folder, TimeSpan? patience, CancellationToken stop, Action<string>? output = null)
    {
        stop.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(Program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = Encoding.UTF8,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = folder ?? Path.GetTempPath(),
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new ConversionException("This needs FFmpeg.");
        EndWithUs.Add(process);
        try { process.PriorityClass = ProcessPriorityClass.BelowNormal; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (patience is { } time)
            limit.CancelAfter(time);
        using var killing = limit.Token.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });
        // It has been seen to wait for itself forever. When it does nothing at all for a minute, it is stuck.
        bool stuck = false;
        TimeSpan worked = TimeSpan.Zero;
        int idle = 0;
        using var watching = new Timer(_ =>
        {
            try
            {
                process.Refresh();
                var now = process.TotalProcessorTime;
                idle = now == worked ? idle + 1 : 0;
                worked = now;
                if (idle < 12)
                    return;
                stuck = true;
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }
        }, null, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5));
        // A broken file can make it complain millions of times.
        var errors = Task.Run(() =>
        {
            var text = new StringBuilder();
            while (process.StandardError.ReadLine() is { } line)
                if (text.Length < 200_000)
                    text.AppendLine(line);
            return text.ToString();
        }, CancellationToken.None);
        while (process.StandardOutput.ReadLine() is { } line)
        {
            output?.Invoke(line);
            if (line.StartsWith("out_time_us=", StringComparison.Ordinal) && long.TryParse(line.AsSpan(12), NumberStyles.Integer, CultureInfo.InvariantCulture, out long done))
                progress?.Invoke(TimeSpan.FromMicroseconds(Math.Max(0, done)));
        }

        process.WaitForExit();
        stop.ThrowIfCancellationRequested();
        if (stuck || limit.IsCancellationRequested)
            throw new ConversionException(Problems.Damaged);
        return (process.ExitCode, errors.Result);
    }

    /// <summary>Programs that Windows ends when OddConverter ends, however that happens.</summary>
    private static class EndWithUs
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Limits
        {
            public long ProcessTime, JobTime;
            public uint Flags;
            public nuint MinimumSet, MaximumSet;
            public uint ActiveProcesses;
            public nuint Affinity;
            public uint Priority, Scheduling;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public nuint ProcessMemory, JobMemory, PeakProcess, PeakJob;
        }

        [DllImport("kernel32")] private static extern nint CreateJobObjectW(nint security, nint name);
        [DllImport("kernel32")] private static extern bool SetInformationJobObject(nint job, int kind, ref Limits limits, int size);
        [DllImport("kernel32")] private static extern bool AssignProcessToJobObject(nint job, nint process);

        private static readonly nint Job = Create();

        private static nint Create()
        {
            if (!OperatingSystem.IsWindows())
                return 0;
            nint job = CreateJobObjectW(0, 0);
            var limits = new Limits { Flags = 0x2000 }; // ends everything in it with the last handle, which is ours
            SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<Limits>());
            return job;
        }

        public static void Add(Process process)
        {
            if (Job == 0)
                return;
            try { AssignProcessToJobObject(Job, process.Handle); }
            catch (InvalidOperationException) { } // it ended already
        }
    }
}

/// <summary>FFmpeg gave up. What it said is in the message.</summary>
internal sealed class FfmpegException(string errors) : Exception(errors.Trim())
{
    public Message Explain()
    {
        bool Says(string text) => Message.Contains(text, StringComparison.OrdinalIgnoreCase);
        return Says("No space left") || Says("Disk full") ? Problems.Full
            : Says("Permission denied") ? Problems.NoAccess
            : Says("Invalid data found") || Says("moov atom not found") || Says("could not find codec parameters") || Says("Error opening input") ? Problems.Damaged
            : Says("Decoder") && Says("not found") || Says("no decoder found") ? Problems.Unknown
            : Says("encrypted") || Says("drm") ? new("This file is copy-protected.")
            : new("It did not work: {0}", Message.Split('\n').Select(line => line.Trim()).LastOrDefault(line => line.Length > 0) ?? "FFmpeg");
    }
}
