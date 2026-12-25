using System.Runtime.InteropServices;

namespace OddConverter.Services;

internal static partial class SingleInstance
{
    private const int AnyProgram = -1;

    static partial void LetComeToFront() => AllowSetForegroundWindow(AnyProgram);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int process);
}
