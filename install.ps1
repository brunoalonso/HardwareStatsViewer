# Installs the latest release on Windows, for the current user. Run it again to update.
#
#   irm https://raw.githubusercontent.com/brunoalonso/HardwareStatsViewer/main/install.ps1 | iex

& {
    $ErrorActionPreference = 'Stop'
    $ProgressPreference = 'SilentlyContinue' # showing it slows the download down a lot
    $name = 'HardwareStatsViewer'
    $folder = Join-Path $env:LOCALAPPDATA $name
    $exe = Join-Path $folder "$name.exe"
    $zip = Join-Path $env:TEMP "$name-$PID.zip"

    Write-Host "Downloading $name..."
    try {
        Invoke-WebRequest "https://github.com/brunoalonso/$name/releases/latest/download/$name.zip" -OutFile $zip -UseBasicParsing

        # The file of a running overlay cannot be replaced
        $running = Get-Process $name -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
        if ($running) {
            $running | Stop-Process -Force
            $running | Wait-Process -Timeout 10
            # Windows keeps the program locked for a moment after it closes
            for ($i = 0; $i -lt 50 -and (Test-Path $exe); $i++) {
                if ($i) { Start-Sleep -Milliseconds 200 }
                Remove-Item $exe -ErrorAction SilentlyContinue
            }
        }
        Expand-Archive $zip $folder -Force
    }
    finally {
        if (Test-Path $zip) { Remove-Item $zip }
    }
    Write-Host "Installed in $folder"

    if (Get-Process $name -ErrorAction SilentlyContinue) {
        Write-Host 'The overlay is already running from another folder. Exit it from its tray icon, then start:'
        Write-Host "  $exe"
    }
    else {
        Start-Process $exe
        Write-Host 'Started the overlay. Its settings are in the tray icon, also to start it with Windows.'

        # Windows hides new tray icons. Show this one, unless it was switched on or off before.
        # On a first install, Windows adds the entry a moment after the overlay starts.
        $icons = 'HKCU:\Control Panel\NotifyIconSettings'
        for ($i = 0; $i -lt 50 -and (Test-Path $icons); $i++) {
            if ($i) { Start-Sleep -Milliseconds 200 }
            $entries = Get-ChildItem $icons | Where-Object { $_.GetValue('ExecutablePath') -eq $exe }
            if ($entries) { break }
        }
        foreach ($entry in $entries) {
            if ($null -eq $entry.GetValue('IsPromoted')) { Set-ItemProperty $entry.PSPath IsPromoted 1 -Type DWord }
        }
    }
}
