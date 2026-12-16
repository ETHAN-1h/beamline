# Beamline

Lighting control for Windows and macOS. Beamline runs conventional and moving fixtures **and** addressable LED matrices, and outputs Art-Net, sACN (E1.31) or DDP.

## Download and run

Go to **Releases** (right side of the repo page) and pick the download for your computer from the latest version.

### Windows
1. Download `Beamline.exe`, put it in its own folder and run it. Nothing else to install: it uses the .NET Framework that comes with Windows 10/11.
2. *Optional, for video files and cameras:* install FFmpeg once:
   ```powershell
   winget install Gyan.FFmpeg
   ```

Beamline saves your last session as `Beamline.show.xml` and custom fixture types as `fixtures.xml` next to the exe.

### macOS (beta)
1. Download `Beamline-…-macOS-AppleSilicon.zip` (M1 or newer) or `…-macOS-Intel.zip`, unzip it and drag **Beamline** into Applications. Needs macOS 12 or later.
2. The app isn't notarized yet, so macOS blocks it the first time. On macOS 15 or later, open it once, then go to **System Settings › Privacy & Security** and click **Open Anyway**. On older versions, right-click Beamline → **Open** → **Open**.
3. *Optional, for video files, cameras and screen capture:* install FFmpeg with [Homebrew](https://brew.sh): `brew install ffmpeg`. To capture the screen, add a Camera layer and pick "Capture screen 0".

On a Mac, Beamline keeps its files in `~/Library/Application Support/Beamline`. Importing ONYX shows and the fixture type editor are Windows-only for now. Shows made on Windows open on the Mac, and the other way round.

Use **Save as…** to keep `.beamline` show files. Shows from LumaGrid (`LumaGrid.show.xml`, `.lgshow`) still open.

## Quick start

- **Setup** tab: pick Art-Net or sACN and the IP of your node (255.255.255.255 = broadcast). Set your LED matrix size and wiring, or untick *Send the LED matrix* if you only run fixtures.
- **Patch** tab: *Add fixtures…*, or (Windows) *Import Onyx / MA3 patch…* from a CSV/XML export.
- **Program** tab: click fixture tiles to select them, then set Intensity / Color / Position / Beam or add FX.
- **Layers** tab: video, effects, screen capture and text on the LED matrix.
- **Cues** tab: *Record new* stores the programmer + matrix as a cue; **Space** = GO.

Shortcuts: Space = GO, Ctrl+B (⌘B on Mac) = blackout, Ctrl+S (⌘S) = save.

## Building from source

- **Windows app:** run `build.ps1`. It compiles with the C# compiler built into Windows (`csc.exe`, .NET Framework 4.x). No Visual Studio needed.
- **Cross-platform app (macOS):** `desktop/` is a .NET 8 + Avalonia project that shares the engine files (`Model.cs`, `Output.cs`, `Sources.cs`, `Engine.cs`, `Fixtures.cs`, `ShowIO.cs`, `Platform.cs`) with the Windows app. `dotnet run --project desktop` runs it on any OS. On a Mac, `desktop/package-mac.sh <version>` builds the signed-for-local-use `.app` zips. The *macOS build* GitHub workflow does this on every `v*` tag and attaches the zips to the release.

Bump `Version.cs` and add a `CHANGELOG.md` entry for each release.
