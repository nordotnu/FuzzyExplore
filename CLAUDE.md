# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

FuzzyExplore is a Windows tray app (.NET 10, WPF, C#): press Ctrl+P in File Explorer, fuzzy-search the folder the active
tab shows (a C# port of fzf's matcher), and Enter navigates that same tab or opens the file. Version 1.0 was named
ExplorerFzf; code that mentions that name exists only to migrate or remove the old install.

More specific guidance lives in `src/Fzf/CLAUDE.md` (matcher, fzf parity) and `src/Shell/CLAUDE.md` (Explorer COM,
WinRT, install/packaging code).

## Commands

All scripts are Windows PowerShell and run from the repo root. Output goes to `dist\` (git-ignored).

```powershell
.\build.ps1                        # dist\FuzzyExplore.exe (portable, single-file, ReadyToRun) + dist\FuzzyExplore-Setup.exe
.\build-msix.ps1 [-Register]       # Store package dist\FuzzyExplore_<ver>_x64.msix; -Register installs it locally (Developer Mode)
.\build-winget.ps1 | .\build-choco.ps1 | .\build-scoop.ps1   # package manifests; pass -GitHubRepo owner/repo for real ones
powershell -ExecutionPolicy Bypass -File tools\make-assets.ps1       # regenerate app.ico, MSIX logos, Store art
powershell -ExecutionPolicy Bypass -File tools\make-screenshots.ps1  # Store screenshots (needs a current build.ps1)
dotnet build src\FuzzyExplore.csproj -c Release                      # quick compile check
```

There is no unit-test project and no linter. Verification is done with the app's own dev commands (below), and for the
matcher by comparing against the real `fzf` (installed on this machine). See `src/Fzf/CLAUDE.md`.

### Dev commands

The app is a WinExe with no console, so headless commands write their report to a file. They run before the
single-instance check, so they work while the installed copy is running:

| Command | Purpose |
| --- | --- |
| `--rank <list.txt> "<query>" <out.txt>` | rank a list of paths exactly like the engine (compare with `fzf --filter --scheme=path`) |
| `--bench <folder> <out.txt> [queries…]` | index a folder, time full and char-by-char searches |
| `--micro <folder> <out.txt> <query>` | per-phase timings of the match loop |
| `--probe <out.txt>` | list open Explorer windows and the folder each active tab shows |
| `--navtest <hwnd> <folder> [itemToSelect]` | navigate a specific Explorer window in place (report in `%TEMP%\efzf\nav.txt`) |
| `--diag <out.txt> [on\|off]` | packaging state: identity, settings folder, startup task (optionally toggles it) |

UI dev flags start the real app (and hit the single-instance mutex, so stop a running copy first):
`--show <folder> [--query q]` (takes focus like the hotkey); `--preview <folder> [--query q] [--filter Files|Folders]
[--display-root text]` (never takes focus); `--welcome`; `--theme dark|light`, `--no-acrylic`, `--accent default`;
`--render <png> [--scale 2]` renders the preview or welcome window off-screen to a PNG and exits. Prefer `--render`
for checking UI: it doesn't put windows on the user's screen or capture their desktop.

## Architecture

**Process model.** One resident process (`AppHost`). It owns a hidden `MessageWindow` that receives WM_HOTKEY and tray
callbacks, `ExplorerHotkey`, `TrayIcon`, the prewarmed `SearchWindow` (created and rendered once at startup, then only
shown and hidden), the `WelcomeWindow`, and a watcher that live-reloads `settings.json`. Startup is guarded by the mutex
`Local\FuzzyExplore.SingleInstance`; a second launch signals `Local\FuzzyExplore.Show` (the running copy shows its
welcome window) and exits. The installers stop a running copy through `Local\FuzzyExplore.Exit`.

**Hotkey → results → action:**
1. `ExplorerHotkey` registers the hotkey only while a `CabinetWClass` window is in the foreground (a `SetWinEventHook`
   on foreground changes), so other apps keep their own Ctrl+P. Keep it that way: no global keyboard hook, and no
   hotkey that stays registered.
2. `ExplorerShell.FromWindow` resolves the active Windows 11 tab through COM (`IShellWindows` → `IShellBrowser`) and
   reads its folder.
3. `IndexCache.Acquire(root)` returns an `IndexSlot`: a cached `FileIndex` shown immediately, plus a background refresh
   that is promoted only if its content hash differs. `FileIndex` is a parallel directory walker writing into chunked,
   append-only storage (names in char arenas, parent paths shared per directory). Readers may use any entry below
   `Count` while the walk continues.
4. `SearchEngine` runs on its own thread, and only the latest request matters. It keeps the previous result so that
   typing more characters only re-scans the previous matches (`Pattern.IsRefinement`), and newly indexed entries are
   matched incrementally. Scans are parallel and keep the top K in a heap. Each entry is first checked against a 64-bit
   `CharMask`, which skips most non-matches without running the matcher. Ranks are packed into a `ulong` (score,
   pathname tiebreak, length, 24-bit entry id), which is why `FileIndex.MaxEntries` is 2^24.
5. `ResultsView` is a custom-drawn `FrameworkElement`, not a ListBox. It draws only visible rows and computes highlight
   positions lazily per row.
6. Actions live in `SearchWindow`: Enter calls `ExplorerTab.Navigate` (same tab) or opens the file; Ctrl+Enter calls
   `NavigateAndSelectAsync`. Each falls back to a new `explorer.exe` window if the tab is gone.

**One exe, three install modes.** Behavior branches on `AppPackage.IsPackaged`:
- **Portable** (`dist\FuzzyExplore.exe`, also what Scoop installs). Settings in `%APPDATA%\FuzzyExplore`; startup through
  the HKCU Run key.
- **Setup-installed** (`installer/`, also used by winget and Chocolatey). Per-user install to
  `%LOCALAPPDATA%\Programs\FuzzyExplore`, with an Installed-apps key `FuzzyExplore` and a Run value carrying
  `--autostart` (so sign-in launches stay quiet). `FuzzyExplore.exe --uninstall [--quiet]` is the uninstaller.
- **MSIX / Store** (`msix/`, `build-msix.ps1`). Startup is the manifest's startup task, controlled through raw WinRT
  calls. Settings live in the package's `LocalCache\Settings`, because AppData writes are redirected inside packages.
  `--uninstall` is ignored.

**Single sources of truth that other files depend on:**
- `Directory.Build.props` `<Version>`: drives the assembly and file versions, the Installed-apps `DisplayVersion`, the
  MSIX version (`x.y.z.0`) and every package manifest.
- `Installation.Publisher` (`src/Shell/Installation.cs`): must equal the winget and Chocolatey publisher/author.
  `build-winget.ps1` and `build-choco.ps1` read it from that file.
- `AppPackage.StartupTaskId` must match the `TaskId` in `msix/AppxManifest.xml`.
- Package manifests carry the SHA256 of the exact `dist\` files. Regenerate them after every build that will be
  released, and never re-upload a different file under the same version.

**Packaging folders:** `msix/` (manifest template + generated logos), `store/` (listing text, privacy policy,
screenshots), `winget/`, `choco/`, `scoop/` (templates + a README checklist each). The build scripts fill in the
`__TOKENS__`; optional URL tokens that get no value make the script drop that line.

## Things that bite

- **Windows PowerShell 5.1 corrupts non-ASCII text.** `Get-Content -Raw` / `Set-Content` read BOM-less UTF-8 files as
  ANSI; this has garbled `·`, `…` and `→` in XAML and C# here before. Edit files with the Edit tool, or use
  `[IO.File]::ReadAllText/WriteAllText` with an explicit UTF-8 encoding.
- **`Start-Process -Wait` also waits for child processes.** The setup launches the tray app, so the wait never ends.
  Use `[Diagnostics.Process]::Start(file, args)` followed by `.WaitForExit()`.
- **PowerShell variable names are case-insensitive** (`$W` and `$w` are the same variable). This broke screenshot
  layout once.
- **csproj choices that look optional but aren't:**
  - No `InvariantGlobalization`: WPF's caret crashes under it with non-English keyboard layouts.
  - `<Using Include="System.IO" />` is needed because WPF projects drop it from implicit usings.
  - Software rendering is the default (`Settings.GpuRendering`): it saves about 150 MB of graphics-driver memory.
- **Tests run on the developer's real machine.** Installing or uninstalling (setup, `-Register`, the package
  managers) changes the user's Start menu, HKCU Run key and Installed apps, and a running `dist\FuzzyExplore.exe` locks
  the build output. The user normally has the setup-installed copy running: restore it afterwards (start it with
  `--autostart` so it stays quiet). Never send keystrokes to test the hotkey; use `--show` / `--preview`.
- **New settings.** Add a property to `Settings` (JSON is source-generated through `SettingsJson`, camelCase,
  comments allowed). If the setting changes what gets indexed, include it in `Settings.IndexKey` so cached indexes are
  rebuilt.
