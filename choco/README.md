# Chocolatey submission: FuzzyExplore

A Chocolatey package is a small `.nupkg`: a description file (`fuzzyexplore.nuspec`) and scripts that download
`FuzzyExplore-Setup.exe` from your release, check its SHA256 and run it silently. You push it to the
[Chocolatey Community Repository](https://community.chocolatey.org/), where it's checked and moderated. After it's
approved, anyone can run:

```powershell
choco install fuzzyexplore
choco install fuzzyexplore --params "'/NoStartup'"   # don't start with Windows
```

## Decide once

- **License URL (required).** The community repository rejects packages without a license link. FuzzyExplore has no
  license file yet: add one to the repository (for example `LICENSE.txt`, and the script finds it) or pass
  `-LicenseUrl` to a page with your terms. Choosing the license (freeware terms, MIT, ...) is up to you.
- **Maintainer account.** Create an account at community.chocolatey.org. Your user name goes in `-Owners`, and the API
  key from your account page is used by `choco push`.
- **Public package source.** Chocolatey asks for a public link to the package's files (`packageSourceUrl`). By
  default the script points to the `choco/` folder of your GitHub repository; pass `-PackageSourceUrl` if it lives
  elsewhere.
- **Icon.** By default the script uses `store/logos/StoreLogo-300x300.png` from your repository through the jsDelivr
  CDN (Chocolatey rejects raw.githubusercontent.com icons). That needs the repository, or at least that file, to be public.

## Release steps

1. **Build:** `.\build.ps1` produces `dist\FuzzyExplore-Setup.exe`.
2. **Publish the installer:** create the GitHub release `v1.0.0` with exactly that file, the same release winget
   uses.
3. **Install Chocolatey** if you don't have it (see chocolatey.org/install). It's needed to pack, test and push.
4. **Build the package:**
   ```powershell
   .\build-choco.ps1 -GitHubRepo <owner>/<repo> -Owners <chocolatey user name> -LicenseUrl <url> -VerifyDownload
   ```
   This writes the package source to `dist\choco\fuzzyexplore\`, checks the repository's required rules (description
   length, URLs, tags, icon host, script syntax) and runs `choco pack`, producing `dist\fuzzyexplore.1.0.0.nupkg`.
5. **Test it locally** (admin terminal):
   ```powershell
   choco install fuzzyexplore --source "'dist;https://community.chocolatey.org/api/v2/'" -y
   choco uninstall fuzzyexplore -y
   ```
   The second source is there so the .NET runtime dependency can be found.
6. **Push:**
   ```powershell
   choco apikey --key <your API key> --source https://push.chocolatey.org/
   choco push dist\fuzzyexplore.1.0.0.nupkg --source https://push.chocolatey.org/
   ```
7. **Moderation:** automated validation and a test install in a clean VM run first, then a human moderator reviews
   it. The first version of a package can take days to a couple of weeks. Messages arrive on the package page and
   by email.

## Releasing an update

1. Bump `<Version>` in `Directory.Build.props`, run `.\build.ps1`, and publish release `v1.0.1` with the new setup.
2. `.\build-choco.ps1 -GitHubRepo <owner>/<repo> -Owners <you> -LicenseUrl <url> -ReleaseNotes "What changed" -VerifyDownload`
3. `choco push dist\fuzzyexplore.1.0.1.nupkg --source https://push.chocolatey.org/`

`choco upgrade fuzzyexplore` runs the new setup, which closes the running app, updates it and starts it again
(as the signed-in user, even though choco runs as admin).

## What the package does (tested with the real installer)

| Command | What runs | Result |
| --- | --- | --- |
| `choco install fuzzyexplore` | .NET 10 Desktop Runtime if missing, then `FuzzyExplore-Setup.exe --silent --no-launch` | Installed for the user running choco, with Start menu, startup and Installed-apps entries. Not launched: start it from Start |
| `... --params "'/NoStartup'"` | adds `--no-startup` | Same, without the startup entry |
| `choco upgrade fuzzyexplore` | the new setup, same switches | Updated in place, settings kept, restarted if it was running |
| `choco uninstall fuzzyexplore` | `FuzzyExplore.exe --uninstall --quiet`, found through its Installed-apps entry | Removed, except the user's settings |

## Good to know

- **Per-user install.** FuzzyExplore installs per user, in `%LOCALAPPDATA%`, so `choco install` installs it for the
  account that runs choco. That's the signed-in user in a normal admin terminal. Deployment tools that run choco as
  SYSTEM would install it for SYSTEM instead.
- **Code signing** isn't required, but signing the setup reduces antivirus false positives during moderation.
