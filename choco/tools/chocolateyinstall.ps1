$ErrorActionPreference = 'Stop'

# FuzzyExplore-Setup.exe is a per-user installer: Start menu entry, start with Windows, Installed apps entry.
#   --silent      no UI
#   --no-launch   don't start the app from this (usually elevated) session; an upgrade still restarts a running copy
#   --no-startup  don't start with Windows (package parameter /NoStartup)
$packageArgs = @{
    packageName    = $env:ChocolateyPackageName
    fileType       = 'exe'
    url64bit       = '__INSTALLER_URL__'
    checksum64     = '__SHA256__'
    checksumType64 = 'sha256'
    silentArgs     = '--silent --no-launch'
    validExitCodes = @(0)
    softwareName   = 'FuzzyExplore*'
}

$pp = Get-PackageParameters
if ($pp.NoStartup) { $packageArgs.silentArgs += ' --no-startup' }

Install-ChocolateyPackage @packageArgs
