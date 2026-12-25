using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OddConverter.Services;

/// <summary>The computer does not go to sleep in the middle of a long conversion. The screen still may.</summary>
internal static partial class StayAwake
{
    public static IDisposable While()
    {
        if (OperatingSystem.IsWindows())
        {
            SetThreadExecutionState(0x80000001);
            return new Ends(() => SetThreadExecutionState(0x80000000));
        }

        // Both end by themselves with the program they are started for.
        int id = Environment.ProcessId;
        var helper = OperatingSystem.IsMacOS()
            ? Start("caffeinate", "-i", "-w", id.ToString())
            : Start("systemd-inhibit", "--what=sleep:idle", "--who=OddConverter", "--why=Converting files", "tail", $"--pid={id}", "-f", "/dev/null");
        return new Ends(() =>
        {
            try { helper?.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            helper?.Dispose();
        });
    }

    private static Process? Start(string program, params string[] arguments)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(program, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null; // nothing that could keep it awake, so it sleeps when it wants to
        }
    }

    private sealed class Ends(Action end) : IDisposable
    {
        public void Dispose() => end();
    }

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);
}
