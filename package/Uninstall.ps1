# Hallow Net uninstaller (run from Windows Settings > Apps, or directly).
# The history and timeline (%LOCALAPPDATA%\HallowNet) are always removed. Your settings are kept only if you say so.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Hallow Net'
Add-Type -AssemblyName System.Windows.Forms
$keep = [System.Windows.Forms.MessageBox]::Show("Uninstall Hallow Net?`n`nKeep your settings (ping targets, alerts, look) in case you reinstall?`n`nThe 24-hour history and the timeline are removed either way.", 'Uninstall Hallow Net', 'YesNoCancel', 'Question')
if ($keep -eq 'Cancel') { return }
$exe = Join-Path $dest 'HallowNet.exe'
# quitting stops the per-app helper (and its trace) cleanly
if ((Get-Process HallowNet -ErrorAction SilentlyContinue) -and (Test-Path $exe)) { & $exe --cmd quit | Out-Null; Start-Sleep -Seconds 2 }
Get-Process HallowNet -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 600
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) { Remove-Item (Join-Path $dir 'Hallow Net.lnk') -ErrorAction SilentlyContinue }
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'HallowNet' -ErrorAction SilentlyContinue
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HallowNet' -Recurse -ErrorAction SilentlyContinue
# history, timeline, per-game / per-app history and (1.5) the checks under load: file by file, then the folder if it's empty
$h = Join-Path $env:LOCALAPPDATA 'HallowNet'
foreach ($n in 'history.csv', 'history.csv.tmp', 'timeline.csv', 'timeline.csv.tmp', 'games.csv', 'games.csv.tmp', 'apps.csv', 'apps.csv.tmp', 'load.csv', 'load.csv.tmp', 'outages.csv', 'outages.csv.tmp', 'outages.csv.old') { Remove-Item (Join-Path $h $n) -Force -ErrorAction SilentlyContinue }
if ((Test-Path $h) -and -not (Get-ChildItem $h -Force)) { Remove-Item $h -Force -ErrorAction SilentlyContinue }
if ($keep -eq 'No') { Remove-Item (Join-Path $env:APPDATA 'HallowNet') -Recurse -Force -ErrorAction SilentlyContinue }
# the folder holds this script, so remove it a moment after we exit
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show('Hallow Net is uninstalled, and its history is gone.', 'Hallow Net') | Out-Null
