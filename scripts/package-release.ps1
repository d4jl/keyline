param(
    [string]$PublishDir = '',
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $PublishDir) { $PublishDir = Join-Path $root 'artifacts\publish' }
if (-not $OutDir) { $OutDir = Join-Path $root 'artifacts\release' }

$propsPath = Join-Path $root 'Directory.Build.props'
$match = [regex]::Match([System.IO.File]::ReadAllText($propsPath), '<Version>([^<]+)</Version>')
if (-not $match.Success) {
    throw "Could not read <Version> from $propsPath."
}
$version = $match.Groups[1].Value.Trim()

$exe = Join-Path $PublishDir 'Keyline.exe'
if (-not (Test-Path $exe)) {
    throw "Published executable not found at $exe. Run ./scripts/publish.ps1 first."
}
$releaseItems = @('Keyline.exe', 'README.md', 'THIRD-PARTY-NOTICES.md', 'licenses', 'docs')
foreach ($relative in $releaseItems) {
    if (-not (Test-Path (Join-Path $PublishDir $relative))) {
        throw "Published output is missing '$relative'. Run ./scripts/publish.ps1 first."
    }
}
if (Test-Path (Join-Path $PublishDir 'data')) {
    Write-Warning 'Excluding local data folder from the release zip.'
}
$productVersion = (Get-Item $exe).VersionInfo.ProductVersion
if ($productVersion -and $productVersion -notlike "$version*") {
    throw "Published Keyline.exe reports version '$productVersion' but Directory.Build.props is '$version'. Run ./scripts/publish.ps1 again."
}

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$zipName = "Keyline-$version-win-x64.zip"
$zipPath = Join-Path $OutDir $zipName
$shaPath = "$zipPath.sha256"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
if (Test-Path $shaPath) { Remove-Item $shaPath -Force }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$resolvedPublish = (Resolve-Path $PublishDir).Path.TrimEnd('\')
$archive = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($item in $releaseItems) {
        $source = Join-Path $resolvedPublish $item
        $info = Get-Item -LiteralPath $source
        if ($info.PSIsContainer) {
            Get-ChildItem -LiteralPath $info.FullName -Recurse -File | ForEach-Object {
                $entryName = $_.FullName.Substring($resolvedPublish.Length + 1).Replace('\', '/')
                [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive,
                    $_.FullName,
                    $entryName,
                    [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
            }
        }
        else {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $info.FullName,
                $info.Name,
                [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
}
finally {
    $archive.Dispose()
}

$hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$ascii = New-Object System.Text.ASCIIEncoding
[System.IO.File]::WriteAllText($shaPath, "$hash  $zipName`n", $ascii)

$sizeMb = [Math]::Round((Get-Item $zipPath).Length / 1MB, 1)
Write-Host "Created $zipPath ($sizeMb MB)" -ForegroundColor Green
Write-Host "SHA-256: $hash"
Write-Host "Wrote $shaPath"
