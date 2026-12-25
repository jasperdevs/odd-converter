# What tour.ps1 does in the app, one film for each.

$photos = Get-ChildItem $Files -Filter *.heic | Select-Object -First 3 -ExpandProperty FullName
function Set-Dark([bool] $on) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    foreach ($name in 'AppsUseLightTheme', 'SystemUsesLightTheme') { Set-ItemProperty $key $name ([int](-not $on)) }
    Start-Sleep 1
}

foreach ($dark in $true, $false) {
    Set-Dark $dark
    $look = $dark ? 'dark' : 'light'
    Scene "start-$look" { Open-App; Find-Window | Out-Null; Start-Sleep 2 }
    Scene "settings-$look" {
        Open-App; Find-Window | Out-Null; Start-Sleep 1
        Click 'Settings' 1500
        foreach ($page in 'Converting', 'About', 'General') { Click $page 900 }
    }
    Scene "add-$look" {
        Open-App; Find-Window | Out-Null; Start-Sleep 1
        Open-App (@($photos) + "$Files\Birthday party.mov" + "$Files\Budget.csv" + "$Files\Summer")
        Start-Sleep 5
    }
}
Set-Dark $true

Scene 'choose' {
    Open-App $photos; Find-Window | Out-Null; Start-Sleep 2
    Click 'Convert to' 600; Press '{DOWN}'; Press '{DOWN}'; Press '{ENTER}' 600
    Click 'Quality and size' 600; Press '{DOWN}'; Press '{ENTER}' 600
    Click 'More options' 900; Click 'Fewer options' 900
}

Scene 'convert' {
    Open-App (@($photos) + "$Files\Summer"); Find-Window | Out-Null; Start-Sleep 3
    Click 'Convert' 200
    Wait-For 'Show in folder' 90; Start-Sleep 1
    Click 'Start over' 900
}

Scene 'cancel' {
    Open-App "$Files\Birthday party.mov", "$Files\Lecture 01.mkv"; Find-Window | Out-Null; Start-Sleep 3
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

Scene 'keyboard' {
    Open-App $photos; Find-Window | Out-Null; Start-Sleep 2
    foreach ($i in 1..9) { Press '{TAB}' 350 }
    Press '{ESC}'
}
