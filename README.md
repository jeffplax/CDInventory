# 💿 CD Inventory Manager (Desktop and Mobile Android version)

A cross-platform, local-first inventory and wishlist management system designed specifically for large classical music collections. Built with .NET, Avalonia UI, and SQLite, this project features a dual-application architecture (Windows Desktop & Android Mobile) synchronized via a sidecar database model over OneDrive.

## 🏗️ Architecture

The system relies on a local SQLite database architecture, intentionally bypassing cloud-hosted APIs in favor of user-owned, heavily customizable local files.

* **`inventory.db`**: The master library containing the full schema of albums, tracklists, and metadata.
* **`wishlist.db`**: A lightweight "sidecar" database handling targets and record-store hunting lists.

Because Android strictly sandboxes application data, the phone keeps its own copies of both files for offline access when browsing physical record stores. `inventory.db` is copied down to the phone (read-only there). `wishlist.db` is **merged** both ways: the phone's *Sync with OneDrive* button picks the shared file and merges it row by row (newest change to each Artist + Title wins, and deletes carry over), so targets added or removed on either device are kept.

## 📂 Repository Layout

Both apps live in this repository and share one core library, so the database, wishlist and Discogs rules exist in exactly one place.

| Folder | What it is |
|---|---|
| `src/CDInventory.Core/` | Shared by both apps: data models, the `inventory.db` and `wishlist.db` access, the wishlist merge, the Discogs lookup, Sort Artist and genre handling. No UI code. |
| `src/CDInventory.Desktop/` | The Windows app (builds `AvaloniaCDInventory.exe`). |
| `src/CDInventory.Mobile/` | The phone app's screens and view model. |
| `src/CDInventory.Android/` | The Android wrapper: icon, signing, manifest. See its [README](src/CDInventory.Android/README.md) for installing and building the phone app. |
| `tests/CDInventory.Core.Tests/` | Automated tests for the shared core. |
| `installer/` | The desktop installer script (Inno Setup). |
| `docs/database/` | The database schema and design notes. |

`CDInventory.slnx` opens everything at once. Each app's version number is in `Directory.Build.props`, and every package version is in `Directory.Packages.props`.

## ✨ Features

### Desktop Application (Windows)
* **Master Library Dashboard:** Filter, sort, and search your entire collection instantly.
* **Dynamic DataGrid:** Toggleable columns, inline editing, and row-details views for complete tracklists.
* **Wishlist Management:** Direct database manipulation for adding and removing targets.
* **Python Scanner Integration:** ~~Built-in console and process runner to execute `New_Discogs_v2.9.py`, injecting new CD metadata and Semantic Knowledge Graph data directly into the database.~~ (removed in V2.0. This feature is now integrated within the C# code.)

### Mobile Application (Android)
* **Optimized UI:** Touch-friendly layout built specifically for modern Android devices.
* **Secure Vault Sync:** Integrates with Android's secure `StorageProvider` to pull/push SQLite databases to and from OneDrive.
* **Standalone Wishlist:** Add discoveries while at the record store, saving them to the local Android vault to be pushed back to the master library later.
* **Automated Build Metadata:** Custom MSBuild targets dynamically calculate and inject the exact compilation timestamp into the app's About page.

## 🛠️ Tech Stack
* **Language:** C# 12, XAML, ~~Python 3~~
* **Framework:** .NET 10
* **UI:** Avalonia UI (Desktop) / .NET Android (Mobile)
* **Database:** SQLite (`Microsoft.Data.Sqlite`, shared by both apps through `CDInventory.Core`)
* **Metadata/Scanner:** ~~Python (via `subprocess` execution)~~ C#

## 🚀 Getting Started

### Prerequisites
* [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
* ~~Python 3.x (for the Discogs scanner)~~
* A [Discogs personal access token](https://www.discogs.com/settings/developers), saved in `%APPDATA%\AvaloniaCDInventory\discogs_token.txt` (or set the `DISCOGS_TOKEN` environment variable)
* Android SDK (if compiling the mobile application)

### Installing the Desktop App
1. Open the repo's **Releases** page and download `CDInventory-Setup-<version>.exe` from the latest release.
2. Run it. Windows SmartScreen may say *"Windows protected your PC"* because the installer isn't code-signed; click **More info → Run anyway**.
3. Choose **Install for me only** (no admin rights; installs to `AppData\Local\Programs\CD Inventory`) or **Install for all users** (`Program Files`).
4. Leave **Create a desktop shortcut** ticked if you want one. A Start menu entry is always added.

**Upgrading:** run the newer installer. It replaces the old version in place, offering to close the app first if it's open.

**Uninstalling:** *Settings → Apps → Installed apps → CD Inventory → Uninstall*. Your inventory database and Discogs token (`%APPDATA%\AvaloniaCDInventory`) are not touched.

Every build on GitHub Actions also has the installer and a portable (no-install) copy under **Artifacts** on the run's page, so you can try a pull request before merging it.

### Releasing a New Version
Each app is released on its own, with its own tag.
1. Set `<DesktopVersion>` (or `<AndroidVersion>`) in `Directory.Build.props`, e.g. `2.3.0`, and merge that change to `main`.
2. Tag that commit `desktop-v2.3.0` (or `android-v1.6.0`) and push the tag. In VS Code: *Source Control → … → Tags → Create Tag*, then *Push*. On the command line:
   ```powershell
   git tag desktop-v2.3.0
   git push origin desktop-v2.3.0
   ```
3. GitHub Actions builds the installer (or the signed APK) and publishes it as a Release. The build stops if the tag doesn't match the version in `Directory.Build.props`.

Releases before the two apps shared this repository used plain `vX.Y.Z` tags.

### Building from Source
Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).
```powershell
git clone https://github.com/jeffplax/CDInventory.git
cd CDInventory
dotnet run --project src\CDInventory.Desktop
```

To build the installer locally, also install [Inno Setup 6](https://jrsoftware.org/isinfo.php), then, from the repository's top folder:
```powershell
dotnet publish src\CDInventory.Desktop\CDInventory.Desktop.csproj -c Release -r win-x64 --self-contained true -o publish
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" /DAppVersion=2.3.0 installer\CDInventory.iss
```
The installer is written to `installer\Output\`.

The desktop icon's source art is `src/CDInventory.Desktop/Assets/AppIcon.svg` (48 px and up) and `AppIcon-small.svg` (16–32 px), compiled into `AppIcon.ico`.

### Running the Tests
```powershell
dotnet test tests\CDInventory.Core.Tests
```
GitHub Actions runs them on every pull request that touches the shared core.
