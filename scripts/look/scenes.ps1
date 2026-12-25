# What tour.ps1 does in the app, one film for each.

$photos = Get-ChildItem $Files -Filter *.heic | Select-Object -First 3 -ExpandProperty FullName
function Set-Dark([bool] $on) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    foreach ($name in 'AppsUseLightTheme', 'SystemUsesLightTheme') { Set-ItemProperty $key $name ([int](-not $on)) }
    Start-Sleep 2
}

# The runner says something about its memory, and that lies in the middle of the screen.
$note = $A::RootElement.FindFirst($Tree::Children, [System.Windows.Automation.PropertyCondition]::new($A::NameProperty, 'System Properties'))
if ($note) { $note.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }

foreach ($dark in $false, $true) {
    Set-Dark $dark
    $look = $dark ? 'dark' : 'light'
    Scene "start-$look" {
        Remove-Item "$env:APPDATA\OddConverter\settings.json" -ErrorAction SilentlyContinue # as for somebody new
        Open-App; Start-Sleep 2
        Click 'Get started' 2000
    }
    Scene "settings-$look" {
        Open-App; Start-Sleep 1
        Click 'Settings' 1500
        foreach ($page in 'Converting', 'About', 'General') { Click $page 900 }
        Click 'Find a setting' 300; Press 'graph' 900; Press '{ENTER}' 1500
    }
    Scene "add-$look" {
        Open-App; Start-Sleep 1
        Add-ToApp (@($photos) + "$Files\Birthday party.mov" + "$Files\Budget.csv" + "$Files\Summer")
        Start-Sleep 6
    }
}

Scene 'choose' {
    Open-App $photos; Start-Sleep 2
    Click 'Convert to' 600; Press '{DOWN}'; Press '{DOWN}'; Press '{ENTER}' 600
    Click 'Quality and size' 600; Press '{DOWN}'; Press '{ENTER}' 1500
    Click 'More options' 900; Click 'Fewer options' 900
}

Scene 'one-file' {
    Open-App $photos; Start-Sleep 2
    Click 'Convert to: WebP' 700; Press '{DOWN}'; Press '{DOWN}'; Press '{ENTER}' 900
    Click 'Preview and edit' 2500
    Click 'Turn right' 900; Click 'Mirror' 900
    Click 'Crop' 600; Press '{DOWN}'; Press '{DOWN}'; Press '{ENTER}' 900
    $view = Find-Window ([IO.Path]::GetFileName($photos[0]))
    if ($view) { $box = $view.Current.BoundingRectangle; $cx, $cy = ($box.X + $box.Width / 2), ($box.Y + $box.Height * 0.4); Drag $cx $cy ($cx + 80) ($cy + 40) }
    Click 'Compare' 2500
    if ($view) { Drag $cx $cy ($cx - 200) $cy; Drag ($cx - 200) $cy ($cx + 200) $cy }
    Click 'Done' 1500
}

Scene 'cut' {
    Open-App "$Files\Birthday party.mov"; Start-Sleep 2
    Click 'Preview and edit' 5000
    $view = Find-Window 'Birthday party.mov'
    # The strip has no name of its own. It lies above the box for the start.
    $box = (Find-Part 'Start' $view).Current.BoundingRectangle; $all = $view.Current.BoundingRectangle
    if ($box) { $y = $box.Y - 75; $left = $all.X + 27; $right = $all.Right - 27; $width = $right - $left; Drag $left $y ($left + $width * 0.3) $y; Start-Sleep 2; Drag $right $y ($left + $width * 0.7) $y; Start-Sleep 3 }
    Click 'Play' 2500; Click 'Pause' 1000
    Click 'Done' 1500
    Click 'Convert' 6000
}

Scene 'preset' {
    Open-App $photos; Start-Sleep 2
    Click 'More options' 900
    Click 'Longest side, in pixels' 300; Press '800' 900
    Click 'Quality and size' 600; Press '{END}'; Press '{ENTER}' 1200
    Press 'For the shop'; Press '{ENTER}' 1200
    Click 'Settings' 1200; Click 'Converting' 900
}

Scene 'convert' {
    Open-App (@($photos) + "$Files\Summer"); Start-Sleep 3
    Click 'Convert' 200
    Wait-For 'Start over' 300; Start-Sleep 1
    Click 'Start over' 900
}

Scene 'pause' {
    Open-App "$Files\Birthday party.mov", "$Files\Lecture 01.mkv"; Start-Sleep 3
    Click 'Convert to' 600; Press 'web'; Press '{ENTER}' 900 # what plays everywhere is only copied, and that is done too soon
    Click 'Convert' 5000
    Click 'Pause' 2500; Click 'Resume' 2500
    Add-ToApp $photos; Start-Sleep 2
    Click 'Stop only this one' 2000
    Click 'Cancel' 2000
}

Scene 'cancel' {
    Open-App "$Files\Birthday party.mov", "$Files\Lecture 01.mkv"; Start-Sleep 3
    Click 'Convert to' 600; Press 'web'; Press '{ENTER}' 900
    Click 'Convert' 2500
    Click 'Cancel' 2000
    Click 'Try again' 2000
    $script:app.CloseMainWindow() | Out-Null; Start-Sleep 1
    Click 'Keep going' 1500
    $script:app.CloseMainWindow() | Out-Null; Start-Sleep 1
    Click 'Stop' 2500
}

Scene 'sizes' {
    Open-App (@($photos) + "$Files\Birthday party.mov"); $window = Find-Window; Start-Sleep 2
    $handle = [IntPtr] $window.Current.NativeWindowHandle
    foreach ($i in 0..20) { [Hand]::MoveWindow($handle, 10, 10, 900 - $i * 20, 700 - $i * 15, $true) | Out-Null; Start-Sleep -Milliseconds 40 }
    Start-Sleep 1
    [Hand]::MoveWindow($handle, 0, 0, 1000, 740, $true) | Out-Null; Start-Sleep 1
    Click 'More options' 900
}

Scene 'many' {
    $many = New-Item -ItemType Directory -Force "$Out\many"
    foreach ($i in 1..3000) { [IO.File]::Copy($photos[$i % 3], "$many\Photo $i.heic", $true) }
    Open-App; Start-Sleep 1
    Add-ToApp "$many"; Start-Sleep 5
    # AVIF is the most work, and starts the most threads.
    Click 'Convert to' 600; Press '{HOME}'; Press '{DOWN 3}'; Press '{ENTER}' 1500
    foreach ($i in 1..15) { [Hand]::Wheel(-360); Start-Sleep -Milliseconds 60 }
    Click 'Convert' 6000
    # The place of the button is known from "Convert", which was there before. So this is how fast the app itself answers.
    if ($env:ODDCONVERTER_LOOK_INSIDE) { Look-Inside 'busy' }
    $answer = [Diagnostics.Stopwatch]::StartNew()
    [Hand]::Down(); Start-Sleep -Milliseconds 40; [Hand]::Up()
    if ($env:ODDCONVERTER_LOOK_INSIDE) { Start-Sleep 1; Look-Inside 'clicked' }
    Find-Part 'Try again' $null 60 | Out-Null
    Note "stopped after $([math]::Round($answer.Elapsed.TotalSeconds, 1)) s"; Start-Sleep 2
    Remove-Item -Recurse -Force "$many"
}

Scene 'keyboard' {
    Open-App $photos; Start-Sleep 2
    foreach ($i in 1..12) { Press '{TAB}' 350 }
    Press '{ESC}'
}
