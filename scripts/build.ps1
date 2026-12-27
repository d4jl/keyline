$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }

Write-Host "Using $dotnet" -ForegroundColor DarkGray
& $dotnet build AutoClicker.slnx -c Release --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet test tests/AutoClicker.Tests/AutoClicker.Tests.csproj -c Release --no-build --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet test tests/AutoClicker.Input.Tests/AutoClicker.Input.Tests.csproj -c Release --no-build --nologo
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& $dotnet test tests/AutoClicker.App.Tests/AutoClicker.App.Tests.csproj -c Release --no-build --nologo
exit $LASTEXITCODE
