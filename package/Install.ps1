# Hallow Net installer: copies the app to your user folder (no admin needed) and adds Start menu + Desktop shortcuts.
# Hallow Net only measures - it never changes a network setting, firewall rule or adapter.
#   Install.ps1 [-NoStart]   (-NoStart: don't open the app afterwards)
param([switch]$NoStart)
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Hallow Net'
New-Item -ItemType Directory -Force $dest | Out-Null
$exe = Join-Path $dest 'HallowNet.exe'
# a running copy is asked to quit first (it stops its helper and saves the history)
$wasRunning = [bool](Get-Process HallowNet -ErrorAction SilentlyContinue)
if ($wasRunning -and (Test-Path $exe)) { & $exe --cmd quit | Out-Null; Start-Sleep -Seconds 2 }
Get-Process HallowNet -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500
Copy-Item (Join-Path $PSScriptRoot 'HallowNet.exe') $dest -Force
foreach ($f in 'README.txt', 'Uninstall.ps1', 'FontAwesome-LICENSE.txt') { Copy-Item (Join-Path $PSScriptRoot $f) $dest -Force -ErrorAction SilentlyContinue }
# Windows Settings > Apps entry (per user, no admin)
$u = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HallowNet'
New-Item $u -Force | Out-Null
$ver = (Get-Item $exe).VersionInfo.FileVersion -replace '\.0\.0$', ''
$vals = @{ DisplayName = 'Hallow Net'; DisplayVersion = $ver; Publisher = 'Hallow'; DisplayIcon = $exe; InstallLocation = $dest
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$(Join-Path $dest 'Uninstall.ps1')`""
    URLInfoAbout = 'https://github.com/Dom428/hallow-net' }
foreach ($k in $vals.Keys) { Set-ItemProperty $u -Name $k -Value $vals[$k] }
Set-ItemProperty $u -Name NoModify -Value 1 -Type DWord; Set-ItemProperty $u -Name NoRepair -Value 1 -Type DWord
Set-ItemProperty $u -Name EstimatedSize -Value ([int]((Get-Item $exe).Length / 1KB)) -Type DWord
# shortcuts (Hallow Net puts its toast ID, Hallow.Net, on the Start menu one when it starts)
$w = New-Object -ComObject WScript.Shell
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) {
    $s = $w.CreateShortcut((Join-Path $dir 'Hallow Net.lnk'))
    $s.TargetPath = $exe; $s.WorkingDirectory = $dest; $s.Description = 'What your connection is really doing: speeds, apps, ping, and Wi-Fi vs internet vs game'; $s.Save()
}
if ($NoStart) { Write-Host "Hallow Net is installed. It's in your Start menu and on your Desktop."; return }
if ($wasRunning) { Start-Process $exe -ArgumentList '--tray' } else { Start-Process $exe }
Write-Host "Hallow Net is installed and running. It's in your Start menu, on your Desktop and in the tray."
Write-Host "Per-app bandwidth is off: switch it on in Settings if you want it (Windows asks for permission each time it starts)."
