# Starts a program, takes a picture of its window with shot.ps1, and stops it again. For looking at a window while developing.
param([Parameter(Mandatory)][string]$Exe, [Parameter(Mandatory)][string]$Out, [string]$Arguments = "", [int]$Wait = 4, [string]$Title = "")
$start = @{ FilePath = $Exe; PassThru = $true }
if ($Arguments) { $start.ArgumentList = $Arguments }
$p = Start-Process @start
Start-Sleep $Wait
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\shot.ps1" -ProcessId $p.Id -Out $Out -Title $Title
Stop-Process -Id $p.Id -ErrorAction SilentlyContinue
