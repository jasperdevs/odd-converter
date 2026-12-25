using System.Diagnostics;

namespace OddConverter.Engine;

/// <summary>
/// While files are converted, every other program goes first, so that the computer can still be used. AVIF alone starts many
/// threads of its own that take all cores. Only on Windows: elsewhere a program may not go back to where it was.
/// </summary>
internal static class GiveWay
{
    private static readonly Lock Changing = new();
    private static int _times;

    public static IDisposable While() => new Now();

    private static void Set(ProcessPriorityClass from, ProcessPriorityClass to)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            using var us = Process.GetCurrentProcess();
            // Who started it with another one wants that.
            if (us.PriorityClass == from)
                us.PriorityClass = to;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private sealed class Now : IDisposable
    {
        private bool _isOver;

        public Now()
        {
            lock (Changing)
                if (_times++ == 0)
                    Set(ProcessPriorityClass.Normal, ProcessPriorityClass.BelowNormal);
        }

        public void Dispose()
        {
            lock (Changing)
            {
                if (_isOver)
                    return;
                _isOver = true;
                if (--_times == 0)
                    Set(ProcessPriorityClass.BelowNormal, ProcessPriorityClass.Normal);
            }
        }
    }
}
