# Beamline

Windows lighting control for conventional/moving fixtures **and** addressable LED matrices, outputting Art-Net, sACN (E1.31) or DDP.

## Download and run

1. Go to **Releases** (right side of the repo page) and download `Beamline.exe` from the latest version.
2. Put it in its own folder and run it. Nothing else to install: it uses the .NET Framework that comes with Windows 10/11.
3. *Optional, for video files and cameras:* install FFmpeg once:
   ```powershell
   winget install Gyan.FFmpeg
   ```

Beamline saves your last session as `Beamline.show.xml` and custom fixture types as `fixtures.xml` next to the exe. Use **Save as…** to keep `.beamline` show files. Shows from LumaGrid (`LumaGrid.show.xml`, `.lgshow`) still open.

## Quick start

- **Setup** tab: pick Art-Net or sACN and the IP of your node (255.255.255.255 = broadcast). Set your LED matrix size and wiring, or untick *Send the LED matrix* if you only run fixtures.
- **Patch** tab: *Add fixtures…*, or *Import Onyx / MA3 patch…* from a CSV/XML export.
- **Program** tab: click fixture tiles to select them, then set Intensity / Color / Position / Beam or add FX.
- **Layers** tab: video, effects, screen capture and text on the LED matrix.
- **Cues** tab: *Record new* stores the programmer + matrix as a cue; **Space** = GO.

Shortcuts: Space = GO, Ctrl+B = blackout, Ctrl+S = save.

## Building from source

Run `build.ps1`. It compiles with the C# compiler built into Windows (`csc.exe`, .NET Framework 4.x). No Visual Studio needed. Bump `Version.cs` and add a `CHANGELOG.md` entry for each release.
