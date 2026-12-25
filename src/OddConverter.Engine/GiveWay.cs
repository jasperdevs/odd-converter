using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;

namespace OddConverter.Engine;

/// <summary>
/// While files are converted, every other program goes first, so that the computer can still be used. What is there
/// already, such as the window and what draws it, stays where it was. Only what comes to convert goes behind it: the encoder
/// for AVIF puts all of its threads above others, and then "Cancel" was not heard for seconds. Only on Windows: elsewhere a
/// program may not go back to where it was.
/// </summary>
internal static class GiveWay
{
    private static readonly Lock Changing = new();
    private static readonly Dictionary<int, ThreadPriorityLevel> Before = [];
    private static int _times;

    public static IDisposable While() => new Now();

    [SupportedOSPlatform("windows")]
    private static void Begin()
    {
        try
        {
            using var us = Process.GetCurrentProcess();
            // Who started it with another one wants that.
            if (us.PriorityClass != ProcessPriorityClass.Normal)
                return;
            foreach (ProcessThread thread in us.Threads)
                Try(() =>
                {
                    var level = thread.PriorityLevel;
                    if (level is not (ThreadPriorityLevel.Normal or ThreadPriorityLevel.AboveNormal))
                        return;
                    // Two steps up in a program that goes one group down is about the same place.
                    thread.PriorityLevel = ThreadPriorityLevel.Highest;
                    Before[thread.Id] = level;
                });
            us.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
    }

    [SupportedOSPlatform("windows")]
    private static void End()
    {
        try
        {
            using var us = Process.GetCurrentProcess();
            if (us.PriorityClass == ProcessPriorityClass.BelowNormal && Before.Count > 0)
                us.PriorityClass = ProcessPriorityClass.Normal;
            foreach (ProcessThread thread in us.Threads)
                if (Before.TryGetValue(thread.Id, out var level))
                    Try(() => thread.PriorityLevel = level);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
        Before.Clear();
    }

    /// <summary>A thread can end at any time.</summary>
    private static void Try(Action change)
    {
        try { change(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException) { }
    }

    private sealed class Now : IDisposable
    {
        private bool _isOver;

        public Now()
        {
            lock (Changing)
                if (_times++ == 0 && OperatingSystem.IsWindows())
                    Begin();
        }

        public void Dispose()
        {
            lock (Changing)
            {
                if (_isOver)
                    return;
                _isOver = true;
                if (--_times == 0 && OperatingSystem.IsWindows())
                    End();
            }
        }
    }
}
