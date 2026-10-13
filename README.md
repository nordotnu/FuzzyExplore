# FuzzyExplore

Fuzzy finder for Windows File Explorer, in the style of fzf. Press **Ctrl+P** in any Explorer window, type, then press **Enter**. The current tab jumps to the folder or the file opens.

No terminal and no copy-pasting paths. (Version 1.0 was called ExplorerFzf; the setup removes that version and keeps its settings.)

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
4. Run `build-winget.ps1`, `build-choco.ps1` and `build-scoop.ps1` with `-GitHubRepo <owner>/<repo> -VerifyDownload`, then submit each one as its checklist describes.

Every manifest carries the SHA256 of the exact files you built, so upload those files and never replace them.

## Install with the setup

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

To release a new version, bump `<Version>` in `Directory.Build.props` and run `build.ps1` (and `build-msix.ps1` for the Store).

## Microsoft Store package

```powershell
.uild-msix.ps1 -IdentityName "<from Partner Center>" -Publisher "CN=<from Partner Center>" -PublisherDisplayName "<from Partner Center>"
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
.\build-winget.ps1 -GitHubRepo <owner>/<repo> -PrivacyUrl <url> -VerifyDownload
```

This generates and validates the winget manifests for `FuzzyExplore-Setup.exe` in winget-pkgs' layout
(`dist\winget\manifests\n\NourMazoukh\FuzzyExplore\<version>\`), from the templates in [`winget/`](winget/). Without
parameters it makes a draft with a placeholder URL, only good for validating.

- winget installs silently with `--silent --no-launch`, and `winget upgrade` restarts the app if it was running.
- It installs the .NET 10 Desktop Runtime first if it's missing.

[`winget/README.md`](winget/README.md) has the full submission checklist (hosting, testing, the pull request, updates).

## Chocolatey

```powershell
.\build-choco.ps1 -GitHubRepo <owner>/<repo> -Owners <chocolatey user name> -LicenseUrl <url> -VerifyDownload
```

This generates the package from [`choco/`](choco/) into `dist\choco\fuzzyexplore\`, checks it against the community
repository's required rules, and packs `dist\fuzzyexplore.<version>.nupkg` when Chocolatey is installed.

- The package downloads the setup from your release, checks its SHA256 and runs `--silent --no-launch`.
- `/NoStartup` adds `--no-startup`.
- The .NET 10 Desktop Runtime is a dependency.
- The community repository requires a license URL, so add a license first.

Full steps are in [`choco/README.md`](choco/README.md).

## Scoop

```powershell
.\build-scoop.ps1 -GitHubRepo <owner>/<repo> -VerifyDownload
```

This writes `dist\scoop\bucket\fuzzyexplore.json` for the portable `FuzzyExplore.exe`. The manifest:

- creates a Start menu shortcut
- leaves "Start with Windows" to the user, and removes that entry on uninstall
- lets a bucket's update bot pick up new GitHub releases by itself

Publish it in your own bucket first; Scoop Extras later. See [`scoop/README.md`](scoop/README.md).

## Keys

| Key | Action |
| --- | --- |
| `Ctrl+P` *(in Explorer)* | Search the folder the current Explorer tab is showing |
| `Enter` | Folder: go there in the same Explorer tab. File: open it with its default app |
| `Ctrl+Enter` | Show in folder: go to the containing folder and select the item |
| `Ctrl+C` | Copy the full path |
| `Tab` / `Shift+Tab` | Cycle the filter: All → Files → Folders |
| `Alt+↑` / `Alt+↓` | Search the parent folder / go back down |
| `↑ ↓`, `Ctrl+K/J`, `Ctrl+P/N` | Move the selection (`PgUp`/`PgDn`, `Ctrl+Home/End` also work) |
| `Ctrl+U` | Clear the query |
| `Esc` | Close (also closes when it loses focus) |

Double-clicking a result does the same as `Enter`. If you reopen the finder in the same folder within 10 minutes, your last query is still there (pre-selected, so typing replaces it).

## Search syntax (the same as fzf)

| Query | Matches |
| --- | --- |
| `srvadm` | fuzzy: `ServerSuite\Admin` |
| `'json` | exact substring |
| `'core'` | exact, at word boundaries |
| `^src` | path starts with `src` |
| `.cs$` | path ends with `.cs` |
| `!test` | does not contain `test` |
| `ctrl \| view` | either term |
| `admin .cs$ !obj` | terms separated by spaces must all match |

The search is smart-case: an uppercase letter in a term makes that term case-sensitive.

Ranking is a C# port of fzf's own algorithm, using its `path` scheme (the one fzf uses with its built-in file walker), so results come out in the same order as fzf. In a test with 22 queries over 32,000 paths, 19 gave a ranking identical to `fzf --filter` across every result. The other 3 differed only in near-ties far down the list (from result #2,020 at the earliest).

## Settings

`%APPDATA%\FuzzyExplore\settings.json`; in the Store build, the package's data folder (tray → **Edit settings…** opens it either way). Changes apply as soon as you save.

```jsonc
{
  "hotkey": "Ctrl+P",                 // e.g. "Alt+Space", "F1", "Ctrl+Shift+F"; only active while Explorer has focus
  "skipDirectories": [".git", "node_modules", ".vs"],   // add "bin", "obj" to hide build output
  "skipHiddenSystem": true,           // skip $RECYCLE.BIN, System Volume Information, ...
  "followSymlinks": false,
  "maxResults": 500,
  "theme": "system",                  // "dark" | "light"
  "acrylic": true,                    // translucent background (Windows 11)
  "walkerThreads": 0,                 // 0 = automatic
  "gpuRendering": false               // software rendering is as fast here and ~150 MB lighter (restart to apply)
}
```

Errors are written to `error.log` in the same folder.

## Why it's fast

- **Always resident.** The window is created and rendered once when the app starts, then just shown and hidden, so it appears with no startup cost.
- **The hotkey exists only while Explorer has focus.** The app listens for focus changes and registers the key only then. Ctrl+P keeps working normally in every other app.
- **Parallel walker.** Directories are listed on several threads, with names stored in compact shared buffers. Results show up while indexing is still running. On this machine, `C:\Windows` (378k items) indexes in about 2.8 s, about 5.6× faster than `dir /s`.
- **Search** runs on a background thread, and each new keystroke cancels the previous search. Each entry first goes through a 64-bit character check that skips the full scoring for most non-matches. Matching runs on all cores, and the best 500 results are kept in a bounded heap. Typing more characters only re-checks the previous matches.
- **Recently searched folders stay in memory.** Reopening the same folder shows the cached index immediately and refreshes it in the background.
- **Custom-drawn result list.** Only the visible rows are drawn, and highlight positions are computed only for those rows.
- **Explorer is controlled through its own COM interfaces** (`IShellWindows`, `IShellBrowser::BrowseObject`, `IShellView::SelectItem`), which target the exact Windows 11 tab you were in.

## Project layout

```
src/Fzf/          fzf algorithm port (FuzzyMatchV2, exact/prefix/suffix) + extended query parser
src/Indexing/     parallel directory walker, chunked index, per-root cache
src/Search/       background search engine (incremental, parallel, top-K)
src/Shell/        Explorer COM integration, focus-scoped hotkey, tray icon, shell icons,
                  Installation.cs (setup layout), AppPackage.cs (MSIX identity, startup task)
src/UI/           search window (WPF) + custom-drawn results list, welcome window, theme
installer/        FuzzyExplore-Setup.exe (embeds dist\FuzzyExplore.exe)
msix/             AppxManifest.xml template + generated package logos
store/            Store listing, privacy policy, screenshots, listing art
winget/           winget manifest templates + submission checklist
choco/            Chocolatey package templates (nuspec, install/uninstall scripts) + checklist
scoop/            Scoop manifest template + checklist
tools/            asset and screenshot generators
Directory.Build.props   shared version number
THIRD-PARTY-NOTICES.txt fzf's MIT license (also shown in the app)
```

Developer commands (no UI): `--diag out.txt [on|off]` reports packaging state (identity, settings folder, startup task) and can switch startup. `--probe out.txt` lists the open Explorer windows and the folder each one shows. `--bench <folder> out.txt [queries…]` reports indexing and search timings. `--rank list.txt <query> out.txt` ranks a list of paths, for comparing with `fzf --filter --scheme=path`.
