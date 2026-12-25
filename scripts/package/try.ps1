# Installs the packaged OddConverter, uses it as somebody new would, updates it and removes it again, and takes pictures
# of what it shows. For Actions, on a machine without anybody's files.
#
#   scripts/package/try.ps1 -Setup <setup.exe> -Zip <portable.zip> -Updates <folder with a newer version> -Pictures <folder>
param(
    [Parameter(Mandatory)] [string] $Setup,
    [Parameter(Mandatory)] [string] $Zip,
    [Parameter(Mandatory)] [string] $Updates,
    [Parameter(Mandatory)] [string] $Pictures
)

$ErrorActionPreference = 'Stop'
if (-not $env:CI) { throw 'This installs OddConverter. It is only for Actions.' }
$data = Join-Path $env:APPDATA 'OddConverter'
$app = Join-Path $env:LOCALAPPDATA 'JasperDevs.OddConverter'
$program = Join-Path $app 'current\OddConverter.exe'
$cli = Join-Path $app 'current\command\oddconverter.exe'
$work = Join-Path $env:RUNNER_TEMP 'try files'
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
New-Item -ItemType Directory -Force $Pictures, $work | Out-Null
$Pictures, $Updates = (Resolve-Path $Pictures).Path, (Resolve-Path $Updates).Path
$script:failed = $false

function Check([string] $what, [bool] $isTrue) {
    if ($isTrue) { "ok     $what" } else { "FAILED $what"; $script:failed = $true }
}

function Save-Look([string] $name, [int] $seconds) {
    Start-Sleep $seconds
    $screen = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $picture = [System.Drawing.Bitmap]::new($screen.Width, $screen.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($picture)
    $graphics.CopyFromScreen($screen.Location, [System.Drawing.Point]::Empty, $screen.Size)
    $picture.Save((Join-Path $Pictures "$name.png"))
    $graphics.Dispose()
    $picture.Dispose()
}

function Test-Running { $null -ne (Get-Process OddConverter -ErrorAction Ignore) }

function Stop-App {
    Get-Process OddConverter -ErrorAction Ignore | Stop-Process -Force
    while (Test-Running) { Start-Sleep -Milliseconds 100 }
}

# A .NET that the machine has for building must not be the one that is found: nobody has these.
Get-ChildItem Env:DOTNET_ROOT* | Remove-Item

"Setup: $([math]::Round((Get-Item $Setup).Length / 1MB, 1)) MB"
$run = Start-Process $Setup -ArgumentList '--silent' -Wait -PassThru
Check 'installs' ($run.ExitCode -eq 0 -and (Test-Path $program))
Save-Look '0-after-setup' 3
Stop-App

# The command line. The first sound downloads FFmpeg, as it does for everybody.
Copy-Item assets/oddconverter-square.png (Join-Path $work 'picture.png')
"a,b`n1,2`n" | Set-Content (Join-Path $work 'table.csv')
$tone = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $work 'tone.wav')))
$tone.Write([Text.Encoding]::ASCII.GetBytes('RIFF')); $tone.Write([int] 176436); $tone.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '))
$tone.Write([int] 16); $tone.Write([int16] 1); $tone.Write([int16] 1); $tone.Write([int] 44100); $tone.Write([int] 88200); $tone.Write([int16] 2); $tone.Write([int16] 16)
$tone.Write([Text.Encoding]::ASCII.GetBytes('data')); $tone.Write([int] 176400)
foreach ($i in 1..88200) { $tone.Write([int16] (9000 * [math]::Sin($i / 16))) }
$tone.Dispose()
& $cli (Join-Path $work 'tone.wav') --to mp3
& $cli (Join-Path $work 'picture.png') --to webp
& $cli (Join-Path $work 'table.csv') --to xlsx
$ffmpeg = (Get-ChildItem (Join-Path $data 'parts') -Recurse -Filter ffmpeg.exe).FullName
& $ffmpeg -v error -f lavfi -i testsrc2=s=1280x720:r=30:d=6 -c:v mpeg4 -q:v 3 (Join-Path $work 'video.avi')
& $cli (Join-Path $work 'video.avi') --fit 500KB
Check 'converts sound' (Test-Path (Join-Path $work 'tone.mp3'))
Check 'converts pictures' (Test-Path (Join-Path $work 'picture.webp'))
Check 'converts tables' (Test-Path (Join-Path $work 'table.xlsx'))
Check 'converts videos to a size' ((Get-Item (Join-Path $work 'video.mp4')).Length -le 500000)
& $cli (Join-Path $work 'nothing.png')
Check 'says no with an exit code' ($LASTEXITCODE -ne 0)

