using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OddConverter.Engine;

/// <summary>Holds everything that is being converted, so that the computer is free for something else, and lets it go on.</summary>
public sealed partial class Pause : IDisposable
{
    private static readonly AsyncLocal<Pause?> Now = new();
    private readonly ManualResetEventSlim _goes = new(true);
    private readonly HashSet<Process> _programs = [];

    /// <summary>The one that the work of this moment follows.</summary>
    internal static Pause? Current { get => Now.Value; set => Now.Value = value; }

    public bool IsOn => !_goes.IsSet;

    public void Set(bool on)
    {
        lock (_programs)
        {
            if (on == IsOn)
                return;
            if (on)
                _goes.Reset();
            else
                _goes.Set();
            foreach (var program in _programs)
                Hold(program, on);
        }
    }

    /// <summary>Waits until it goes on.</summary>
    internal void Wait(CancellationToken stop) => _goes.Wait(stop);

    internal void Add(Process program)
    {
        lock (_programs)
        {
            _programs.Add(program);
            if (IsOn)
                Hold(program, true);
        }
    }

    internal void Remove(Process program)
    {
        lock (_programs)
            _programs.Remove(program);
    }

    private static void Hold(Process program, bool on)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                _ = on ? NtSuspendProcess(program.Handle) : NtResumeProcess(program.Handle);
            else
                _ = kill(program.Id, (on, OperatingSystem.IsMacOS()) switch { (true, true) => 17, (true, false) => 19, (false, true) => 19, _ => 18 });
        }
        catch (InvalidOperationException) { } // it ended already
    }

    public void Dispose() => _goes.Dispose();

    [DllImport("ntdll")] private static extern int NtSuspendProcess(nint process);
    [DllImport("ntdll")] private static extern int NtResumeProcess(nint process);
    [DllImport("libc")] private static extern int kill(int process, int signal);
}
