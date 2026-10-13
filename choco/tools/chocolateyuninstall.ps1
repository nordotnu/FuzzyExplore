$ErrorActionPreference = 'Stop'

# The setup registers FuzzyExplore under HKCU\...\Uninstall\FuzzyExplore. Its uninstaller is the installed exe itself:
# "FuzzyExplore.exe --uninstall --quiet" closes the app and removes everything except the user's settings.
[array]$keys = Get-UninstallRegistryKey -SoftwareName 'FuzzyExplore'

if ($keys.Count -eq 1) {
    $exe = ($keys[0].UninstallString -split '"')[1]
    Uninstall-ChocolateyPackage -PackageName $env:ChocolateyPackageName -FileType 'exe' `
        -SilentArgs '--uninstall --quiet' -File $exe -ValidExitCodes @(0)
}
elseif ($keys.Count -eq 0) {
    Write-Warning 'FuzzyExplore is not installed for this user (it may already have been removed).'
}
else {
    Write-Warning "Found $($keys.Count) FuzzyExplore entries in Installed apps; not uninstalling automatically:"
    $keys | ForEach-Object { Write-Warning "- $($_.DisplayName) $($_.DisplayVersion)" }
}
