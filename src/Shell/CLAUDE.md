# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this directory.

This folder is the Windows integration: File Explorer COM (`ExplorerShell.cs`), the focus-scoped hotkey, the tray icon,
shell icons, MSIX package support (`AppPackage.cs`) and the install layout (`Installation.cs`).

## COM and WinRT declarations

- The `[ComImport]` interfaces in `ExplorerShell.cs` are vtable contracts. Method **order** must match the Windows SDK
  exactly, inherited `IOleWindow` methods included. Trailing methods may be left out, but never ones in the middle.
  `IShellWindows` is `InterfaceIsDual` and declares only `Count` and `Item`.
- The active Windows 11 tab is the first `ShellTabWindowClass` child of the `CabinetWClass` window.
  `IShellBrowser.GetWindow` returns that tab's handle, which is how `FromWindow` picks the right `IShellWindows` item.
  Navigation uses `IShellBrowser.BrowseObject` (same tab); selection polls the view until it shows the target folder,
  then calls `IShellView.SelectItem`.
- `AppPackage.cs` calls `StartupTask` and `AppInstance.GetActivatedEventArgs` through the **raw WinRT ABI**, with
  function pointers, HSTRINGs and polling `IAsyncInfo`. This avoids the ~25 MB Windows SDK projection. The interface IDs
  and vtable slots were read from `C:\Windows\System32\WinMetadata\Windows.ApplicationModel.winmd` (with
  `System.Reflection.Metadata`). Re-check them there before adding calls; don't guess.
- Check real behavior with `FuzzyExplore.exe --probe <out>`, which lists every Explorer window and its active tab's
  folder, and `--navtest <hwnd> <folder> [item]`. Use a throwaway Explorer window (`explorer.exe <folder>`), never one
  the user is working in. Capture it with `PrintWindow`, which captures only that window, not the screen.

## Installation.cs is compiled into two projects

`installer/FuzzyExplore.Setup.csproj` links this file, so it may only use the BCL and Win32: no `Settings`, UI or other
app types. It defines:
- the install directory and the Installed-apps key `FuzzyExplore`
- the Run value format (`"<exe>" --autostart`; `Autostart.LaunchedAtSignIn` relies on that argument)
- the named exit event
- the removal of a version 1.0 install (`ExplorerFzf`: process, Run value, shortcut, uninstall key, folder)

Process handling is limited to the **current Windows session** (`SessionProcesses`), so an elevated installer never
touches other users' copies. `Launch()` goes through `explorer.exe` when the setup runs elevated (Chocolatey, "Run as
administrator"): an elevated tray app can't drive the non-elevated File Explorer. A silent setup with `--no-launch`
still restarts the app if it was running (`IsRunning`), so `winget upgrade` and `choco upgrade` don't leave it closed.

## Packaged (MSIX) vs not

`Autostart`, `Settings.Folder`, `--uninstall` and the welcome window's startup switch branch on `AppPackage.IsPackaged`:

| Concern | Packaged | Unpackaged |
| --- | --- | --- |
| Startup | the manifest's `windows.startupTask` (`StartupTaskId`), enabled through WinRT; `DisabledByUser` can only be undone in Settings | HKCU Run key |
| Settings | the package's real `LocalCache\Settings` | `%APPDATA%\FuzzyExplore` |

Inside a package, writes to AppData and HKCU are redirected into the package, so Notepad would never see a settings
file written to `%APPDATA%`, and a Run key written from the package has no effect.

To test the packaged mode:
1. `.\build-msix.ps1 -Register` (needs Developer Mode; the registration points at `obj\msix\layout`).
2. Run with package identity through the alias: `fuzzyexplore.exe --diag <path>`. Write the report outside AppData,
   since AppData writes from the package are redirected.
3. Afterwards, `Get-AppxPackage FuzzyExplore.Dev | Remove-AppxPackage`, so the test package and the user's
   setup-installed copy don't both start at sign-in.
