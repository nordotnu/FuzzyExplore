<#
.SYNOPSIS
  Builds the Chocolatey package for FuzzyExplore-Setup.exe (dist\choco\fuzzyexplore\ and, with choco installed,
  dist\fuzzyexplore.<version>.nupkg).

.DESCRIPTION
  Fills in choco\* with the version (Directory.Build.props), the installer's SHA256 and your URLs, checks the result
  against the Chocolatey community repository's required rules, then runs `choco pack` if Chocolatey is installed.
  The SHA256 is computed from dist\FuzzyExplore-Setup.exe, so upload exactly that file to InstallerUrl.
  See choco\README.md for the submission steps.

.PARAMETER GitHubRepo
  "owner/repo" whose GitHub Releases host the installer. Derives InstallerUrl, ProjectUrl, SupportUrl (issues),
  PackageSourceUrl (tree/main/choco) and IconUrl (jsDelivr CDN; Chocolatey rejects raw.githubusercontent.com icons).

.PARAMETER LicenseUrl
  Required by the community repository. Defaults to the LICENSE file in the repo (if there is one) at the release tag.

.PARAMETER Owners
  Your chocolatey.org user name (the package maintainer).

.EXAMPLE
  .\build-choco.ps1 -GitHubRepo nordotnu/FuzzyExplore -Owners nordotnu -LicenseUrl https://github.com/nordotnu/FuzzyExplore/blob/main/LICENSE -VerifyDownload
