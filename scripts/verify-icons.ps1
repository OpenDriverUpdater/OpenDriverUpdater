# Validates vendor SVGs and the files included in the Windows publish output.
param([string]$PublishDir)

$ErrorActionPreference = 'Stop'
$app = Join-Path $PSScriptRoot '../src/OpenDriverUpdater.App'
$icons = Join-Path $app 'Assets/vendor-icons'
$errors = @()

$code = Get-Content (Join-Path $app 'Converters/VendorLogoConverter.cs') -Raw
$matches = [regex]::Matches($code, '\},\s*"([a-z0-9-]+)",\s*"[0-9A-Fa-f]{6}"')
$slugs = @($matches | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
if ($slugs.Count -eq 0) { $errors += 'No vendor slugs found in VendorLogoConverter.cs' }

foreach ($slug in $slugs) {
    $file = Join-Path $icons "$slug.svg"
    if (-not (Test-Path $file)) { $errors += "Missing icon: $slug.svg"; continue }

    try { [xml]$svg = Get-Content $file -Raw }
    catch { $errors += "Invalid XML: $slug.svg"; continue }

    if ($svg.SelectNodes("//*[local-name()='text']").Count -gt 0) {
        $errors += "Uses <text>, unsupported by WinUI SvgImageSource: $slug.svg"
    }

    if ($PublishDir -and -not (Test-Path (Join-Path $PublishDir "Assets/vendor-icons/$slug.svg"))) {
        $errors += "Not in publish output: $slug.svg"
    }
}

if ($PublishDir) {
    foreach ($required in 'OpenDriverUpdater.exe', 'Assets/odu_favicon.ico', 'Assets/logo_odu.png') {
        if (-not (Test-Path (Join-Path $PublishDir $required))) {
            $errors += "Not in publish output: $required"
        }
    }
}

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "::error::$_" }
    exit 1
}

Write-Host "Icon check passed: $($slugs.Count) vendor icons."
