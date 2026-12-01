# ArtVault

ArtVault is a local Windows app for organizing artwork. Browse by game, character, folder or tag. Your collection stays on your computer.

## Install

Download `ArtVault-Setup-1.1.5.exe` from [Releases](https://github.com/Lightko/ArtVault-Public/releases/latest). ArtVault runs on Windows 10/11 x64 and requires the Microsoft Edge WebView2 Runtime. To upgrade an existing installation, run Setup in place. The installer keeps your collection and settings.

## Features

- Import images and folders, or paste an image with Ctrl+V. Copy artwork from the viewer.
- Search by title and tags, mark favorites, and keep separate Classic, 16+ and 18+ profiles.
- Recover deleted artwork from Trash and retry permanent removal when a file is in use.
- Browse large collections in a masonry gallery. Pick an accent color under Settings.
- Export and import local collection packages.

The app checks for new stable releases through the public GitHub API. It reads release metadata and lets you start an update manually.

## Build from source

Use the .NET 10 SDK on Windows.

```powershell
dotnet build ArtVault.sln -c Release
dotnet test ArtVault.sln -c Release --filter 'Category!=DesktopSmoke'
powershell -File tools\PublishRelease.ps1
```

Run `Start-ArtVault.cmd` to open the packaged build. To build the installer, compile `packaging/ArtVault.iss` with Inno Setup 6.

See the [1.1.5 changelog](docs/CHANGELOG_1.1.5.md) and the [database schema](docs/DATABASE_SCHEMA.md). Bundled fonts have their own notices under [fonts](src/ArtVault.WebUi/Classic/fonts).
