# Removes HardwareStatsViewer from Windows, for the current user.
#
#   irm https://raw.githubusercontent.com/brunoalonso/HardwareStatsViewer/main/uninstall.ps1 | iex

& {
    $ErrorActionPreference = 'Stop'
    $name = 'HardwareStatsViewer'
    $folder = Join-Path $env:LOCALAPPDATA $name
    $exe = Join-Path $folder "$name.exe"
    $data = Join-Path $env:USERPROFILE '.hardware-stats-viewer'
    $runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

    $running = Get-Process $name -ErrorAction SilentlyContinue | Where-Object Path -eq $exe
    if ($running) {
        $running | Stop-Process -Force
        $running | Wait-Process -Timeout 10
        Write-Host 'Closed the overlay.'
    }
    if ((Get-ItemProperty $runKey -ErrorAction SilentlyContinue).$name -eq "`"$exe`"") {
        Remove-ItemProperty $runKey $name
    }

    # Switch the tray icon off in the taskbar settings. The entry itself has to stay, because
    # Windows would not add it again on a new install.
    Get-ChildItem 'HKCU:\Control Panel\NotifyIconSettings' -ErrorAction SilentlyContinue |
        Where-Object { $_.GetValue('ExecutablePath') -eq $exe } |
        ForEach-Object { Remove-ItemProperty $_.PSPath IsPromoted -ErrorAction SilentlyContinue }

    if (Test-Path $folder) {
        # Windows keeps the program locked for a moment after it closes
        for ($i = 0; $i -lt 50 -and (Test-Path $folder); $i++) {
            if ($i) { Start-Sleep -Milliseconds 200 }
            Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
        }
        if (Test-Path $folder) { Write-Host "Could not delete $folder because it is in use. Delete it yourself later." }
        else { Write-Host "Deleted $folder" }
    }

    if (Get-Process $name -ErrorAction SilentlyContinue) {
        Write-Host "Another copy is running from a different folder, so your log and settings stay in $data"
    }
    elseif (Test-Path $data) {
        if ((Read-Host 'Delete your log and settings too? [y/N]') -in 'y', 'yes') {
            Remove-Item $data -Recurse -Force
            Write-Host "Deleted $data"
        }
        else {
            Write-Host "Kept your log and settings in $data"
        }
    }
    Write-Host 'Done.'
}
