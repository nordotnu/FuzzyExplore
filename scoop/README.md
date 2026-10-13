# Scoop: FuzzyExplore

Scoop installs portable apps from "buckets", which are Git repositories of JSON manifests. FuzzyExplore's manifest
downloads the standalone `FuzzyExplore.exe` from your release: no setup, a Start menu shortcut, and
"Start with Windows" left to the user.

```powershell
scoop bucket add fuzzyexplore https://github.com/<owner>/<bucket repo>
scoop install fuzzyexplore/fuzzyexplore
```

## Where to publish it

- **Your own bucket (start here).** It works right away and needs nobody's approval.
- **Scoop Extras** (`scoop install extras/fuzzyexplore`), later. Extras is the official bucket for GUI apps. Its
  maintainers decide whether an app is well-known enough, so it's easier once FuzzyExplore has some users and stars.
- **Not Scoop Main:** it only takes command-line tools.

## Release steps

1. **Build:** `.\build.ps1` produces `dist\FuzzyExplore.exe`.
2. **Publish it:** attach exactly `dist\FuzzyExplore.exe` to the GitHub release `v1.0.0`, next to
   `FuzzyExplore-Setup.exe`. The asset name must be `FuzzyExplore.exe`; auto-update relies on it.
3. **Generate the manifest:**
   ```powershell
   .\build-scoop.ps1 -GitHubRepo <owner>/<repo> -VerifyDownload
   ```
   This writes `dist\scoop\bucket\fuzzyexplore.json` with the SHA256 and auto-update rules, and checks it.
4. **Create your bucket** (once). On GitHub, create a repository from the template
   [ScoopInstaller/BucketTemplate](https://github.com/ScoopInstaller/BucketTemplate) (for example `scoop-bucket`). It
   comes with checks and an update bot.
5. **Add the manifest:** copy `dist\scoop\bucket\fuzzyexplore.json` to the bucket repository's `bucket/` folder, then
   commit and push.
6. **Test it** (needs Scoop, from scoop.sh):
   ```powershell
   scoop bucket add fuzzyexplore https://github.com/<owner>/scoop-bucket
   scoop install fuzzyexplore/fuzzyexplore
   scoop uninstall fuzzyexplore
   ```

### Later: Scoop Extras

Fork [ScoopInstaller/Extras](https://github.com/ScoopInstaller/Extras), add `bucket/fuzzyexplore.json`, and open a pull
request. Its checks validate the manifest, and the maintainers review the app.

## Releasing an update

Publish release `v1.0.1` with the new `FuzzyExplore.exe`. Then:

- **Your bucket:** the BucketTemplate's update bot reads the manifest's `checkver`/`autoupdate` and updates the
  version and hash by itself (it runs on a schedule). Or run `.\build-scoop.ps1 -GitHubRepo <owner>/<repo>` and
  commit the result.
- **Users:** `scoop update fuzzyexplore`. Scoop refuses while the app is running, so exit FuzzyExplore from its tray
  icon first (the manifest's notes say so).

## How it behaves (tested)

- **Shortcut:** Scoop puts the exe in `scoop\apps\fuzzyexplore\<version>\` and links `current` to it. The shortcut is
  `Start menu\Scoop Apps\FuzzyExplore`.
- **Start with Windows:** the user turns it on in the welcome window or tray menu. The entry points through `current`,
  so it keeps working after `scoop update`.
- **Uninstall:** `scoop uninstall` removes the startup entry (`scoop update` keeps it). Settings in
  `%APPDATA%\FuzzyExplore` are kept.
- **.NET:** the app needs the .NET 10 Desktop Runtime. The manifest suggests `extras/windowsdesktop-runtime` (admin) and
  its notes mention winget. Without it, Windows shows a dialog with a download link.
