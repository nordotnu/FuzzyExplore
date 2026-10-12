<#
.SYNOPSIS
  Builds the Microsoft Store package: dist\FuzzyExplore_<version>_x64.msix

.DESCRIPTION
  1. Publishes the app self-contained (Store users may not have the .NET runtime).
  2. Fills in msix\AppxManifest.xml, copies the logos and license notices.
  3. Indexes the logos with makepri and packs everything with makeappx (Windows SDK).

  The package is unsigned: the Store signs it after certification. For a local test run,
  use -Register (needs Windows Developer Mode) to install the unpacked layout.

.PARAMETER IdentityName
  Partner Center > your app > Product identity > Package/Identity/Name

.PARAMETER Publisher
  Partner Center > Product identity > Package/Identity/Publisher (e.g. CN=12345678-ABCD-...)

.PARAMETER PublisherDisplayName
  Partner Center > Product identity > Package/Properties/PublisherDisplayName

.EXAMPLE
  .\build-msix.ps1 -IdentityName 12345NourMazoukh.FuzzyExplore -Publisher "CN=1A2B3C4D-..." -PublisherDisplayName "Nour Mazoukh"

.EXAMPLE
  .\build-msix.ps1 -Register      # local test build, installed for the current user
#>
param(
    [string]$IdentityName = 'FuzzyExplore.Dev',
    [string]$Publisher = 'CN=FuzzyExplore Dev',
    [string]$PublisherDisplayName = 'Nour Mazoukh',
    [switch]$Register
)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

# ---- tools ---------------------------------------------------------------------------------------
$sdkBin = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Directory -ErrorAction SilentlyContinue |
    Where-Object { Test-Path (Join-Path $_.FullName 'x64\makeappx.exe') } |
    Sort-Object { [version]$_.Name } | Select-Object -Last 1
if (-not $sdkBin) { throw 'Windows SDK not found (needs makeappx.exe and makepri.exe). Install the Windows 10/11 SDK.' }
$makeappx = Join-Path $sdkBin.FullName 'x64\makeappx.exe'
$makepri = Join-Path $sdkBin.FullName 'x64\makepri.exe'

$version = ([xml](Get-Content "$here\Directory.Build.props")).Project.PropertyGroup.Version
$packageVersion = "$version.0"
$obj = Join-Path $here 'obj\msix'
$layout = Join-Path $obj 'layout'
$priSource = Join-Path $obj 'pri'

# A registered test build runs from $layout: unregister it first so the folder can be replaced.
$existing = Get-AppxPackage -Name $IdentityName -ErrorAction SilentlyContinue
if ($existing -and $existing.InstallLocation -eq $layout) {
    Get-Process FuzzyExplore -ErrorAction SilentlyContinue | Where-Object { $_.Path -like "$layout*" } | Stop-Process -Force
    Remove-AppxPackage $existing.PackageFullName
}
if (Test-Path $obj) { Remove-Item $obj -Recurse -Force }
New-Item -ItemType Directory -Force $layout, $priSource, "$here\dist" | Out-Null

# ---- 1. app ----------------------------------------------------------------------------------------
dotnet publish "$here\src\FuzzyExplore.csproj" -c Release -o $layout -nologo `
    -p:SelfContained=true -p:PublishSingleFile=false -p:PublishReadyToRun=true
if ($LASTEXITCODE -ne 0) { throw 'App build failed' }

# ---- 2. manifest, logos, notices -------------------------------------------------------------------
function Escape-Xml([string]$s) { [System.Security.SecurityElement]::Escape($s) }
$manifest = (Get-Content "$here\msix\AppxManifest.xml" -Raw).
    Replace('__IDENTITY_NAME__', (Escape-Xml $IdentityName)).
    Replace('__PUBLISHER_DISPLAY_NAME__', (Escape-Xml $PublisherDisplayName)).
    Replace('__PUBLISHER__', (Escape-Xml $Publisher)).
    Replace('__VERSION__', $packageVersion)
[System.IO.File]::WriteAllText("$layout\AppxManifest.xml", $manifest, (New-Object System.Text.UTF8Encoding $false))
Copy-Item "$here\msix\Assets" "$layout\Assets" -Recurse
Copy-Item "$here\THIRD-PARTY-NOTICES.txt" $layout

# ---- 3. resources.pri (logo scale / target-size variants) + pack -----------------------------------
Copy-Item "$layout\AppxManifest.xml" $priSource
Copy-Item "$here\msix\Assets" "$priSource\Assets" -Recurse
& $makepri createconfig /cf "$obj\priconfig.xml" /dq en-US /pv 10.0.0 /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri createconfig failed' }
& $makepri new /pr $priSource /cf "$obj\priconfig.xml" /mn "$priSource\AppxManifest.xml" /of "$layout\resources.pri" /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makepri new failed' }

$msix = Join-Path $here "dist\FuzzyExplore_$($packageVersion)_x64.msix"
& $makeappx pack /d $layout /p $msix /o | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'makeappx pack failed (run it without "| Out-Null" to see why)' }
Write-Host ("`nBuilt: {0}  ({1:N1} MB)  identity={2}" -f $msix, ((Get-Item $msix).Length / 1MB), $IdentityName)

if ($Register) {
    Add-AppxPackage -Register "$layout\AppxManifest.xml" -ForceApplicationShutdown
    Write-Host "Registered for the current user (test build). Remove with: Get-AppxPackage $IdentityName | Remove-AppxPackage"
}
