# Measures how long programs with a window need to show it, and what they use while nobody touches them.
#
#   scripts/speed/start.ps1 @{ OddConverter = 'C:\...\OddConverter.exe' } [-Runs 10]
#
# It opens and ends each program many times, so it is for the runners of GitHub and not for a computer somebody works on.
# The first start is said on its own: then Windows reads the program from the disk.
param([hashtable] $Programs, [int] $Runs = 10, [string] $Json)
$ErrorActionPreference = 'Stop'
Add-Type -Namespace Win -Name Api -MemberDefinition '
    public delegate bool Each(System.IntPtr window, System.IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnumWindows(Each each, System.IntPtr data);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsWindowVisible(System.IntPtr window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint process);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetWindowRect(System.IntPtr window, out Rect rect);
    struct Rect { public int L, T, R, B; }
    public static bool HasWindow(int wanted) {
        bool found = false;
        EnumWindows((window, data) => { uint process; Rect rect; GetWindowThreadProcessId(window, out process); if (process == wanted && IsWindowVisible(window) && GetWindowRect(window, out rect) && rect.R - rect.L > 200) found = true; return !found; }, System.IntPtr.Zero);
        return found;
    }'

function Start-Timed([string] $exe) {
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start([Diagnostics.ProcessStartInfo]@{ FileName = $exe; UseShellExecute = $false; WorkingDirectory = Split-Path $exe })
    while (-not [Win.Api]::HasWindow($process.Id)) {
        if ($process.HasExited -or $watch.Elapsed.TotalSeconds -gt 60) { throw "$exe showed no window." }
        Start-Sleep -Milliseconds 2
    }
    $null = $process.WaitForInputIdle(20000)
    @{ Process = $process; Milliseconds = $watch.ElapsedMilliseconds }
}

function Stop-Timed($process) {
    if (-not $process.HasExited) { $process.Kill($true); $process.WaitForExit() }
}

$results = foreach ($name in $Programs.Keys | Sort-Object) {
    $times = foreach ($n in 0..$Runs) {
        $start = Start-Timed $Programs[$name]
        if ($n -eq $Runs) {
            Start-Sleep 20
            $before = $start.Process.TotalProcessorTime
            Start-Sleep 20
            $start.Process.Refresh()
            $processor = ($start.Process.TotalProcessorTime - $before).TotalMilliseconds / 200
            $memory = (Get-CimInstance Win32_PerfFormattedData_PerfProc_Process -Filter "IDProcess=$($start.Process.Id)").WorkingSetPrivate
        }
        Stop-Timed $start.Process
        Start-Sleep -Milliseconds 700
        $start.Milliseconds
    }
    $warm = @($times | Select-Object -Skip 1 | Sort-Object)
    $result = [ordered]@{ Name = $name; First = $times[0]; Start = $warm[[int][Math]::Floor($warm.Count / 2)]; MemoryMB = [Math]::Round($memory / 1MB, 1); ProcessorPercent = [Math]::Round($processor, 2); All = $warm -join ' ' }
    Write-Host "$name`: first $($result.First) ms, then $($result.Start) ms ($($result.All)), $($result.MemoryMB) MB, $($result.ProcessorPercent) % of one core"
    [pscustomobject] $result
}
if ($Json) { $results | ConvertTo-Json | Set-Content $Json }
