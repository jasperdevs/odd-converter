using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;

namespace OddConverter.Engine;

/// <summary>A program that OddConverter gets when it is first needed. The address and the SHA-256 are fixed, so everyone has exactly the same one.</summary>
public sealed class Part
{
    private readonly Lazy<Build> _build;
    private readonly string _folder, _program;
    private readonly Func<string, bool> _isProgram;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    internal sealed record Build(string Address, string Hash, int Megabytes);

    /// <param name="folder">Named after the version, so that a newer one is another one.</param>
    /// <param name="isProgram">Finds it in the package.</param>
    internal Part(string name, string folder, string program, Func<Build> build, Func<string, bool> isProgram)
    {
        Name = name;
        (_folder, _program, _isProgram) = (folder, program, isProgram);
        _build = new(build);
    }

    public string Name { get; }

    /// <summary>The folder that all of them are kept in.</summary>
    public static string Folder { get; set; } = Path.Combine(DataFolder.Find(), "parts");

    /// <summary>How much has to be downloaded.</summary>
    public int Megabytes => _build.Value.Megabytes;

    internal string OwnPath => Path.Combine(Folder, _folder, OperatingSystem.IsWindows() ? _program + ".exe" : _program);
    internal bool IsThere => File.Exists(OwnPath);

    /// <summary>Downloads it if it is not there yet. Without a connection, one that the system has does too.</summary>
    internal async Task GetAsync(Action<double>? progress, CancellationToken stop)
    {
        await _gate.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            if (IsThere)
                return;
            try
            {
                await DownloadAsync(progress, stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && FromSystem(_program) is not null)
            {
                // Then that one is used this time.
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task DownloadAsync(Action<double>? progress, CancellationToken stop)
    {
        var build = _build.Value;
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
            await (build.Address.EndsWith(".tar.gz", StringComparison.Ordinal) ? UntarAsync(package, partial, stop) : UnzipAsync(package, partial, stop)).ConfigureAwait(false);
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

    private async Task UnzipAsync(Stream package, string to, CancellationToken stop)
    {
        using var files = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        await using var from = files.Entries.Single(entry => _isProgram(entry.FullName)).Open();
        await using var file = File.Create(to);
        await from.CopyToAsync(file, stop).ConfigureAwait(false);
    }

    private async Task UntarAsync(Stream package, string to, CancellationToken stop)
    {
        await using var unpacked = new GZipStream(package, CompressionMode.Decompress, leaveOpen: true);
        await using var files = new TarReader(unpacked);
        while (await files.GetNextEntryAsync(cancellationToken: stop).ConfigureAwait(false) is { } entry)
        {
            if (entry.DataStream is not { } from || !_isProgram(entry.Name))
                continue;
            await using var file = File.Create(to);
            await from.CopyToAsync(file, stop).ConfigureAwait(false);
            return;
        }

        throw new ConversionException("The download was damaged. Try again.");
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

    internal static string? FromSystem(string name)
    {
        string file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        string[] more = OperatingSystem.IsWindows() ? [] : ["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin"];
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Concat(more)
            .Where(Path.IsPathRooted).Select(folder => Path.Combine(folder, file)).FirstOrDefault(File.Exists);
    }
}
