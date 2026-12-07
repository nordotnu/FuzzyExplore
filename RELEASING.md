# Releasing FuzzyExplore

How to build every package and publish a release. For using the app, see the [README](README.md).

## Distribution

| Channel | Users get | Build | Submission checklist |
| --- | --- | --- | --- |
| Microsoft Store | MSIX package (includes .NET) | `build-msix.ps1` | [store/listing.md](store/listing.md) |
| winget | `FuzzyExplore-Setup.exe` | `build-winget.ps1` | [winget/README.md](winget/README.md) |
| Chocolatey | `FuzzyExplore-Setup.exe` | `build-choco.ps1` | [choco/README.md](choco/README.md) |
| Scoop | `FuzzyExplore.exe` (portable) | `build-scoop.ps1` | [scoop/README.md](scoop/README.md) |
| Direct download | `FuzzyExplore-Setup.exe` | `build.ps1` | |

To release a version:

1. Bump `<Version>` in `Directory.Build.props`.
2. Run `.\build.ps1` (and `.\build-msix.ps1 …` for the Store).
3. Create a GitHub release `v<version>` with both `dist\FuzzyExplore-Setup.exe` and `dist\FuzzyExplore.exe`.
4. Run `build-winget.ps1`, `build-choco.ps1` and `build-scoop.ps1` with `-GitHubRepo nordotnu/FuzzyExplore -VerifyDownload`, then submit each one as its checklist describes.

Every manifest carries the SHA256 of the exact files you built, so upload those files and never replace them.

## Building and the setup

```powershell
.\build.ps1                    # -> dist\FuzzyExplore-Setup.exe and dist\FuzzyExplore.exe
.\dist\FuzzyExplore-Setup.exe   # per-user install, no admin rights
```

The setup:

- installs to `%LOCALAPPDATA%\Programs\FuzzyExplore`
- adds a Start menu entry
- starts with Windows (checkbox, on by default)
- adds an entry in **Settings → Apps → Installed apps** so you can uninstall it

Running a newer setup updates in place: it closes the running copy, replaces it and keeps your settings. Uninstalling also keeps your settings in `%APPDATA%\FuzzyExplore`. The first launch shows a welcome window; launching it again while it runs (for example from Start) shows that window again.

Silent options: `FuzzyExplore-Setup.exe --silent [--no-startup] [--no-launch]`. With `--no-launch`, an update still restarts the app if it was running. To uninstall from a script: `"%LOCALAPPDATA%\Programs\FuzzyExplore\FuzzyExplore.exe" --uninstall --quiet`.

`dist\FuzzyExplore.exe` also works on its own without installing; it lives in the tray. Both executables need the .NET 10 Desktop Runtime. You can toggle **Start with Windows** at any time from the tray icon's menu.


## Microsoft Store package

```powershell
.\build-msix.ps1 -IdentityName "<from Partner Center>" -Publisher "CN=<from Partner Center>" -PublisherDisplayName "<from Partner Center>"
```

This builds `dist\FuzzyExplore_<version>_x64.msix` (about 60 MB, since it includes the .NET runtime). It's unsigned; the Store signs it.

- The three identity values are on Partner Center's **Product identity** page, after you reserve the name FuzzyExplore.
- Without parameters you get a local test build. `-Register` installs it for the current user (needs Windows Developer Mode); remove it with `Get-AppxPackage FuzzyExplore.Dev | Remove-AppxPackage`.
- Needs the Windows 10/11 SDK (`makeappx.exe`, `makepri.exe`).

Everything else for the submission is in [`store/`](store/):

- [`store/listing.md`](store/listing.md): the description, features, search terms, age-rating answers, notes for the certification testers and a step-by-step checklist
- [`store/privacy-policy.html`](store/privacy-policy.html): the privacy policy to host
- `store/screenshots/`: four 1920×1080 screenshots
- `store/logos/`: box art and a Store logo

In the Store build, the app behaves a little differently:

- Start with Windows uses the package's startup task, so it also appears in Settings → Apps → Startup.
- Settings live in the package's data folder; tray → Edit settings… opens the right file.
- Windows installs, updates and uninstalls it, so `--uninstall` does nothing.
- `fuzzyexplore` can be started from Run or a terminal.

Images are generated from code: `tools\make-assets.ps1` draws the icon, all package logo sizes and the Store art. `tools\make-screenshots.ps1` renders the screenshots from a made-up demo project (run `build.ps1` first).

## winget

```powershell
.\build-winget.ps1 -GitHubRepo nordotnu/FuzzyExplore -PrivacyUrl <url> -VerifyDownload
```

This generates and validates the winget manifests for `FuzzyExplore-Setup.exe` in winget-pkgs' layout
(`dist\winget\manifests\n\NourMazoukh\FuzzyExplore\<version>\`), from the templates in [`winget/`](winget/). Without
parameters it makes a draft with a placeholder URL, only good for validating.

- winget installs silently with `--silent --no-launch`, and `winget upgrade` restarts the app if it was running.
- It installs the .NET 10 Desktop Runtime first if it's missing.

[`winget/README.md`](winget/README.md) has the full submission checklist (hosting, testing, the pull request, updates).

## Chocolatey

```powershell
.\build-choco.ps1 -GitHubRepo nordotnu/FuzzyExplore -Owners <chocolatey user name> -LicenseUrl <url> -VerifyDownload
```

This generates the package from [`choco/`](choco/) into `dist\choco\fuzzyexplore\`, checks it against the community
repository's required rules, and packs `dist\fuzzyexplore.<version>.nupkg` when Chocolatey is installed.

- The package downloads the setup from your release, checks its SHA256 and runs `--silent --no-launch`.
- `/NoStartup` adds `--no-startup`.
- The .NET 10 Desktop Runtime is a dependency.
- The license URL points to `LICENSE` at the release tag (the community repository requires one).

Full steps are in [`choco/README.md`](choco/README.md).

## Scoop

```powershell
.\build-scoop.ps1 -GitHubRepo nordotnu/FuzzyExplore -VerifyDownload
```

This writes `dist\scoop\bucket\fuzzyexplore.json` for the portable `FuzzyExplore.exe`. The manifest:

- creates a Start menu shortcut
- leaves "Start with Windows" to the user, and removes that entry on uninstall
- lets a bucket's update bot pick up new GitHub releases by itself

Publish it in your own bucket first; Scoop Extras later. See [`scoop/README.md`](scoop/README.md).
