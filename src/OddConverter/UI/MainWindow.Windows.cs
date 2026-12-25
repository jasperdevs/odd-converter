using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Shell;

namespace OddConverter.UI;

internal sealed partial class MainWindow
{
    partial void ShowOnTaskbarButton(double? progress)
    {
        TaskbarItemInfo ??= new TaskbarItemInfo();
        TaskbarItemInfo.ProgressState = progress is null ? TaskbarItemProgressState.None : TaskbarItemProgressState.Normal;
        TaskbarItemInfo.ProgressValue = progress ?? 0;
    }

    partial void TellFinished()
    {
        if (IsActive || new WindowInteropHelper(this).Handle is not (not 0 and var handle))
            return;
        // The button blinks until the window is opened.
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = handle, Flags = 2 | 12, Count = 3 };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags, Count, Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
