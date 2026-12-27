param(
    [Parameter(Mandatory = $true)]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$trimmed = $Version.Trim()
if ($trimmed.StartsWith('v') -or $trimmed.StartsWith('V')) {
    $trimmed = $trimmed.Substring(1)
}

if ($trimmed -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version must be MAJOR.MINOR.PATCH (for example 1.0.1)."
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$propsPath = Join-Path $root 'Directory.Build.props'
$manifestPath = Join-Path $root 'src\AutoClicker.App\app.manifest'

$props = [System.IO.File]::ReadAllText($propsPath)
if ($props -notmatch '<Version>[^<]+</Version>') {
    throw "Could not find a <Version> element in $propsPath."
}
$props = [regex]::Replace($props, '<Version>[^<]+</Version>', "<Version>$trimmed</Version>")
[System.IO.File]::WriteAllText($propsPath, $props, $utf8NoBom)

$manifestVersion = "$trimmed.0"
$manifest = [System.IO.File]::ReadAllText($manifestPath)
if ($manifest -notmatch '<assemblyIdentity\s+version="[^"]+"') {
    throw "Could not find the assemblyIdentity version in $manifestPath."
}
$manifest = [regex]::Replace($manifest, '(?<=<assemblyIdentity version=")[^"]+', $manifestVersion)
[System.IO.File]::WriteAllText($manifestPath, $manifest, $utf8NoBom)

Write-Host "Version set to $trimmed (manifest $manifestVersion)." -ForegroundColor Green
Write-Host "Next: run ./scripts/build.ps1, ./scripts/publish.ps1, and ./scripts/package-release.ps1."
