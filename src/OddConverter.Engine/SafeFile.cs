namespace OddConverter.Engine;

/// <summary>
/// Writes results so that nothing is ever lost: everything is written under another name in the folder it belongs to, and
/// gets its own name once it is complete. A name that is taken is never used.
/// </summary>
internal sealed class SafeFile : IDisposable
{
    private readonly string _folder, _hidden;

    /// <summary>What to write to. It is there already, and empty.</summary>
    public string Path { get; }

    /// <param name="extension">With its dot, or empty for a folder.</param>
    public SafeFile(string folder, string extension)
    {
        _folder = folder;
        // A hidden file can't be written over on Windows, so it is the folder around it that nobody sees.
        _hidden = System.IO.Path.Combine(folder, $".oddconverter-{Guid.NewGuid():N}");
        Path = System.IO.Path.Combine(_hidden, "result" + extension);
        try
        {
            Unfinished.Add(_hidden);
            var made = Directory.CreateDirectory(_hidden);
            if (OperatingSystem.IsWindows())
                made.Attributes |= FileAttributes.Hidden;
            if (extension.Length == 0)
                Directory.CreateDirectory(Path);
            else
                using (File.Create(Path)) { } // finds out now whether this is allowed, and not after an hour
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            Dispose();
            throw new ConversionException(Problems.Explain(ex) == Problems.Full ? Problems.Full : Problems.NoSaving, ex);
        }
    }

    /// <summary>Gives the complete file the name it should have.</summary>
    /// <param name="extension">With its dot, or empty for a folder.</param>
    public string Keep(Source source, Options options, string extension, CancellationToken stop) =>
        Keep(options.NameFor(source), extension.Length > 0 && options.FileName is { } own ? System.IO.Path.GetExtension(own) : extension, options.KeepDates ? source : null, stop, options.Replace);

    /// <summary>Gives the complete file its name, with a number if that is taken.</summary>
    /// <returns>Where it is now.</returns>
    public string Keep(string name, string extension, Source? datesOf = null, CancellationToken stop = default, Replacing? replace = null)
    {
        stop.ThrowIfCancellationRequested();
        bool isFolder = Directory.Exists(Path);
        // Windows leaves out a space or a dot at the end of a folder, so nobody would find it under that name.
        if (isFolder && name.TrimEnd(' ', '.') is { Length: > 0 } clean)
            name = clean;
        if (datesOf is not null)
            CopyDates(datesOf.Path, isFolder ? Directory.GetFiles(Path) : [Path]);
        for (int number = 1; ; number++)
        {
            string target = System.IO.Path.Combine(_folder, number == 1 ? name + extension : $"{name} ({number}){extension}");
            // A folder may have more in it than what is made now, so it is never replaced.
            if (Directory.Exists(target) || File.Exists(target) && (isFolder || replace is null) || replace?.Claim(target) == false)
                continue;
            try
            {
                WhenFree(() =>
                {
                    if (isFolder)
                        Directory.Move(Path, target);
                    else
                        File.Move(Path, target, overwrite: replace is not null);
                }, stop);
                return target;
            }
            catch (IOException) when (number < 10_000 && (File.Exists(target) || Directory.Exists(target)))
            {
                // Someone else took the name in this moment.
            }
        }
    }

    /// <summary>Virus scanners open new files for a moment, and Windows moves nothing that is open. So this tries for a few seconds.</summary>
    internal static void WhenFree(Action move, CancellationToken stop)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                move();
                return;
            }
            catch (Exception ex) when (OperatingSystem.IsWindows() && ex is IOException or UnauthorizedAccessException && (ex.HResult & 0xFFFF) is 5 or 32 or 33)
            {
                if (attempt == 80)
                    throw new ConversionException(Problems.InUse, ex);
                stop.WaitHandle.WaitOne(100);
                stop.ThrowIfCancellationRequested();
            }
        }
    }

    private static void CopyDates(string from, string[] files)
    {
        try
        {
            DateTime written = File.GetLastWriteTimeUtc(from), created = File.GetCreationTimeUtc(from);
            foreach (var file in files)
            {
                File.SetLastWriteTimeUtc(file, written);
                if (!OperatingSystem.IsLinux())
                    File.SetCreationTimeUtc(file, created);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Some network drives have no dates to set. The file is still good.
        }
    }

    public void Dispose()
    {
        Delete(_hidden);
        if (!Directory.Exists(_hidden))
            Unfinished.Remove(_hidden);
    }

    internal static void Delete(string path)
    {
        // A program that was just stopped may hold on to its file for a moment.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else
                    File.Delete(path);
                return;
            }
            catch (DirectoryNotFoundException)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }
}

/// <summary>Remembers what is being written, so that a power cut leaves nothing behind for good.</summary>
public static class Unfinished
{
    private static readonly HashSet<string> Now = [];
    private static readonly object Gate = new();
    private static string? _file;

    /// <summary>Deletes what an earlier run could not finish, and keeps the list in this file from now on.</summary>
    /// <param name="folder">Every running program has a list of its own in there.</param>
    public static void CleanUp(string folder)
    {
        DeleteTemporary(System.IO.Path.GetTempPath());
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, "*.unfinished"))
            {
                if (int.TryParse(System.IO.Path.GetFileNameWithoutExtension(old), out int id) && id != Environment.ProcessId && IsRunning(id))
                    continue;
                foreach (var path in File.ReadAllLines(old))
                    if (System.IO.Path.GetFileName(path).StartsWith(".oddconverter-", StringComparison.Ordinal))
                        SafeFile.Delete(path);
                File.Delete(old);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        lock (Gate)
            _file = System.IO.Path.Combine(folder, $"{Environment.ProcessId}.unfinished");
    }

    /// <summary>Whether another OddConverter is writing files right now.</summary>
    public static bool IsAnyoneBusy(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.GetFiles(folder, "*.unfinished").Any(list => int.TryParse(System.IO.Path.GetFileNameWithoutExtension(list), out int id) && id != Environment.ProcessId && IsRunning(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What a run that was ended by force left in the folder for temporary files.</summary>
    internal static void DeleteTemporary(string folder)
    {
        try
        {
            foreach (var old in Directory.GetDirectories(folder, "oddconverter-*"))
                if (System.IO.Path.GetFileName(old).Split('-') is [_, var number, _] && int.TryParse(number, out int id) && !IsRunning(id) && Directory.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1))
                    SafeFile.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsRunning(int id)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(id);
            return process.ProcessName.Contains("odd", StringComparison.OrdinalIgnoreCase) || process.ProcessName.Contains("dotnet", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    internal static void Add(string path) => Change(() => Now.Add(path));
    internal static void Remove(string path) => Change(() => Now.Remove(path));

    private static void Change(Func<bool> change)
    {
        lock (Gate)
        {
            if (!change() || _file is null)
                return;
            try
            {
                if (Now.Count == 0)
                    File.Delete(_file);
                else
                    File.WriteAllLines(_file, Now);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
