# Runs the tests, builds the app into dist\Scripter, a folder with everything in it, runtime included, and packs that
# folder into the installer: dist\Scripter-Setup-<version>.exe. The updater reads the version from that name.
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-Platform x64|ARM64] [-SkipTests]
param(
    [ValidateSet('x64', 'ARM64')][string]$Platform = 'x64',
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
if (-not $dotnet) { $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe' }
if (-not (Test-Path $dotnet)) { throw 'A .NET 10 SDK is needed: https://dot.net/download' }
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

if (-not $SkipTests) {
    & $dotnet test tests\Scripter.Core.Tests\Scripter.Core.Tests.csproj --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw 'The tests failed.' }
}

$runtime = if ($Platform -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$output = Join-Path $PSScriptRoot 'dist\Scripter'
if (Test-Path $output) { Remove-Item $output -Recurse -Force }
# A build, not a publish: for an unpackaged WinUI app, publish leaves out Scripter.pri and the compiled XAML,
# and the app then fails on its first window. The build output is complete, runtime included.
& $dotnet build src\Scripter.App\Scripter.App.csproj -c Release "-p:Platform=$Platform" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }
$built = "src\Scripter.App\bin\$Platform\Release\net10.0-windows10.0.26100.0\$runtime"
New-Item -ItemType Directory -Force $output | Out-Null
Copy-Item "$built\*" $output -Recurse -Force
# Debug symbols hold the source paths of the build machine, its user name included.
Get-ChildItem $output -Recurse -Filter *.pdb | Remove-Item -Force

# The uninstaller goes with the app; the installer is the same program with the whole folder packed into it.
$setup = 'src\Scripter.Setup\Scripter.Setup.csproj'
& $dotnet build $setup -c Release --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build of the uninstaller failed.' }
Copy-Item src\Scripter.Setup\bin\uninstall\Uninstall.exe $output

$payload = Join-Path $PSScriptRoot 'src\Scripter.Setup\obj\payload.zip'
if (Test-Path $payload) { Remove-Item $payload }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($output, $payload, 'Optimal', $false)
& $dotnet build $setup -c Release "-p:PayloadZip=$payload" "-p:PayloadPlatform=$Platform" --nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'The build of the installer failed.' }
$version = [version]([xml](Get-Content Directory.Build.props)).SelectSingleNode('//Version').InnerText
$name = $version.ToString($(if ($version.Build -gt 0) { 3 } else { 2 }))
$installer = Join-Path $PSScriptRoot "dist\Scripter-Setup-$(if ($Platform -eq 'ARM64') { 'ARM64-' })$name.exe"
Copy-Item src\Scripter.Setup\bin\setup\Scripter-Setup.exe $installer -Force

$size = (Get-ChildItem $output -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
Write-Host ("Ready: {0} ({1:N0} MB)" -f $output, $size)
Write-Host ("Installer: {0} ({1:N0} MB)" -f $installer, ((Get-Item $installer).Length / 1MB))
