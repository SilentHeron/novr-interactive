# 0.4.8.36 — smoother VR frame times and a big round of polish

This update focuses on getting free performance back in the cockpit and smoothing out a bunch of rough edges across VR startup, HUD markers, flight controls, and layout editing.

Also: the download is back to being named `NOVR-Interactive-0.4.8.36.zip` instead of `NOVR-steam-frame-...`. Nothing about headset support changed — the same ZIP still works across Quest, Steam Frame, Index, and other OpenXR headsets on both Windows and Linux/Proton, and the old name kept making people wonder if it was only for one headset.

## Better VR performance out of the box

- **Shared eye shadows (on by default).** Instead of drawing the sun's shadow map twice every frame (once per eye), NOVR now renders it once and reuses it for the second eye. If shadows ever flicker or look off in one eye on your setup, you can switch it off under **View → VR performance → Share eye shadows**.
- **Half-rate cockpit screens (on by default).** The cockpit's tactical map screen and target camera used to both render every single VR frame on top of the stereo view. They now take turns on alternating frames, cutting their camera work roughly in half while keeping HUD symbology at full frame rate. If either display feels choppy to you, toggle **View → VR performance → Half-rate screens** off.
- **Lighter per-frame cockpit work.** Trimmed down redundant per-frame math and memory churn in target-cue scanning, HUD styling, hand/stick UI depth checks, seat-clearance cutouts, and cockpit screen filtering (which now uses a lighter 32-bit HDR buffer when supported).

## HUD, map, and targeting fixes

- **Working VR camera zoom + optional controller bind.** Cockpit zoom in VR wasn't doing anything because OpenXR ignores flat-screen FOV changes. Both the game's built-in **Zoom View** and **Zoom on Boresight** settings now magnify the stereo view (cockpit, outside world, and HUD markers together, without breaking stereo alignment on canted headsets like Steam Frame/Index), and you can also bind **Zoom view** to any VR controller button under **View → Controller bindings → Menu, map & view** (left unassigned by default so it doesn't crowd your current layout).
- **Cleaner markers when looking around.** Fixed cases where HUD and off-screen indicators could ghost or pop in when targets were behind you, and kept marker text crisp when scaling HUD symbols.
- **Full-screen map and wrist menu polish.** Smoother map panning/zooming, better handling when closing or switching views, and cleaner wrist-menu updates.
- **Eye-tracked foveation stability (Windows/NVIDIA).** Improved fallback handling if one eye momentarily loses gaze tracking, and cleaned up shutdown/re-enable transitions so toggling settings doesn't trip up the render pass.

## Controls, hands, and aircraft layouts

- **Steadier hands, sleeves, and layout slots.** Fixed sleeve and glove quirks when hopping between cockpit, outside view, and spectator cameras, and kept per-aircraft layout slots from stepping on each other.
- **Bindings and VTOL/throttle tweaks.** Countermeasure cycling on Touch/VTOL-style layouts behaves more predictably, and axis deadzones/smoothing handle edge cases more cleanly when grabbing or letting go of virtual controls.

## Startup, flat mode, and installer

- **Better mod-manager / upgrade compatibility & clearer VR startup errors.** Moved controller profiles and eye gaze out of `Unity.XR.OpenXR.dll` so leftover files from standard NOVR or UUVR won't crash startup, made `NOVR.dll` able to bootstrap its own OpenXR runtime files when extracted into a mod-manager folder (and kept `NOVR.Patcher` inactive if the plugin is disabled in NOMM), and updated the startup notice to tell you whether an issue is missing patcher files, a non-D3D11 renderer, or SteamVR/OpenXR not being active yet.
- **Reliable VR / flat restarts.** Tightened up the **Restart without VR** / **Restart in VR** handoff and OpenXR shutdown so exiting or switching modes doesn't hang or lose launch flags.
- **Safer package checks in the installer.** Updated the installer for the `NOVR-Interactive-<version>.zip` package name (while keeping support for older release names) and tightened archive validation before swapping files.

---

One package for Windows and Linux/Proton (`NOVR-Interactive-0.4.8.36.zip`). Your saved aircraft layouts, controller bindings, and config settings carry over as usual.
