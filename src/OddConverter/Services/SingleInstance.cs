using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace OddConverter.Services;

/// <summary>
/// One window for everything. The right-click menu starts OddConverter once for every chosen file, and all but the first
/// hand theirs over and end.
/// </summary>
internal static partial class SingleInstance
{
    private static FileStream? _held;

    /// <summary>A copy with other settings, like a portable one or a test, is another program.</summary>
    private static string Name => "OddConverter-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AppPaths.Data + Environment.UserName)))[..16];

    /// <summary>Whether this is the first one. It keeps that until it ends, even if it crashes.</summary>
    public static bool TryBeFirst()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            _held = new FileStream(Path.Combine(AppPaths.Data, "running"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return !OperatingSystem.IsWindows(); // while the file is being deleted, Windows says this
        }
    }

    /// <summary>Gives the files to the OddConverter that is open, which comes to the front.</summary>
    public static bool HandOver(IEnumerable<string> files)
    {
        LetComeToFront();
        // The first one may still be starting.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                pipe.Connect(3000);
                using var writer = new StreamWriter(pipe, new UTF8Encoding(false));
                foreach (var file in files)
                    writer.Write(file + "\0");
                return true;
            }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                Log.Warning("instance.hand-over", ex.Message);
            }
        }

        return false;
    }

    /// <summary>Windows only lets the program come to the front that someone just started, so that one has to pass it on.</summary>
    static partial void LetComeToFront();

    /// <param name="received">Called on another thread.</param>
    public static void Listen(Action<string[]> received) => _ = Task.Run(async () =>
    {
        NamedPipeServerStream? pipe = null;
        while (true)
        {
            try
            {
                pipe ??= Open();
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                // On Linux and macOS everyone who waits is lost when the last pipe closes, so the next one opens first.
                var connected = pipe;
                pipe = null;
                try { pipe = Open(); }
                finally { _ = ReceiveAsync(connected, received); }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warning("instance.listen", ex.Message);
                pipe?.Dispose();
                pipe = null;
                await Task.Delay(250).ConfigureAwait(false);
            }
        }
    });

    private static NamedPipeServerStream Open() => new(Name, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    private static async Task ReceiveAsync(NamedPipeServerStream pipe, Action<string[]> received)
    {
        try
        {
            using var reader = new StreamReader(pipe, new UTF8Encoding(false));
            received((await reader.ReadToEndAsync().ConfigureAwait(false)).Split('\0', StringSplitOptions.RemoveEmptyEntries));
        }
        catch (IOException ex)
        {
            Log.Warning("instance.receive", ex.Message);
        }
    }
}
