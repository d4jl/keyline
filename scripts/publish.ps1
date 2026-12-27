$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$dotnet = Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'
if (-not (Test-Path $dotnet)) { $dotnet = (Get-Command dotnet -ErrorAction Stop).Source }

$out = Join-Path $root 'artifacts\publish'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

& $dotnet publish src/AutoClicker.App/AutoClicker.App.csproj `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $out
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

function Find-SignTool {
    $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    if (Test-Path $kits) {
        $candidates = Get-ChildItem $kits -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\signtool\.exe$' } |
            Sort-Object FullName -Descending
        if ($candidates) { return $candidates[0].FullName }
    }
    return $null
}

$publishedExe = Join-Path $out 'Keyline.exe'
$signPfx = $env:KEYLINE_SIGN_PFX
$signPfxPassword = $env:KEYLINE_SIGN_PFX_PASSWORD
$signThumbprint = $env:KEYLINE_SIGN_THUMBPRINT
$signTimestamp = if ($env:KEYLINE_SIGN_TIMESTAMP_URL) { $env:KEYLINE_SIGN_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }

if ($signPfx -or $signThumbprint) {
    $signtool = Find-SignTool
    if (-not $signtool) {
        throw 'Code signing requested (KEYLINE_SIGN_PFX / KEYLINE_SIGN_THUMBPRINT) but signtool.exe was not found. Install the Windows SDK or add signtool to PATH.'
    }

    $signArgs = @('sign', '/fd', 'SHA256')
    if ($signPfx) {
        if ($signPfxPassword) {
            Write-Warning 'KEYLINE_SIGN_PFX_PASSWORD is passed to signtool on the command line and may be visible to local processes. Prefer importing the certificate into your certificate store and using KEYLINE_SIGN_THUMBPRINT.'
        }
        $signArgs += @('/f', $signPfx)
        if ($signPfxPassword) { $signArgs += @('/p', $signPfxPassword) }
    }
    else {
        $signArgs += @('/sha1', $signThumbprint)
    }

    $signArgs += @('/tr', $signTimestamp, '/td', 'SHA256', $publishedExe)
    Write-Host "Signing $publishedExe ..."
    & $signtool @signArgs
    if ($LASTEXITCODE -ne 0) { throw "Code signing failed with exit code $LASTEXITCODE." }

    & $signtool verify /pa /v $publishedExe
    if ($LASTEXITCODE -ne 0) {
        Write-Warning 'Signature was applied but could not be verified as trusted on this machine (check the certificate chain/timestamp).'
    }
    else {
        Write-Host 'Code signature verified.'
    }
}
else {
    Write-Warning 'Keyline.exe is unsigned (portable build). Set KEYLINE_SIGN_PFX (+ KEYLINE_SIGN_PFX_PASSWORD) or KEYLINE_SIGN_THUMBPRINT to sign with a trusted code-signing certificate and avoid SmartScreen warnings.'
}

$licenses = Join-Path $out 'licenses'
New-Item -ItemType Directory -Force -Path $licenses | Out-Null
Copy-Item (Join-Path $root 'THIRD-PARTY-NOTICES.md') (Join-Path $out 'THIRD-PARTY-NOTICES.md') -Force
Copy-Item (Join-Path $root 'README.md') (Join-Path $out 'README.md') -Force
$docsAssets = Join-Path $out 'docs\assets'
New-Item -ItemType Directory -Force -Path $docsAssets | Out-Null
Copy-Item (Join-Path $root 'docs\assets\*') $docsAssets -Recurse -Force
Get-ChildItem (Join-Path $root 'src\AutoClicker.App\Assets\Fonts') -Filter '*.txt' | Copy-Item -Destination $licenses -Force

Get-ChildItem $out | Select-Object Name, Length | Format-Table -AutoSize
