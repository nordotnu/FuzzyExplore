# Microsoft Store submission: FuzzyExplore

Everything Partner Center asks for, ready to paste. Items in **[brackets]** are yours to fill in.

## Before you submit

1. Sign in at <https://partner.microsoft.com/dashboard> (individual or company developer account; both are free).
2. **Apps and games → New product → MSIX or PWA app**, then reserve the name **FuzzyExplore**.
3. Open **Product management → Product identity** and copy three values:
   - `Package/Identity/Name`
   - `Package/Identity/Publisher`
   - `Package/Properties/PublisherDisplayName`
4. Build the package with those values:
   ```powershell
   .\build-msix.ps1 -IdentityName "<Package/Identity/Name>" -Publisher "<Package/Identity/Publisher>" -PublisherDisplayName "<PublisherDisplayName>"
   ```
   This writes `dist\FuzzyExplore_1.0.0.0_x64.msix`. Upload it under **Packages**. Leave it unsigned; the Store signs it.
5. Host [privacy-policy.html](privacy-policy.html) anywhere public (GitHub Pages, your website) and use that URL below.
6. Fill in the sections below and press **Submit for certification**. Review usually takes a few business days.

To release an update: bump `<Version>` in `Directory.Build.props`, rebuild with the same three values, and create a new submission. Installed copies update automatically.

---

## Pricing and availability

- **Pricing:** Free
- **Markets:** All markets
- **Visibility:** Public audience, discoverable in the Store
- **Release:** as soon as it passes certification (or schedule a date)

## Properties

- **Category:** Utilities & tools → **File managers** (alternative: Productivity)
- **Privacy policy URL:** [URL where privacy-policy.html is hosted]
- **Website:** [optional]
- **Support contact info:** [support email address or URL]
- **System requirements:** Keyboard (required), Mouse (recommended); Windows 10 version 1809 or later; x64. If Partner Center offers both a minimum and a recommended column, use the same values in both.
- **Product declarations:**
  - "This app has been tested to meet accessibility guidelines": leave unchecked
  - Customers can install to removable storage: leave the default
  - "This product depends on non-Microsoft drivers or NT services": No
- **Display mode / other declarations:** defaults

## Age ratings (IARC questionnaire)

Pick **"All other app types"** (a utility, not a game, social or browser app) and answer:

| Question (paraphrased) | Answer |
| --- | --- |
| Violence, fear, sexuality, gambling, drugs, crude humour | No |
| Users can talk to or share content with other users | No |
| Shares the user's location with other users | No |
| Lets users buy digital goods | No |
| Unrestricted internet access (e.g. a web browser) | No |
| Collects personal data | No |

Expected result: 3+ / Everyone (the lowest rating in every region).

## Store listing (English, United States)

### Product name
FuzzyExplore

### Short description
Press Ctrl+P in any File Explorer window to fuzzy-search its files and folders, then jump straight to them.

### Description
FuzzyExplore brings fast, fuzzy file search to File Explorer.

Open any File Explorer window and press Ctrl+P. A search box appears over the window, already scoped to the folder you're in. Type a few letters of a file or folder name and the best matches appear as you type. Press Enter to jump to a folder in the same Explorer tab, or to open a file with its default app.

FuzzyExplore uses fuzzy matching in the style of the popular fzf tool, so you don't need exact names. "ordctl" finds OrdersController.cs, and "cmp ord" finds components\OrderList.tsx. Results are ranked the way fzf ranks them, with matches in file names first.

FuzzyExplore is built for speed:
• It runs in the background, so the window opens the moment you press the key.
• It searches as you type, on all processor cores, and shows results while large folders are still being read.
• It remembers recently searched folders, so searching them again is instant.

Keys:
• Enter: go to the folder in the same tab, or open the file
• Ctrl+Enter: show the item selected in its folder
• Ctrl+C: copy the full path
• Tab: show only files, or only folders
• Alt+Up: search the parent folder instead
• Esc: close

Search syntax (the same as fzf): 'exact for an exact match, ^start, end$ (for example .cs$), !exclude, and a | b for either term. A query with uppercase letters is case-sensitive.

Ctrl+P is only taken over while File Explorer has focus, so every other app keeps its own Ctrl+P. You can change the hotkey, the folders to skip, the theme and more in a simple settings file.

Private by design: FuzzyExplore never connects to the internet. File names are only read on your PC to show results, and nothing is collected or sent anywhere.

FuzzyExplore follows your Windows light or dark theme and your accent color.

### What's new in this version
First release.

### Product features (one per line, up to 20)
- Press Ctrl+P in any File Explorer window to search the folder you're in
- Fuzzy matching in the style of fzf: a few letters are enough
- Results as you type, ranked like fzf with file-name matches first
- Enter jumps to a folder in the same Explorer tab, or opens a file
- Ctrl+Enter shows a file selected in its folder
- Filter to files only or folders only with Tab
- Alt+Up searches the parent folder
- Copy any result's full path with Ctrl+C
- fzf search syntax: exact, prefix, suffix, exclude and OR terms
- The hotkey is only active in File Explorer, so other apps keep Ctrl+P
- Starts with Windows and waits in the tray
- Follows your light or dark theme and accent color
- Works offline: nothing leaves your PC

### Screenshots (1920 × 1080, in this order)
| File | Caption (optional field) |
| --- | --- |
| screenshots/1-search.png | Press Ctrl+P in File Explorer and search the folder you're in |
| screenshots/2-fuzzy.png | Fuzzy matching, like fzf: a few letters are enough |
| screenshots/3-folders.png | Jump to folders in the same Explorer tab |
| screenshots/4-welcome.png | Lives in the tray and starts with Windows |

### Store logos (optional)
- 1:1 box art: logos/BoxArt-1080x1080.png
- 2:3 poster art: logos/Poster-720x1080.png
- 300 × 300 app tile icon (if asked): logos/StoreLogo-300x300.png

### Search terms (up to 7)
fuzzy finder · file search · find files · quick open · file explorer · ctrl p · folder search

### Copyright and trademark info
© 2026 [your name or company]

### Additional license terms
Includes software from fzf (MIT License, © Junegunn Choi); see Third-party notices in the app.

### Developed by
[your name or company]

## Submission options

### Notes for certification
FuzzyExplore runs in the system tray. The first launch shows a welcome window that explains how to use it.

To test it:
1. Open any File Explorer window on a folder with some files (the welcome window's "Open File Explorer" button opens your user folder).
2. With that Explorer window focused, press Ctrl+P. A search window appears over it.
3. Type part of a file or folder name (for example "doc" or "desk"). Results update as you type.
4. Select a folder and press Enter: the same Explorer tab moves to it. Select a file and press Enter: it opens in its default app. Ctrl+Enter shows the item selected in its folder.
5. Right-click the tray icon for "How to use", "Start with Windows", settings and Exit.

The hotkey is only active while File Explorer is the foreground window. In other apps Ctrl+P is not intercepted, so nothing happens there by design.

The app needs no account and no internet connection.

### Restricted capability: runFullTrust (if Partner Center asks why)
FuzzyExplore is a desktop (Win32) app packaged with MSIX. It needs full trust to:
- register a keyboard shortcut that is only active while File Explorer is focused
- show a notification-area (tray) icon
- read the folder shown in the active File Explorer tab, and move that tab to a selected folder, through File Explorer's documented COM automation interfaces
- list the files in the folder the user chose to search

It does not use the network, install drivers or services, or change system settings.