#>
param(
    [string]$GitHubRepo,
    [string]$InstallerUrl,
    [string]$ProjectUrl,
    [string]$SupportUrl,
    [string]$PackageSourceUrl,
    [string]$SourceUrl,
    [string]$IconUrl,
    [string]$LicenseUrl,
    [string]$Owners,
    [string]$ReleaseNotes = 'First release.',
    [string]$InstallerPath,
    [switch]$VerifyDownload
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

$version = ([xml](Get-Content "$here\Directory.Build.props")).Project.PropertyGroup.Version
if (-not $InstallerPath) { $InstallerPath = Join-Path $here 'dist\FuzzyExplore-Setup.exe' }
if (-not (Test-Path $InstallerPath)) { throw "Build first: $InstallerPath is missing (run build.ps1)." }
$author = [regex]::Match((Get-Content "$here\src\Shell\Installation.cs" -Raw), 'Publisher\s*=\s*"([^"]+)"').Groups[1].Value

if ($GitHubRepo) {
    $base = "https://github.com/$GitHubRepo"
    if (-not $InstallerUrl) { $InstallerUrl = "$base/releases/download/v$version/FuzzyExplore-Setup.exe" }
    if (-not $ProjectUrl) { $ProjectUrl = $base }
    if (-not $SupportUrl) { $SupportUrl = "$base/issues" }
    if (-not $PackageSourceUrl) { $PackageSourceUrl = "$base/tree/main/choco" }
    if (-not $IconUrl) { $IconUrl = "https://cdn.jsdelivr.net/gh/$GitHubRepo@v$version/store/logos/StoreLogo-300x300.png" }
    $licenseFile = Get-ChildItem $here -File | Where-Object Name -match '^LICEN[CS]E(\.txt|\.md)?$' | Select-Object -First 1
    if (-not $LicenseUrl -and $licenseFile) { $LicenseUrl = "$base/blob/v$version/$($licenseFile.Name)" }
}

$problems = New-Object System.Collections.Generic.List[string]
$draft = $false
if (-not $InstallerUrl) { $draft = $true; $InstallerUrl = "https://example.com/FuzzyExplore/v$version/FuzzyExplore-Setup.exe"; $problems.Add('no installer URL (pass -GitHubRepo or -InstallerUrl)') }
if (-not $ProjectUrl) { $draft = $true; $ProjectUrl = 'https://example.com/FuzzyExplore'; $problems.Add('no project URL (required)') }
if (-not $LicenseUrl) { $problems.Add('no license URL (required by the community repository: add a LICENSE file or pass -LicenseUrl)') }
if (-not $Owners) { $problems.Add('no -Owners (your chocolatey.org user name)') }
if ($IconUrl -match 'raw\.githubusercontent\.com') { $problems.Add('icon must not be served from raw.githubusercontent.com (rule CPMR0076); use jsDelivr') }
foreach ($url in @($InstallerUrl, $ProjectUrl, $SupportUrl, $PackageSourceUrl, $SourceUrl, $IconUrl, $LicenseUrl) | Where-Object { $_ }) {
    if ($url -notmatch '^https://') { throw "URLs must start with https:// ($url)" }
}

$sha256 = (Get-FileHash $InstallerPath -Algorithm SHA256).Hash
if ($VerifyDownload -and -not $draft) {
    $tmp = Join-Path $env:TEMP ("fe-choco-" + [guid]::NewGuid() + '.exe')
    try { Invoke-WebRequest $InstallerUrl -OutFile $tmp -UseBasicParsing; $remote = (Get-FileHash $tmp -Algorithm SHA256).Hash }
    finally { Remove-Item $tmp -ErrorAction SilentlyContinue }
    if ($remote -ne $sha256) { throw "The file at $InstallerUrl is not the same as $InstallerPath. Upload exactly that file." }
    Write-Host "Verified: the uploaded installer matches $InstallerPath."
}

# ---- fill in the templates ---------------------------------------------------------------------------------
function Escape-Xml([string]$s) { [System.Security.SecurityElement]::Escape($s) }
$values = @{
    '__VERSION__' = $version; '__YEAR__' = "$((Get-Date).Year)"; '__AUTHOR__' = (Escape-Xml $author)
    '__OWNERS__' = (Escape-Xml $(if ($Owners) { $Owners } else { 'your-chocolatey-username' }))
    '__RELEASE_NOTES__' = (Escape-Xml $ReleaseNotes)
    '__INSTALLER_URL__' = $InstallerUrl; '__SHA256__' = $sha256
}
$optional = @{
    '__PACKAGE_SOURCE_URL__' = $PackageSourceUrl; '__PROJECT_URL__' = $ProjectUrl; '__ICON_URL__' = $IconUrl
    '__LICENSE_URL__' = $LicenseUrl; '__SOURCE_URL__' = $SourceUrl; '__SUPPORT_URL__' = $SupportUrl
}
function Expand([string]$path) {
    $out = foreach ($line in Get-Content $path -Encoding UTF8) {
        $skip = $false
        foreach ($k in $optional.Keys) { if ($line.Contains($k)) { if ($optional[$k]) { $line = $line.Replace($k, (Escape-Xml $optional[$k])) } else { $skip = $true } } }
        if ($skip) { continue }
        foreach ($k in $values.Keys) { $line = $line.Replace($k, $values[$k]) }
        $line
    }
    ($out -join "`r`n") + "`r`n"
}

$pkg = Join-Path $here 'dist\choco\fuzzyexplore'
if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
New-Item -ItemType Directory -Force "$pkg\tools" | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding $false
$nuspecText = (Expand "$here\choco\fuzzyexplore.nuspec") -replace '(?s)<!--.*?-->\r?\n', ''
[IO.File]::WriteAllText("$pkg\fuzzyexplore.nuspec", $nuspecText, $utf8)
foreach ($script in Get-ChildItem "$here\choco\tools\*.ps1") {
    # Chocolatey scripts are UTF-8 with BOM so Windows PowerShell reads them correctly
    [IO.File]::WriteAllText("$pkg\tools\$($script.Name)", (Expand $script.FullName), (New-Object System.Text.UTF8Encoding $true))
}

# ---- check the community repository's required rules ------------------------------------------------------
$nuspec = [xml](Get-Content "$pkg\fuzzyexplore.nuspec" -Raw -Encoding UTF8)
$m = $nuspec.package.metadata
$desc = $m.description.'#cdata-section'
if ($desc.Length -lt 30 -or $desc.Length -gt 4000) { $problems.Add("description is $($desc.Length) characters (must be 30-4000)") }
if ($m.copyright.Length -lt 4) { $problems.Add('copyright is shorter than 4 characters') }
if ($m.tags -match ',') { $problems.Add('tags must be separated by spaces, not commas') }
if ($m.requireLicenseAcceptance -ne 'false') { $problems.Add('requireLicenseAcceptance must be false') }
foreach ($script in Get-ChildItem "$pkg\tools\*.ps1") {
    $errors = $null
    [System.Management.Automation.Language.Parser]::ParseFile($script.FullName, [ref]$null, [ref]$errors) | Out-Null
    if ($errors) { $problems.Add("$($script.Name): $($errors[0].Message)") }
}

Write-Host "`nPackage source: $pkg"
Write-Host "  fuzzyexplore $version  sha256 $sha256"
Write-Host "  installer: $InstallerUrl"
Write-Host ("  description {0} chars, dependency {1} {2}" -f $desc.Length, $m.dependencies.dependency.id, $m.dependencies.dependency.version)

$choco = Get-Command choco -ErrorAction SilentlyContinue
if ($choco) {
    & choco pack "$pkg\fuzzyexplore.nuspec" --outputdirectory (Join-Path $here 'dist') --limit-output
    if ($LASTEXITCODE -ne 0) { throw 'choco pack failed.' }
    Write-Host "  package: $(Join-Path $here "dist\fuzzyexplore.$version.nupkg")"
}
else {
    Write-Host '  choco is not installed here, so no .nupkg yet. With Chocolatey installed, this script also runs:'
    Write-Host "    choco pack `"$pkg\fuzzyexplore.nuspec`" --outputdirectory dist"
}

if ($problems.Count) {
    Write-Warning ('Not ready for the community repository yet:' + ($problems | ForEach-Object { "`n  - $_" }))
}
else {
    Write-Host '  Checks passed: ready for choco push.'
}
