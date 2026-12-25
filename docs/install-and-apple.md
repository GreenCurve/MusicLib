# Installation, Distribution & macOS / iOS Compatibility

## 1. How Installation Works on a New Windows Machine

Right now, `src/MusicLib.WinApp/MusicLib.WinApp.csproj` sets:

- `<WindowsPackageType>None</WindowsPackageType>` (unpackaged, no MSIX/Store needed)
- `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>` (WinUI 3 runtime bundled)
- `<SelfContained>false</SelfContained>` (requires the user to install **.NET 9 Desktop Runtime**)

When publishing for other users, pass `-p:SelfContained=true` so they do **not** need .NET installed.

### Folders created automatically on first run

Users do **not** need to pre-create any folders before installing or running MusicLib:

| Purpose | Path | Managed by |
|---|---|---|
| Program files | `%LocalAppData%\Programs\MusicLib\` | Installer (`installer/MusicLib.iss`) |
| Local index, settings, cover cache, crash log | `%LocalAppData%\MusicLib\` | Created automatically by the app (`library.db3`, `settings.json`, `covers\`, `crash.log`) |
| Synced library home (default) | `%UserProfile%\Documents\Music\MusicLib\` | Created automatically by `LibraryHome.EnsureCreated()` (`library\`, `.musiclib\`) |

Upgrading or uninstalling via the installer only replaces/removes `{app}` (`%LocalAppData%\Programs\MusicLib\`) and **preserves** the user's library, favorites, play counts, and tag overrides.

### Why WinUI + LibVLC isn't a single literal `.exe`

`MusicLib.WinApp` loads native LibVLC binaries from `libvlc\win-x64\` next to the executable (`App.xaml.cs`). Because of those native DLLs and plugins, distribute either:

1. **A Windows installer (`.exe`)** — recommended, built with Inno Setup using `installer/MusicLib.iss`.
2. **A portable `.zip`** — unzip anywhere and run `MusicLib.WinApp.exe`.

### Build the `.exe` installer locally (Windows)

Install [Inno Setup 6](https://jrsoftware.org/isinfo.php), then run:

```powershell
dotnet publish src/MusicLib.WinApp/MusicLib.WinApp.csproj `
  -c Release `
  -r win-x64 `
  -p:Platform=x64 `
  -p:SelfContained=true `
  -p:WindowsAppSDKSelfContained=true `
  -o publish/win-x64

& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" `
  /DMyAppVersion=0.1.0 `
  /DSourceDir="$PWD\publish\win-x64" `
  installer\MusicLib.iss
```

Output: `dist\MusicLib-Setup-0.1.0-win-x64.exe`

### Publish `.exe` downloads automatically on GitHub Releases

`.github/workflows/release.yml` is already wired up. To create a release:

```bash
git tag v0.1.0
git push origin v0.1.0
```

GitHub Actions will build and attach:
- `MusicLib-Setup-0.1.0-win-x64.exe` (Windows installer, no admin required, no .NET prerequisite)
- `MusicLib-0.1.0-win-x64-portable.zip` (portable Windows build)
- `MusicLib-Console-0.1.0-osx-arm64.tar.gz` (Apple Silicon Mac CLI)
- `MusicLib-Console-0.1.0-osx-x64.tar.gz` (Intel Mac CLI)

> **SmartScreen note:** An unsigned `.exe` triggers Windows SmartScreen (*"Windows protected your PC"* → *More info* → *Run anyway*). For public distribution without that warning, sign the binary and installer (e.g., via Azure Trusted Signing, a code-signing certificate, or SignPath Foundation for open-source projects).

---

## 2. macOS & iOS Compatibility

### Current status of each project

| Project | Framework | macOS | iOS | Notes |
|---|---|---|---|---|
| `MusicLib.Core` | `net9.0` | Compatible | Compatible | SQLite, TagLibSharp, SHA-256 hashing, scanner, importer, and Syncthing state sync are already cross-platform |
| `MusicLib.Console` | `net9.0` | Compatible | N/A | Builds for `osx-arm64` and `osx-x64` in `.github/workflows/release.yml` |
| `MusicLib.MacApp` | `net10.0-macos` | Added (needs Xcode/Mac compile) | No | Native AppKit UI mirroring `WinApp`/`AndroidApp`, `AVPlayer` playback, and `AVAssetImageGenerator` video covers |
| `MusicLib.WinApp` | `net9.0-windows10.0.19041.0` | No | No | WinUI 3 + `Windows.Media.Editing` + `VideoLAN.LibVLC.Windows` are Windows-only |
| `MusicLib.AndroidApp` | `net9.0-android35.0` | No | No | Android APIs (`MediaMetadataRetriever`, `ManageExternalStorage`) are Android-only |

### Build `MusicLib.MacApp` on a Mac

```bash
dotnet workload install macos
dotnet build src/MusicLib.MacApp/MusicLib.MacApp.csproj -c Release -r osx-arm64
```

(Keep `MusicLib.MacApp` separate from `MusicLib.sln` if you develop on Windows without the macOS workload installed.)

> **Codec note:** `MusicLib.MacApp` uses Apple's native `AVPlayer` (zero extra native binaries, plays `.mp3`, `.flac`, `.m4a`, `.wav`, `.aac`, `.mp4`, `.mov`). If you also need `.ogg`, `.opus`, `.wma`, `.mkv`, `.webm`, or `.avi`, swap `AudioPlayer.cs` to `LibVLCSharp` + `VideoLAN.LibVLC.Mac`.

### What is still needed for iOS (and signed macOS `.dmg`)

1. **Build requirement:** Compiling macOS `.app`/`.dmg` or iOS `.ipa` binaries requires a **Mac with Xcode** (or a `macos-latest` GitHub Actions runner). Distributing an iOS app to devices outside your Mac requires an **Apple Developer account** (for code signing / TestFlight / App Store).
2. **Code signing & notarization:** Unsigned macOS `.app` bundles trigger Gatekeeper warnings on other people's Macs; sign with an Apple Developer ID certificate and notarize via `notarytool` for seamless installs.
3. **iOS UI & storage:** Create a `MusicLib.iOSApp` (`net9.0-ios`) referencing `MusicLib.Core` with the same `AVPlayer` / `AVAssetImageGenerator` pattern. iOS has no all-files permission like Android's `ManageExternalStorage`, so store the library in the app's `Documents/` folder with `UIFileSharingEnabled` and `LSSupportsOpeningDocumentsInPlace` enabled in `Info.plist` (syncable via **iCloud Drive**, **Möbius Sync**, or **Synctrain**).
