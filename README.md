# Minzero Browser

A small, quiet browser for Windows, made to replace Zen. It's a Windows take on
[Search](https://github.com/driceroland/Search) (a Mac browser by Office Commun, MIT),
built with C# / WPF and the Edge engine Windows already ships (WebView2).

## Build

```
build.bat
```

Publishes a single-file `MinzeroBrowser.exe` (about 4 MB; needs the .NET 8 Desktop Runtime) into this folder, zips it as
`MinzeroBrowser.zip` (the copy that goes on GitHub; `*.exe` is ignored), and copies both to
`Downloads\Jonathan's Developed Softwares\Minzero Browser`.

To test without touching your real profile, set `MINZERO_HOME` to an empty folder before starting it.
`MinzeroBrowser.exe --selftest-import out.txt` reads every Zen profile and writes what it found.

## How it's put together

| File | What it does |
|---|---|
| `src/MainWindow.*.cs` | The window: tabs, spaces, split view, keyboard, sidebar drag and drop |
| `src/Shield.cs` | Ad and tracker blocker (network requests to listed domains refused, third party only) |
| `src/PageScripts.cs` | Scripts put into pages: hidden elements and ad slots, reading mode, picture-in-picture |
| `src/Extensions.cs` | Chrome Web Store download (CRX unpacked) and loading through WebView2's extension support |
| `src/ZenImport.cs` | Zen's `zen-sessions.jsonlz4` (spaces, Essentials, pinned and open tabs) and `places.sqlite` |
| `src/PaletteWindow.cs` | The one field (Ctrl+T, Ctrl+L, Ctrl+K), history and bookmarks panels |
| `src/Updater.cs` | Daily check of GitHub releases, swapped in on next start |
| `src/Motion.cs` | Animation in anime.js's style (easeOutExpo, staggered lists, gliding colours) |
| `Assets/` | Codicons (VS Code's icon font), anime.js, Mozilla Readability, reading-mode CSS |

## Updates

- **Engine:** WebView2 is updated by Windows, like Edge.
- **Minzero Browser:** the app checks `nathanwitty-pixel/MinzeroBrowser` releases once a day (changeable in
  Settings > Updates). To publish one: bump `<Version>` in `MinzeroBrowser.csproj`, run `build.bat`, and make a
  release tagged `v0.1.1` (etc.) with **both** `MinzeroBrowser.zip` and `MinzeroBrowser.zip.sig` attached.
  The app refuses a release whose signature is missing or doesn't match.
- **Release key:** `%USERPROFILE%\.minzero\release-key.pem` signs the zip (ECDSA P-256); the public half is
  built into `src/Crypto.cs`. It is never in the repo. **Back it up** (a password manager or USB stick). To build
  releases on the other PC, copy it to the same place there. If it's lost, make a new one with
  `MinzeroBrowser.exe --make-release-key out.txt`, put the printed key in `Crypto.cs`, and hand-install that build
  once, since older builds won't accept releases signed with the new key.
- **Extensions:** store extensions are re-downloaded weekly and swapped in at the next start.
- **The Mac original:** `update-upstream.bat` pulls the latest into `upstream/` and shows the new commits
  and changelog, so new features can be ported across.

## Security

| | How |
|---|---|
| Pages | Edge engine: sandboxed site processes, security fixes from Windows Update, SmartScreen on |
| HTTPS-only | `http://` is tried as `https://` first; a site without it gets a warning page (`NoHttpsPage`) |
| Encrypted DNS | Windows' own DNS over HTTPS (`src/SecureDns.cs`), switched on from Settings with an admin prompt. The engine ignores DNS switches (tested), so it isn't done in the browser |
| Sync files | AES-256-GCM with a passphrase (PBKDF2-SHA256, 310k rounds); passphrase stored with DPAPI (`src/Crypto.cs`) |
| Updates | ECDSA-signed zips, verified before install |
| Page messages | What a page's message may do depends on the page it really came from: extension installs only from the two stores and always confirmed; hiding only on the page's own site |

Self-tests (set `MINZERO_HOME` to an empty folder first): `--selftest-import`, `--selftest-firefox`,
`--selftest-ext <out> <ids...>`, `--selftest-synccrypto <out>`, `--verify-release <zip> <sig>`.

## Credits

Search by Office Commun (MIT), Codicons by Microsoft (CC BY 4.0), anime.js by Julian Garnier (MIT),
Readability by Mozilla (Apache 2.0).