# The installer made the command. A new terminal gets its PATH from here.
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
Check 'every new terminal knows oddconverter' ((Get-Command oddconverter -ErrorAction Ignore).Source -eq $cli)
Push-Location $work
oddconverter *.png --to jpg
Check 'takes wildcards' (Test-Path picture.jpg)
cmd /c 'oddconverter - --to jpg < picture.png > piped.jpg'
Check 'reads and writes pipes' ((Get-FileHash piped.jpg).Hash -eq (Get-FileHash picture.jpg).Hash)
Check 'answers in JSON' ((oddconverter picture.png --to bmp --json | ConvertFrom-Json).state -eq 'converted')
oddconverter settings remove-location on
Check 'knows settings' ((oddconverter settings remove-location) -eq 'on')
oddconverter settings remove-location off
Check 'says where help is' ([bool]((oddconverter about) -match 'discord.gg'))
Check 'has completions' ([bool]((oddconverter completions powershell) -match 'remove-location'))
Check 'knows that it is in the terminal' ((oddconverter settings terminal) -eq 'on')
oddconverter settings terminal off
Check 'can be taken out of PATH' ([Environment]::GetEnvironmentVariable('Path', 'User') -notlike '*OddConverter*')
oddconverter settings terminal on
oddconverter open picture.png
Save-Look '1-from-terminal' 8
Check 'opens the window from a terminal' (Test-Running)
Stop-App
Pop-Location

