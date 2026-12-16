# Changelog

Versions follow MAJOR.MINOR.PATCH. The version is set in `Version.cs` and shown in the title bar.

## 0.4.0 beta — 2026-12-16
- **Beamline runs on macOS.** New downloads for Apple Silicon and Intel Macs (macOS 12 or later). It's the same engine as the Windows version with the same console look: fixture tiles, LED matrix preview, Program (colour wheel, sliders, position pad, FX, groups, presets), Layers, Cues, Patch and Setup. Shows open on both systems.
- On a Mac, files are kept in `~/Library/Application Support/Beamline`. Cameras use AVFoundation; screen capture works as a camera layer by picking "Capture screen 0" (needs FFmpeg, `brew install ffmpeg`, and Screen Recording permission).
- The Mac app isn't notarized yet, so macOS blocks it the first time. On macOS 15 or later, open it once, then go to System Settings › Privacy & Security and click **Open Anyway**. On older versions, right-click Beamline → Open → Open.
- Not on the Mac yet: importing ONYX shows and patches, and the fixture type editor. Shows built on Windows bring their fixture types with them.
- Windows: nothing changes. `Beamline.exe` works as before.

## 0.3.1 beta — 2026-12-16
- **LumaGrid is now Beamline.** The app, window title, exe (`Beamline.exe`) and autosave file (`Beamline.show.xml`) use the new name.
- Upgrading: put `Beamline.exe` next to your old files. If there's no `Beamline.show.xml` yet, Beamline opens your last `LumaGrid.show.xml`. Your `fixtures.xml` works as before, and old `.lgshow` shows still open. New shows save as `.beamline`.
- First public beta: the repository is now public. Expect rough edges and report anything odd.

## 0.3.0 — 2026-12-15
- **Import ONYX show** (Patch tab → Import ONYX show…): reads `.OnyxShow` files directly, including fixture types with their real channel layouts (custom profiles too), patch, groups with their numbers and colours, stage-plan positions, and cue lists with values and fade times. Needs SQL Server LocalDB, which ONYX installs. ONYX FX and presets aren't imported yet.
- **Console-style look**: black/red theme; colour wheel with brightness bar; family icon bar; tool row (Last, Next, HighLight, Locate, Odd, Even, Deselect, Select All, Clear); numbered group grid with colour strips (tap an empty box to record a group, right-click to rename, recolour or delete).
- Fixture view lays fixtures out on the stage plan imported from ONYX (right-click to switch to a grid); hover shows name and patch.
- Cue lists: imported lists are kept as blocks in the cue list and tracking restarts at each list. Cues with no LED-matrix data leave the matrix alone.
- Fine channels can sit anywhere in a fixture ("Fine of" in the fixture type editor), e.g. Pan, Tilt, Pan fine, Tilt fine.
- New colour attributes: Lime, Cool white, Warm white.

## 0.2.1 — 2026-12-15
- Import now reads ONYX "Export Patch" files (`<Show>.Fixture.ONYX.xml`): fixture number, name, manufacturer, model, mode, channel count and universe/address. Virtual ONYX items (zones, processors) are skipped.
- Better type matching for small RGBW fixtures (wall washers, 4-channel strips).

## 0.2.0 — 2026-12-15
- **Fixtures**: built-in generic library (dimmers, RGB/RGBW/RGBAW+UV pars, moving head spot/wash/beam, LED bars, strobes, blinders, haze) and a custom fixture-type editor (attributes, 16-bit channels, defaults, named ranges).
- **Patch**: add / edit / delete fixtures by Universe.Address, conflict checking, Invert pan/tilt, "Add demo rig".
- **Import patch lists** from Onyx, grandMA3 / MA2 and other consoles (CSV, TSV, text or XML) with automatic fixture-type matching and placeholders for unknown fixtures.
- **Programmer**: fixture tiles with live color/intensity/position, click/Ctrl/Shift/box selection, groups, parameter families (Intensity, Color, Position, Beam), color picker, pan/tilt pad with fan, named ranges (color wheel, gobo, shutter), Highlight, Locate, Clear.
- **Presets** per family and **FX** (dimmer sine/chase/random, rainbow, circle, pan/tilt sweeps) with speed, size and spread.
- **Cues** now store fixture values (tracking) and FX along with the LED matrix layers; Release button.
- **Pixel-mapping fixtures**: RGB fixtures can take their color from a pixel of the matrix (video onto fixtures).
- Fixtures and matrix share one DMX output (Art-Net or sACN); the matrix can still go out by DDP.

## 0.1.0 — 2026-12-15
- LED matrix pixel mapper: 4 layers (effects, video, camera, screen capture, images/GIFs, text), blend modes, cue list with crossfades, Art-Net / sACN / DDP output, wiring patch with panels and test patterns.
