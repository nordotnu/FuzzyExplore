<#
.SYNOPSIS
  Generates the Scoop manifest for the portable FuzzyExplore.exe (dist\scoop\bucket\fuzzyexplore.json).

.DESCRIPTION
  Fills in scoop\fuzzyexplore.json with the version (Directory.Build.props), the SHA256 of dist\FuzzyExplore.exe and
  your URLs, and checks the result. Scoop installs the portable exe (no setup): Start menu shortcut, settings in
  %APPDATA%\FuzzyExplore, "Start with Windows" left to the user. Upload exactly dist\FuzzyExplore.exe as a release asset.
  See scoop\README.md for publishing it in your own bucket (and later Scoop Extras).

.PARAMETER GitHubRepo
  "owner/repo" whose GitHub Releases host FuzzyExplore.exe. Derives the download URL and homepage, and adds
  checkver/autoupdate so a bucket's update bot can update the manifest by itself for new releases.

.EXAMPLE
  .\build-scoop.ps1 -GitHubRepo nordotnu/FuzzyExplore -VerifyDownload
#>
param(
    [string]$GitHubRepo,
    [string]$ExeUrl,
    [string]$Homepage,
    [string]$License = 'MIT',
    [string]$LicenseUrl,
    [string]$ExePath,
    [switch]$VerifyDownload
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$version = ([xml](Get-Content "$here\Directory.Build.props")).Project.PropertyGroup.Version
if (-not $ExePath) { $ExePath = Join-Path $here 'dist\FuzzyExplore.exe' }
if (-not (Test-Path $ExePath)) { throw "Build first: $ExePath is missing (run build.ps1)." }

if ($GitHubRepo) {
    $base = "https://github.com/$GitHubRepo"
    if (-not $ExeUrl) { $ExeUrl = "$base/releases/download/v$version/FuzzyExplore.exe" }
    if (-not $Homepage) { $Homepage = $base }
    if (-not $LicenseUrl) { $LicenseUrl = "$base/blob/v$version/LICENSE" }
}
$draft = -not $ExeUrl
if ($draft) { $ExeUrl = "https://example.com/FuzzyExplore/v$version/FuzzyExplore.exe" }
if (-not $Homepage) { $Homepage = 'https://example.com/FuzzyExplore' }
foreach ($url in @($ExeUrl, $Homepage, $LicenseUrl) | Where-Object { $_ }) {
    if ($url -notmatch '^https://') { throw "URLs must start with https:// ($url)" }
}

$sha256 = (Get-FileHash $ExePath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($VerifyDownload -and -not $draft) {
    $tmp = Join-Path $env:TEMP ("fe-scoop-" + [guid]::NewGuid() + '.exe')
    try { Invoke-WebRequest $ExeUrl -OutFile $tmp -UseBasicParsing; $remote = (Get-FileHash $tmp -Algorithm SHA256).Hash.ToLowerInvariant() }
    finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
    if ($remote -ne $sha256) { throw "The file at $ExeUrl is not the same as $ExePath. Upload exactly that file." }
    Write-Host "Verified: the uploaded exe matches $ExePath."
}

$licenseJson = if ($LicenseUrl) { "{`n        `"identifier`": `"$License`",`n        `"url`": `"$LicenseUrl`"`n    }" } else { "`"$License`"" }
$json = (Get-Content "$here\scoop\fuzzyexplore.json" -Raw -Encoding UTF8).
    Replace('__VERSION__', $version).Replace('__HOMEPAGE__', $Homepage).Replace('__LICENSE__', $licenseJson).
    Replace('__EXE_URL__', $ExeUrl).Replace('__SHA256__', $sha256)
if ($GitHubRepo) { $json = $json.Replace('__GITHUB_URL__', "https://github.com/$GitHubRepo") }
else {
    # checkver/autoupdate need a GitHub repo; leave them out of a draft
    $json = [regex]::Replace($json, ',\s*"checkver": \{.*?\n    \},\s*"autoupdate": \{.*\n    \}', '', 'Singleline')
}

$out = Join-Path $here 'dist\scoop\bucket\fuzzyexplore.json'
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
[IO.File]::WriteAllText($out, $json.Replace("`r`n", "`n"), (New-Object System.Text.UTF8Encoding $false))

# ---- checks ---------------------------------------------------------------------------------------------
$m = Get-Content $out -Raw -Encoding UTF8 | ConvertFrom-Json   # throws on invalid JSON
$problems = New-Object System.Collections.Generic.List[string]
foreach ($field in 'version', 'description', 'homepage', 'license') { if (-not $m.$field) { $problems.Add("missing $field") } }
if ($m.architecture.'64bit'.hash -notmatch '^[0-9a-f]{64}$') { $problems.Add('hash is not a SHA256') }
$errors = $null
[System.Management.Automation.Language.Parser]::ParseInput(($m.uninstaller.script -join "`n"), [ref]$null, [ref]$errors) | Out-Null
if ($errors) { $problems.Add("uninstaller script: $($errors[0].Message)") }
if ($draft) { $problems.Add('DRAFT: no -GitHubRepo or -ExeUrl, so the download URL is a placeholder') }

Write-Host "`nManifest: $out"
Write-Host "  fuzzyexplore $version  sha256 $sha256"
Write-Host "  download: $ExeUrl"
Write-Host ("  autoupdate: {0}" -f $(if ($m.autoupdate) { 'yes (checkver: GitHub releases)' } else { 'no (needs -GitHubRepo)' }))
if ($problems.Count) { Write-Warning ('Not ready to publish yet:' + ($problems | ForEach-Object { "`n  - $_" })) }
else { Write-Host '  Checks passed: ready to add to a bucket.' }
