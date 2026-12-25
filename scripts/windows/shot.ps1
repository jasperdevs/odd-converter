# Takes a picture of a window of a running program without bringing it to the front, with PrintWindow.
# Run it with Windows PowerShell (powershell.exe), which has System.Drawing in one piece.
# Usage: shot.ps1 -ProcessId 1234 -Out picture.png [-Title "part of the title"]
param([Parameter(Mandatory)][int]$ProcessId, [Parameter(Mandatory)][string]$Out, [string]$Title = "")
Add-Type -ReferencedAssemblies System.Drawing -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
public static class Shot {
    delegate bool EnumProc(IntPtr hwnd, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
    public static string Take(int pid, string title, string path) {
        SetProcessDpiAwarenessContext(new IntPtr(-4));
        IntPtr found = IntPtr.Zero; string name = "";
        EnumWindows((h, l) => {
            uint owner; GetWindowThreadProcessId(h, out owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            var text = new StringBuilder(256); GetWindowText(h, text, 256);
            RECT r; GetWindowRect(h, out r);
            if (r.R - r.L < 50 || (title.Length > 0 && text.ToString().IndexOf(title, StringComparison.OrdinalIgnoreCase) < 0)) return true;
            found = h; name = text.ToString(); return false;
        }, IntPtr.Zero);
        if (found == IntPtr.Zero) return "no window";
        RECT rect; GetWindowRect(found, out rect);
        using (var picture = new Bitmap(rect.R - rect.L, rect.B - rect.T))
        {
            using (var g = Graphics.FromImage(picture)) { var dc = g.GetHdc(); PrintWindow(found, dc, 2); g.ReleaseHdc(dc); }
            picture.Save(path);
        }
        return name + " " + (rect.R - rect.L) + "x" + (rect.B - rect.T);
    }
}
'@
[Shot]::Take($ProcessId, $Title, $Out)
