# ExplorerFzf

fzf for Windows File Explorer. Press **Ctrl+P** in any Explorer window, type, then press **Enter**. The current tab jumps to the folder or the file opens.

No terminal and no copy-pasting paths.

## Install

```powershell
.\build.ps1                    # -> dist\ExplorerFzf-Setup.exe and dist\ExplorerFzf.exe
.\dist\ExplorerFzf-Setup.exe   # per-user install, no admin rights
```

The setup:

- installs to `%LOCALAPPDATA%\Programs\ExplorerFzf`
- adds a Start menu entry
- starts with Windows (checkbox, on by default)
- adds an entry in **Settings → Apps → Installed apps** so you can uninstall it

Running a newer setup updates in place: it closes the running copy, replaces it and keeps your settings. Uninstalling also keeps your settings in `%APPDATA%\ExplorerFzf`.

Silent options: `ExplorerFzf-Setup.exe --silent [--no-startup] [--no-launch]`. To uninstall from a script: `"%LOCALAPPDATA%\Programs\ExplorerFzf\ExplorerFzf.exe" --uninstall --quiet`.

`dist\ExplorerFzf.exe` also works on its own without installing; it lives in the tray. Both executables need the .NET 10 Desktop Runtime. You can toggle **Start with Windows** at any time from the tray icon's menu.

To release a new version, bump `<Version>` in `Directory.Build.props` and run `build.ps1`.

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

`%APPDATA%\ExplorerFzf\settings.json` (tray → **Edit settings…**). Changes apply as soon as you save.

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

Errors are written to `%APPDATA%\ExplorerFzf\error.log`.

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
                  Installation.cs (install/uninstall layout, shared with the setup)
src/UI/           search window (WPF) + custom-drawn results list, theme
installer/        ExplorerFzf-Setup.exe (embeds dist\ExplorerFzf.exe)
Directory.Build.props   shared version number
```

Developer commands (no UI): `--probe out.txt` lists the open Explorer windows and the folder each one shows. `--bench <folder> out.txt [queries…]` reports indexing and search timings. `--rank list.txt <query> out.txt` ranks a list of paths, for comparing with `fzf --filter --scheme=path`.
