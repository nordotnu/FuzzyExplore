<#
.SYNOPSIS
  Generates and validates the winget manifests for FuzzyExplore-Setup.exe.

.DESCRIPTION
  Fills in winget\*.yaml with the version (Directory.Build.props), the installer's SHA256 and your URLs, writes them
  in the winget-pkgs layout (dist\winget\manifests\n\NourMazoukh\FuzzyExplore\<version>\) and runs `winget validate`.
  That folder is what you submit to github.com/microsoft/winget-pkgs (see winget\README.md).

  The SHA256 is computed from dist\FuzzyExplore-Setup.exe, so upload exactly that file to InstallerUrl.
  Use -VerifyDownload once it's uploaded to check that the online file matches.

.PARAMETER GitHubRepo
  "owner/repo" whose GitHub Releases host the installer. Derives InstallerUrl
  (releases/download/v<version>/FuzzyExplore-Setup.exe), PackageUrl, SupportUrl (issues) and ReleaseNotesUrl.

.PARAMETER InstallerUrl
  Public, version-specific HTTPS URL of the installer (overrides the one derived from -GitHubRepo).

.EXAMPLE
  .\build-winget.ps1 -GitHubRepo nordotnu/FuzzyExplore -PrivacyUrl https://nordotnu.github.io/FuzzyExplore/privacy-policy.html -VerifyDownload

.EXAMPLE
  .\build-winget.ps1      # draft with a placeholder URL, just to validate the manifests
#>
param(
    [string]$GitHubRepo,
    [string]$InstallerUrl,
    [string]$PackageUrl,
    [string]$SupportUrl,
    [string]$PrivacyUrl,
    [string]$PublisherUrl,
    [string]$ReleaseNotesUrl,
    [string]$ReleaseNotes = 'First release.',
    [string]$License = 'MIT',
    [string]$LicenseUrl,
    [string]$PackageIdentifier = 'NourMazoukh.FuzzyExplore',
    [string]$InstallerPath,
    [switch]$VerifyDownload
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$version = ([xml](Get-Content "$here\Directory.Build.props")).Project.PropertyGroup.Version
if (-not $InstallerPath) { $InstallerPath = Join-Path $here 'dist\FuzzyExplore-Setup.exe' }
if (-not (Test-Path $InstallerPath)) { throw "Build first: $InstallerPath is missing (run build.ps1)." }

# winget matches installed apps by Installed-apps Publisher/DisplayName/DisplayVersion: use exactly what the setup writes.
$publisher = [regex]::Match((Get-Content "$here\src\Shell\Installation.cs" -Raw), 'Publisher\s*=\s*"([^"]+)"').Groups[1].Value
if (-not $publisher) { throw 'Could not read Installation.Publisher from src\Shell\Installation.cs.' }

if ($GitHubRepo) {
    $base = "https://github.com/$GitHubRepo"
    if (-not $InstallerUrl) { $InstallerUrl = "$base/releases/download/v$version/FuzzyExplore-Setup.exe" }
    if (-not $PackageUrl) { $PackageUrl = $base }
    if (-not $SupportUrl) { $SupportUrl = "$base/issues" }
    if (-not $ReleaseNotesUrl) { $ReleaseNotesUrl = "$base/releases/tag/v$version" }
    if (-not $LicenseUrl) { $LicenseUrl = "$base/blob/v$version/LICENSE" }
}
$draft = -not $InstallerUrl
if ($draft) { $InstallerUrl = "https://example.com/FuzzyExplore/v$version/FuzzyExplore-Setup.exe" }
foreach ($url in @($InstallerUrl, $PackageUrl, $SupportUrl, $PrivacyUrl, $PublisherUrl, $ReleaseNotesUrl, $LicenseUrl) | Where-Object { $_ }) {
    if ($url -notmatch '^https://') { throw "URLs must start with https:// ($url)" }
}

$sha256 = (Get-FileHash $InstallerPath -Algorithm SHA256).Hash
if ($VerifyDownload -and -not $draft) {
    $tmp = Join-Path $env:TEMP ("fe-winget-" + [guid]::NewGuid() + '.exe')
    try {
        Invoke-WebRequest $InstallerUrl -OutFile $tmp -UseBasicParsing
        $remote = (Get-FileHash $tmp -Algorithm SHA256).Hash
    }
    finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
    if ($remote -ne $sha256) { throw "The file at $InstallerUrl is not the same as $InstallerPath. Upload exactly that file." }
    Write-Host "Verified: the uploaded installer matches $InstallerPath."
}

function Quote([string]$s) { '"' + $s.Replace('\', '\\').Replace('"', '\"') + '"' }
$required = @{
    '__ID__' = $PackageIdentifier; '__VERSION__' = $version; '__RELEASE_DATE__' = (Get-Date -Format 'yyyy-MM-dd')
    '__INSTALLER_URL__' = $InstallerUrl; '__SHA256__' = $sha256; '__PUBLISHER__' = $publisher; '__YEAR__' = "$((Get-Date).Year)"
    '__LICENSE__' = (Quote $License); '__RELEASE_NOTES__' = (Quote $ReleaseNotes)
}
$optional = @{
    '__PUBLISHER_URL__' = $PublisherUrl; '__SUPPORT_URL__' = $SupportUrl; '__PRIVACY_URL__' = $PrivacyUrl
    '__PACKAGE_URL__' = $PackageUrl; '__LICENSE_URL__' = $LicenseUrl; '__RELEASE_NOTES_URL__' = $ReleaseNotesUrl
}

function Expand-Template([string]$template) {
    $lines = (Get-Content (Join-Path $here "winget\$template")) | Where-Object { $_ -notmatch '^#' -or $_ -match 'yaml-language-server' }
    $out = foreach ($line in $lines) {
        $skip = $false
        foreach ($k in $optional.Keys) { if ($line.Contains($k)) { if ($optional[$k]) { $line = $line.Replace($k, $optional[$k]) } else { $skip = $true } } }
        if ($skip) { continue }
        foreach ($k in $required.Keys) { $line = $line.Replace($k, $required[$k]) }
        $line
    }
    # drop the blank line left after the removed template comments
    ($out -join "`n").Replace("json`n`n", "json`n") + "`n"
}

$segments = $PackageIdentifier.Split('.')
$dir = Join-Path $here ("dist\winget\manifests\" + $PackageIdentifier.Substring(0, 1).ToLowerInvariant() + '\' + ($segments -join '\') + "\$version")
if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
New-Item -ItemType Directory -Force $dir | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding $false
[IO.File]::WriteAllText("$dir\$PackageIdentifier.yaml", (Expand-Template 'version.yaml'), $utf8)
[IO.File]::WriteAllText("$dir\$PackageIdentifier.installer.yaml", (Expand-Template 'installer.yaml'), $utf8)
[IO.File]::WriteAllText("$dir\$PackageIdentifier.locale.en-US.yaml", (Expand-Template 'locale.en-US.yaml'), $utf8)

Write-Host "`nManifests: $dir"
Write-Host "  $PackageIdentifier $version  sha256 $sha256"
Write-Host "  installer: $InstallerUrl"

$validation = & winget validate --manifest $dir --disable-interactivity 2>&1
$validation | Where-Object { $_ -match '\S' } | ForEach-Object { Write-Host "  winget: $_" }
if ($LASTEXITCODE -ne 0 -and -not ($validation -match 'succeeded')) { throw 'winget validate reported errors (see above).' }

if ($draft) {
    Write-Warning 'DRAFT: no -GitHubRepo or -InstallerUrl given, so the installer URL is a placeholder. Do not submit this one.'
}
