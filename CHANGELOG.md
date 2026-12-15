# Changelog

Versions follow MAJOR.MINOR.PATCH. The version is set in `Version.cs` and shown in the title bar.

## 0.2.1 — 2026-12-15
- Import now reads ONYX "Export Patch" files (`<Show>.Fixture.ONYX.xml`): fixture number, name, manufacturer, model, mode, channel count and universe/address. Virtual ONYX items (zones, processors) are skipped.
- Better type matching for small RGBW fixtures (wall washers, 4-channel strips).

## 0.2.0 — 2026-12-15 — ⛔ UNSUPPORTED (ONYX import broken; use 0.2.1+)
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
