# Builds the Windows downloads into artifacts\: a portable zip and an installer.
# Needs the .NET SDK, Python 3 and Inno Setup 7 (iscc in PATH or passed with -Iscc).
param([string] $Iscc = 'iscc')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

Set-Location (Join-Path $PSScriptRoot '..\..')
$version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
$work = 'artifacts\work-windows'
$app = Join-Path $work 'Vintner'
if (Test-Path $work) { Remove-Item $work -Recurse -Force }

dotnet publish src/Vintner/Vintner.csproj --configuration Release --runtime win-x64 --self-contained -p:PublishReadyToRun=true -p:ContinuousIntegrationBuild=true --output $app
Copy-Item LICENSE (Join-Path $app 'LICENSE.txt')
python packaging/notices.py $app (Join-Path $app 'THIRD-PARTY-NOTICES.txt')

& $Iscc /Qp "/DAppVersion=$version" "/DSource=$((Resolve-Path $app).Path)" packaging\windows\vintner.iss

# Portable: with this file present, everything is kept in UserData next to the program.
Set-Content (Join-Path $app 'portable.txt') 'Vintner keeps its data in the UserData folder next to this file. Delete this file to use %LOCALAPPDATA%\Vintner instead.'
Compress-Archive $app "artifacts\vintner-$version-win-x64-portable.zip" -Force
Remove-Item $work -Recurse -Force
Get-ChildItem artifacts
