# Uses OddConverter on Windows as a person would, with the real mouse and keyboard, and films it. Then every moment at
# which something changed is put on a sheet, so that flashes, jumps and empty windows can be seen. For Actions only: it
# takes over the mouse.
#
#   scripts/look/tour.ps1 -Program <OddConverter.exe> -Ffmpeg <ffmpeg.exe> -Files <folder with files> -Out <folder>
param(
    [Parameter(Mandatory)] [string] $Program,
    [Parameter(Mandatory)] [string] $Ffmpeg,
    [Parameter(Mandatory)] [string] $Files,
    [Parameter(Mandatory)] [string] $Out,
    [string[]] $Only = @()
)

$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This takes over the mouse. It is only for Actions.' }
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Hand {
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] static extern void mouse_event(uint flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32")] public static extern bool MoveWindow(IntPtr window, int x, int y, int w, int h, bool paint);
    [DllImport("user32")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr window);
    public static void Down() { mouse_event(2, 0, 0, 0, IntPtr.Zero); }
    public static void Up() { mouse_event(4, 0, 0, 0, IntPtr.Zero); }
    public static void Wheel(int by) { mouse_event(0x800, 0, 0, by, IntPtr.Zero); }
}
'@
[Hand]::SetProcessDpiAwarenessContext([IntPtr] -4) | Out-Null
# Actions runs this behind other programs. A hand on a mouse does not get slower because the computer is busy.
[Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'High'
New-Item -ItemType Directory -Force $Out | Out-Null
$Out, $Files, $Program = (Resolve-Path $Out).Path, (Resolve-Path $Files).Path, (Resolve-Path $Program).Path
$env:ODDCONVERTER_FFMPEG = (Resolve-Path $Ffmpeg).Path
$log = Join-Path $Out 'tour.txt'
$A = [System.Windows.Automation.AutomationElement]
$Tree = [System.Windows.Automation.TreeScope]

function Note([string] $text) { $text; Add-Content $log $text }

# Filming

$script:camera = $null
$script:shell = New-Object -ComObject Shell.Application
function Start-Film([string] $name) {
    $info = [Diagnostics.ProcessStartInfo]::new($env:ODDCONVERTER_FFMPEG, "-hide_banner -loglevel error -y -f gdigrab -draw_mouse 1 -framerate 30 -i desktop -c:v libx264 -preset ultrafast -crf 12 -pix_fmt yuv444p `"$Out\$name.mkv`"")
    $info.RedirectStandardInput = $true
    $info.UseShellExecute = $false
    $script:camera = [Diagnostics.Process]::Start($info)
    Start-Sleep -Milliseconds 900
}

function Stop-Film {
    $script:camera.StandardInput.Write('q')
    if (-not $script:camera.WaitForExit(20000)) { $script:camera.Kill() }
}

# Finding and using things

function Find-Window([string] $title = 'OddConverter', [int] $seconds = 20) {
    for ($i = 0; $i -lt $seconds * 20; $i++) {
        $found = $A::RootElement.FindFirst($Tree::Children, [System.Windows.Automation.PropertyCondition]::new($A::NameProperty, $title))
        if ($found) { return $found }
        # One that belongs to another window is found within that.
        foreach ($window in $A::RootElement.FindAll($Tree::Children, [System.Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty, $script:app.Id))) {
            $found = $window.FindFirst($Tree::Children, [System.Windows.Automation.PropertyCondition]::new($A::NameProperty, $title))
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 50
    }
    Note "NOT FOUND: window $title"
}

function Find-Part([string] $name, $in = $null, [int] $seconds = 5, [switch] $quiet) {
    for ($i = 0; $i -lt $seconds * 10; $i++) {
        foreach ($root in @($in ?? $A::RootElement.FindAll($Tree::Children, [System.Windows.Automation.PropertyCondition]::new($A::ProcessIdProperty, $script:app.Id)))) {
            # With every core busy, looking through a long list can take longer than Windows waits.
            $found = try { $root.FindFirst($Tree::Descendants, [System.Windows.Automation.PropertyCondition]::new($A::NameProperty, $name)) } catch { Note "SLOW: $name" }
            if ($found) { return $found }
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $quiet) { Note "NOT FOUND: $name" }
}

# What the threads of the app do, for when it is slow to answer: how much each works in two seconds, and where it is.
function Look-Inside([string] $name) {
    $before = @{}
    $script:app.Refresh(); foreach ($one in $script:app.Threads) { $before[$one.Id] = $one.TotalProcessorTime.TotalMilliseconds }
    Start-Sleep 2; $script:app.Refresh()
    $script:app.Threads | ForEach-Object { [pscustomobject]@{ Id = '0x{0:X}' -f $_.Id; Now = $_.CurrentPriority; Base = $_.BasePriority; State = $_.ThreadState; Waits = $(if ($_.ThreadState -eq 'Wait') { $_.WaitReason }); Ms = [int]($_.TotalProcessorTime.TotalMilliseconds - $before[$_.Id]) } } |
        Sort-Object Ms -Descending | Format-Table -AutoSize | Out-String -Width 200 | Set-Content "$Out\$name-threads.txt"
    Get-Process | Sort-Object CPU -Descending | Select-Object -First 12 Name, Id, CPU, PriorityClass, @{ n = 'MB'; e = { [int]($_.WorkingSet64 / 1MB) } } | Format-Table -AutoSize | Out-String | Add-Content "$Out\$name-threads.txt"
    Get-CimInstance Win32_OperatingSystem | Select-Object FreePhysicalMemory, TotalVisibleMemorySize, FreeVirtualMemory | Format-List | Out-String | Add-Content "$Out\$name-threads.txt"
    dotnet-stack report -p $script:app.Id 2>&1 | Set-Content "$Out\$name-stacks.txt"
}

$script:x, $script:y = 400, 300
function Move-To([double] $toX, [double] $toY) {
    $fromX, $fromY = $script:x, $script:y
    foreach ($i in 1..12) { [Hand]::SetCursorPos([int]($fromX + ($toX - $fromX) * $i / 12), [int]($fromY + ($toY - $fromY) * $i / 12)) | Out-Null; Start-Sleep -Milliseconds 12 }
    $script:x, $script:y = $toX, $toY
}

function Click([string] $name, [int] $after = 700) {
    $looks = [Diagnostics.Stopwatch]::StartNew()
    $part = Find-Part $name
    if (-not $part) { return }
    # That is slow because of Windows' way to look through a window, and nobody who uses it waits for this.
    if ($looks.Elapsed.TotalSeconds -gt 3) { Note "FOUND AFTER $([int]$looks.Elapsed.TotalSeconds) s: $name" }
    $box = $part.Current.BoundingRectangle
    if ($box.IsEmpty) { Note "NOWHERE: $name"; return }
    Move-To ($box.X + $box.Width / 2) ($box.Y + $box.Height / 2)
    [Hand]::Down(); Start-Sleep -Milliseconds 40; [Hand]::Up()
    Start-Sleep -Milliseconds $after
}

function Drag([double] $x1, [double] $y1, [double] $x2, [double] $y2) {
    Move-To $x1 $y1; [Hand]::Down(); Move-To $x2 $y2; [Hand]::Up(); Start-Sleep -Milliseconds 500
}

function Press([string] $keys, [int] $after = 300) { [System.Windows.Forms.SendKeys]::SendWait($keys); Start-Sleep -Milliseconds $after }

function Start-Program([string[]] $with) {
    $info = [Diagnostics.ProcessStartInfo]::new($Program)
    $with | Where-Object { $_ } | ForEach-Object { $info.ArgumentList.Add($_) }
    [Diagnostics.Process]::Start($info)
}

function Open-App([string[]] $with = @()) {
    # Nothing else may lie in front of it: a browser that shows its first page, or the window of the runner.
    Get-Process chrome, msedge -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $script:shell.MinimizeAll()
    Start-Sleep -Milliseconds 400
    $script:app = Start-Program $with
    $window = Find-Window
    if ($window) { [Hand]::SetForegroundWindow([IntPtr] $window.Current.NativeWindowHandle) | Out-Null }
}

# A second start gives its files to the window that is open, and ends.
function Add-ToApp([string[]] $with) { (Start-Program $with).WaitForExit(15000) | Out-Null }

function Close-App {
    if (-not $script:app.HasExited) { $script:app.CloseMainWindow() | Out-Null }
    if (-not $script:app.WaitForExit(8000)) { Note 'DID NOT CLOSE'; $script:app.Kill() }
}

function Wait-For([string] $name, [int] $seconds) { for ($i = 0; $i -lt $seconds; $i++) { if (Find-Part $name -seconds 1 -quiet) { return } }; Note "NEVER CAME: $name" }

function Scene([string] $name, [scriptblock] $do) {
    if ($Only.Count -and $name -notin $Only) { return }
    Note "== $name"
    Start-Film $name
    try { & $do } catch { Note "ERROR: $_" }
    Stop-Film
    try { Close-App } catch { }
    Get-Process OddConverter -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

. (Join-Path $PSScriptRoot 'scenes.ps1')

python (Join-Path $PSScriptRoot 'sheets.py') $Out $env:ODDCONVERTER_FFMPEG
exit 0
