# winget submission: FuzzyExplore

winget doesn't host apps. You host the installer at a public HTTPS address, and a pull request to
[microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) adds three small YAML manifests that point to it.
After it's merged, anyone can run:

```powershell
winget install fuzzyexplore          # or: winget install NourMazoukh.FuzzyExplore
```

## Decide once

- **Package identifier:** `NourMazoukh.FuzzyExplore`. The publisher part must match the publisher the setup writes to
  Installed apps (`Installation.Publisher` in `src/Shell/Installation.cs`, currently "Nour Mazoukh").
- **License:** the manifest says `Freeware` (free to use, source not public). If you open-source it, pass
  `-License MIT -LicenseUrl <url>` (and keep THIRD-PARTY-NOTICES.txt for fzf).
- **Where the installer lives:** usually GitHub Releases on a public repository. The repository can hold only the
  releases if you'd rather keep the source private. Any HTTPS host works if the address includes the version and
  the file behind it never changes.

## Release steps

1. **Build:** `.\build.ps1` produces `dist\FuzzyExplore-Setup.exe`.
2. **Publish the installer:** create a release with the tag `v1.0.0` and attach exactly that file.
   Never replace an uploaded file: winget checks its SHA256, and a changed file breaks every install of that version.
3. **Host the privacy policy:** use [store/privacy-policy.html](../store/privacy-policy.html), the same page as for the
   Store (GitHub Pages works).
4. **Generate the manifests:**
   ```powershell
   .\build-winget.ps1 -GitHubRepo <owner>/<repo> -PrivacyUrl <privacy policy URL> -VerifyDownload
   ```
   This writes `dist\winget\manifests\n\NourMazoukh\FuzzyExplore\1.0.0\` (3 files) and runs `winget validate`.
   `-VerifyDownload` downloads the uploaded installer and checks it's the same file you built.
   If you don't use GitHub, pass `-InstallerUrl`, `-PackageUrl` and `-SupportUrl` yourself.
5. **Optional: test the real winget install.** This needs a one-time admin setting:
   ```powershell
   winget settings --enable LocalManifestFiles        # admin terminal, once
   winget install --manifest dist\winget\manifests\n\NourMazoukh\FuzzyExplore\1.0.0
   ```
   Or test in a clean Windows Sandbox with `Tools\SandboxTest.ps1` from the winget-pkgs repository.
6. **Submit**, in one of two ways:
   - **WingetCreate** (it opens the pull request for you):
     ```powershell
     winget install Microsoft.WingetCreate
     wingetcreate submit --token <GitHub personal access token> dist\winget\manifests\n\NourMazoukh\FuzzyExplore\1.0.0
     ```
   - **By hand:** fork microsoft/winget-pkgs, copy the folder to
     `manifests/n/NourMazoukh/FuzzyExplore/1.0.0/`, and open a pull request (one version per pull request).
7. **Sign the Contributor License Agreement** when the bot asks (first pull request only).
8. **Wait for validation.** An automated pipeline installs the package in a clean VM, scans it and checks the
   Installed-apps entry, then a moderator merges it. That usually takes a few days.

## Releasing an update

1. Bump `<Version>` in `Directory.Build.props` and run `.\build.ps1`.
2. Create release `v1.0.1` with the new `FuzzyExplore-Setup.exe`.
3. `.\build-winget.ps1 -GitHubRepo <owner>/<repo> -PrivacyUrl <url> -ReleaseNotes "What changed" -VerifyDownload`
4. Submit the new version folder the same way (or `wingetcreate update NourMazoukh.FuzzyExplore --version 1.0.1 --urls <installer URL> --submit --token <token>`).

`winget upgrade` runs the new setup, which closes the running app, replaces it and starts it again.

## What winget does with this package (tested)

| winget command | What runs | Result |
| --- | --- | --- |
| `winget install fuzzyexplore` | .NET 10 Desktop Runtime if missing (needs admin, once), then `FuzzyExplore-Setup.exe --silent --no-launch` | Installed per user with a Start menu entry, the startup entry and an Installed-apps entry. Not launched (silent installs shouldn't pop up apps). It starts at the next sign-in, or from Start |
| `winget install -i fuzzyexplore` | the setup window | Install with the usual checkboxes |
| `winget upgrade fuzzyexplore` | `FuzzyExplore-Setup.exe --silent --no-launch` | Closes the running copy, updates it and starts it again; settings are kept |
| `winget uninstall fuzzyexplore` | `FuzzyExplore.exe --uninstall --quiet` (from Installed apps) | Removes everything except the settings |

winget recognizes the installed app through its Installed-apps entry: name `FuzzyExplore`, version = `PackageVersion`,
publisher = `Publisher`, key name = `ProductCode`.

## Good to know

- **Code signing isn't required.** But the installer is unsigned, embeds an exe and adds itself to startup, a
  combination antivirus heuristics sometimes flag in the validation pipeline. Signing it once you have a certificate
  reduces that, and makes Windows show your name as the publisher.
- **Store and winget together:** when the Microsoft Store listing is live, winget can also install the Store version
  (`winget install FuzzyExplore --source msstore`) with no extra work. That's a separate entry from this one. Users
  should pick one: both start at sign-in, and only one stays running.
