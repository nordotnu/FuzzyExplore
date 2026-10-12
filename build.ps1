# Builds both outputs into .\dist (needs the .NET 10 SDK; users need the .NET 10 Desktop Runtime):
#   dist\FuzzyExplore.exe        the app (portable: run it from anywhere)
#   dist\FuzzyExplore-Setup.exe  per-user installer (Start menu, startup, Installed apps entry)
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path

dotnet publish "$here\src\FuzzyExplore.csproj" -c Release -o "$here\dist" -nologo
if ($LASTEXITCODE -ne 0) { throw "App build failed" }

dotnet publish "$here\installer\FuzzyExplore.Setup.csproj" -c Release -o "$here\dist" -nologo
if ($LASTEXITCODE -ne 0) { throw "Setup build failed" }

Write-Host "`nBuilt:"
Get-ChildItem "$here\dist\*.exe" | ForEach-Object { Write-Host ("  {0}  ({1:N0} KB)" -f $_.FullName, ($_.Length / 1KB)) }
