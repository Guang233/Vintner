# Installs, starts and uninstalls the packaged Vintner. Meant for CI: it uses the real user profile.
$ErrorActionPreference = 'Stop'

function Test-Start([string] $exe, [string] $logs) {
    $process = Start-Process $exe -PassThru
    Start-Sleep 15
    Get-Content (Join-Path $logs '*.log') -ErrorAction SilentlyContinue
    if ($process.HasExited) { throw "$exe ended by itself with code $($process.ExitCode)" }
    Stop-Process $process -Force
    $process.WaitForExit()
    $text = Get-Content (Join-Path $logs '*.log') -Raw
    if ($text -notmatch 'Main window opened') { throw "The window of $exe did not open" }
    if ($text -match 'terminated unexpectedly|Unhandled exception|Crash report written') { throw "$exe logged a fatal error" }
    Write-Host "OK: $exe"
}

$artifacts = Join-Path $PSScriptRoot '..\..\artifacts'
$folder = Join-Path ([IO.Path]::GetTempPath()) 'vintner-portable'
Expand-Archive (Get-Item "$artifacts\*-portable.zip") $folder -Force
Test-Start "$folder\Vintner\Vintner.exe" "$folder\Vintner\UserData\state\logs"
if (Test-Path "$env:LOCALAPPDATA\Vintner") { throw 'The portable version wrote to the user profile' }

$setup = Start-Process (Get-Item "$artifacts\*-setup.exe") '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -PassThru -Wait
if ($setup.ExitCode -ne 0) { throw "Setup failed with code $($setup.ExitCode)" }
$app = "$env:LOCALAPPDATA\Programs\Vintner"
Test-Start "$app\Vintner.exe" "$env:LOCALAPPDATA\Vintner\state\logs"
Start-Process "$app\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' -Wait
for ($i = 0; (Test-Path "$app\Vintner.exe") -and $i -lt 20; $i++) { Start-Sleep 1 }
if (Test-Path "$app\Vintner.exe") { throw 'Uninstalling left the program behind' }
if (-not (Test-Path "$env:LOCALAPPDATA\Vintner\data")) { throw 'Uninstalling deleted the user data' }
Write-Host 'OK: installed, started and uninstalled'
