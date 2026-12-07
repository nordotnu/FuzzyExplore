# FuzzyExplore

Fuzzy finder for Windows File Explorer, in the style of [fzf](https://github.com/junegunn/fzf). Press **Ctrl+P** in any
Explorer window, type a few letters, then press **Enter**: the current tab jumps to the folder, or the file opens.

No terminal and no copy-pasting paths. The hotkey is only active while File Explorer has focus, so other apps keep
their own Ctrl+P. It runs in the tray, works offline and sends nothing anywhere.

<a href="https://apps.microsoft.com/detail/9pntdm705fdf?mode=direct">
  <img src="https://get.microsoft.com/images/en-us%20dark.svg" width="200" alt="Get it from Microsoft"/>
</a>

![Searching a project folder](store/screenshots/1-search.png)

## Install

Requires Windows 10 (1809) or later, x64.

### winget

```powershell
winget install NourMazoukh.FuzzyExplore
```

winget installs the .NET 10 Desktop Runtime first if it's missing. Update with `winget upgrade NourMazoukh.FuzzyExplore`
and remove with `winget uninstall NourMazoukh.FuzzyExplore`.

### Microsoft Store

[![Get it from Microsoft](https://get.microsoft.com/images/en-us%20dark.svg)](https://apps.microsoft.com/detail/9pntdm705fdf?mode=direct)

Or from a terminal:

```powershell
winget install FuzzyExplore --source msstore
```

The Store version includes .NET and updates automatically.

Pick one of the two: both start with Windows, and only one copy runs at a time.

### Manual download

From the [latest release](https://github.com/nordotnu/FuzzyExplore/releases/latest):

- `FuzzyExplore-Setup.exe`: per-user install, no admin rights. Adds a Start menu entry, starts with Windows
  (optional) and appears in **Settings → Apps → Installed apps** for uninstalling.
- `FuzzyExplore.exe`: portable, no install. Settings go to `%APPDATA%\FuzzyExplore`.

Both need the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

### After installing

Start FuzzyExplore once from the Start menu (winget installs it without launching it), then press **Ctrl+P** in any
File Explorer window. The tray icon's menu has **Start with Windows**, **Edit settings…** and **Exit**.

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
- **Parallel walker.** Directories are listed on several threads, with names stored in compact shared buffers. Results show up while indexing is still running. On a test machine, `C:\Windows` (378k items) indexes in about 2.8 s, about 5.6× faster than `dir /s`.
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

## Building from source

Needs Windows, the .NET 10 SDK and Windows PowerShell. From the repository root:

```powershell
dotnet build src\FuzzyExplore.csproj -c Release   # quick compile check
.\build.ps1                                       # dist\FuzzyExplore.exe + dist\FuzzyExplore-Setup.exe
```

[RELEASING.md](RELEASING.md) covers the Store package, the winget, Chocolatey and Scoop manifests, and the release
steps.

## License

[MIT](LICENSE). The matcher is a port of fzf's algorithm (MIT, Junegunn Choi); see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