# The app.
foreach ($n in 1..4) {
    $time = Measure-Command { $run = Start-Process $program -ArgumentList "--quit-when-shown `"$work\picture.png`"" -Wait -PassThru } # with a file, the main window comes first
    "start ${n}: $([int] $time.TotalMilliseconds) ms, ended with $($run.ExitCode)"
}
Start-Process $program
Save-Look '1-first-start' 8
Check 'stays open' (Test-Running)
Get-Process OddConverter | ForEach-Object { "memory: $([int] ($_.PrivateMemorySize64 / 1MB)) MB private, $([int] ($_.WorkingSet64 / 1MB)) MB in use" }
Start-Process $program -ArgumentList "`"$work\picture.png`" `"$work\video.avi`" `"$work\tone.wav`"" # hands them to the one that is open
Save-Look '2-files' 4
Check 'is one program' (@(Get-Process OddConverter).Count -eq 1)
# Explorer starts it once for each chosen file.
foreach ($n in 1..80) { Copy-Item (Join-Path $work 'picture.png') (Join-Path $work "many $n.png") }
foreach ($n in 1..80) { Start-Process $program -ArgumentList "`"$work\many $n.png`"" }
for ($i = 0; $i -lt 90 -and @(Get-Process OddConverter).Count -gt 1; $i++) { Start-Sleep 1 }
Check 'is still one program after 80 files at once' (@(Get-Process OddConverter).Count -eq 1)
Save-Look '2-many-files' 3
Stop-App
Remove-Item (Join-Path $work 'many *.png')

# The right-click menu, asked for as Explorer does.
oddconverter settings file-menu on
Check 'the menu is on' ((oddconverter settings file-menu) -eq 'on')
$item = (New-Object -ComObject Shell.Application).NameSpace($work).ParseName('picture.png')
$verb = $item.Verbs() | Where-Object { $_.Name.Replace('&', '') -eq 'Convert with OddConverter' }
Check 'is in the right-click menu' ($null -ne $verb)
if ($verb) { $verb.DoIt() }
Save-Look '3-from-menu' 8
Check 'opens from the right-click menu' (Test-Running)
Stop-App

# An update, from a server on this machine.
$server = Start-Process python -ArgumentList '-m http.server 8765 --bind 127.0.0.1' -WorkingDirectory $Updates -WindowStyle Hidden -PassThru
for ($i = 0; $i -lt 60 -and -not (Test-NetConnection 127.0.0.1 -Port 8765 -InformationLevel Quiet -WarningAction Ignore); $i++) { Start-Sleep 1 }
$env:ODDCONVERTER_UPDATES = 'http://127.0.0.1:8765'
Check 'finds the update from a terminal' ([bool]((oddconverter update --check) -match '99.0.0'))
$run = Start-Process $program -ArgumentList '--quit-when-updated' -Wait -PassThru
Check 'downloads the update' ($run.ExitCode -eq 0)
for ($i = 0; $i -lt 60 -and (Get-Process Update -ErrorAction Ignore); $i++) { Start-Sleep 1 }
Start-Sleep 2
Remove-Item Env:ODDCONVERTER_UPDATES
Check 'is the newer version' ((Get-Content (Join-Path $app 'current\sq.version') -Raw) -like '*99.0.0*')
Start-Process $program
Save-Look '4-updated' 8
Check 'runs after the update' (Test-Running)
Stop-App

# The portable version keeps everything in its folder, and updates itself too.
$portable = Join-Path $env:RUNNER_TEMP 'portable copy'
Expand-Archive $Zip $portable
$env:ODDCONVERTER_UPDATES = 'http://127.0.0.1:8765'
$run = Start-Process (Join-Path $portable 'OddConverter.exe') -PassThru
for ($i = 0; $i -lt 60 -and -not (Test-Path (Join-Path $portable 'OddConverter Data\settings.json')); $i++) { Start-Sleep 1 }
Check 'the portable version keeps its settings beside it' (Test-Path (Join-Path $portable 'OddConverter Data'))
Stop-App
& (Join-Path $portable 'current\command\oddconverter.exe') update
for ($i = 0; $i -lt 60 -and (Get-Process Update -ErrorAction Ignore); $i++) { Start-Sleep 1 }
Start-Sleep 2
Check 'the portable version updates itself, from a terminal' ((Get-Content (Join-Path $portable 'current\sq.version') -Raw) -like '*99.0.0*')
Stop-Process $server
Remove-Item Env:ODDCONVERTER_UPDATES

$run = Start-Process (Join-Path $app 'Update.exe') -ArgumentList '--silent', 'uninstall' -Wait -PassThru
Start-Sleep 5
Check 'is removed' (-not (Test-Path $program))
Check 'is not in the right-click menu any more' (-not (Test-Path 'HKCU:\Software\Classes\SystemFileAssociations\.png\shell\OddConverter'))
Check 'is not in PATH any more' ([Environment]::GetEnvironmentVariable('Path', 'User') -notlike '*OddConverter*')
Check 'keeps no FFmpeg' (-not (Test-Path (Join-Path $data 'parts')))
Check 'keeps the files' (Test-Path (Join-Path $work 'video.mp4'))

if (Test-Path (Join-Path $data 'logs')) {
    Copy-Item (Join-Path $data 'logs') (Join-Path $Pictures 'logs') -Recurse
    Get-ChildItem (Join-Path $data 'logs') | Get-Content | Select-String 'ERROR|WARN' | ForEach-Object { $_.Line }
}
exit $(if ($script:failed) { 1 } else { 0 }) # not that of the last program, which was meant to say no
