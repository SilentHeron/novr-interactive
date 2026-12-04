# Mod Compatibility Guide

NOVR Interactive (`0.4.8.38+`) is designed to coexist cleanly with the [Nuclear Option](https://store.steampowered.com/app/2168680/Nuclear_Option/) modding ecosystem managed through **NOMM** (Nuclear Option Mod Manager).

## Overview & How Compatibility Was Tested

Compatibility was audited and tested against **63 popular mods** (69 distinct NOMM packages including aircraft companion plugins and competing VR packages) from the NOMNOM / NOMM catalog—covering **100% of the Top 35+ most-downloaded mods** plus **25+ targeted HUD, MFD, RWR, map, flight-control, camera, and optimization plugins**:

- **Static Bytecode & Harmony Inspection:** Every plugin assembly was inspected via `Mono.Cecil` and C# source cross-checks against NOVR's camera rig, OpenXR multipass renderer, `WorldSpace` HUD/map projection, `ControllerUiPointer` raycaster, and virtual HOTAS input pipeline.
- **Live OpenXR + Proton Verification:** Mods were booted and flown together in live OpenXR / SteamVR sessions (`3036×3036` eye buffers on Proton Experimental `11.0` + Windows x64 BepInEx 5) across Nuclear Option `0.34.6`—verifying **45 registered vanilla and modded aircraft/vehicles**, **945 weapon mounts**, custom `.nomapz` terrains, and airborne cockpit combat with zero NOVR exceptions.

### Architecture Notes for Players & Mod Authors

1. **Blueprinter Aircraft, Helicopters, Weapons, Ships & Custom Maps**
   - **Work out of the box:** `.nobp` content packs load cleanly into `Encyclopedia` with no extra VR configuration.
   - **Automatic Fixed-Wing vs. Helicopter Controls:** NOVR inspects each airframe's `ControlsFilter` at spawn. Aircraft using `HeloControlsFilter` (such as the **AH-31 Kukri** and **RAH-72 Knockout**) automatically receive a virtual **collective lever** alongside the cyclic stick, while fixed-wing jets, props, drones, and playable vessels receive the virtual **FS-20 flight stick** and throttle.
   - **Per-Aircraft Layouts & Seat Head Clearance:** Every modded airframe receives its own unique `AircraftLayoutIdentity` key with **three independent saved widget/handle layout slots** (**View → Edit layout**). `SeatClearance` dynamically clips cockpit headrests within a configurable radius around your head—including aircraft-prefixed seat meshes such as `PB22_EjectionSeat` and `MiG29_ck_seat` (`0.4.8.38+`)—while safely skipping seatless drones and ground vehicles.
   - **Mission Launch Preload Gating (`0.4.8.38+`):** `BlueprinterContentReadiness` supports contract-verified `Blueprinter` `2.0.x` and `2.1.x` builds (including NOMM's `2.1.2`), holding **START MISSION** on the native VR mission panel until `.nobp` bundle conversion and offline `GameWorld` preloading finish.

2. **In-Game `Canvas` HUD, RWR, Map & Cockpit MFD Mods**
   - **Supported in VR (`0.4.8.38+`):** Mods that build UI with Unity `Canvas` / `TextMeshProUGUI` under `FlightHud`, `CombatHUD`, `DynamicMap`, `TMP_Dropdown`, or cockpit MFDs work inside the headset:
     - **Automatic `Layer.VrUi` Promotion:** `UIRenderedCanvasBehavior` and `TMPDropdownVrLayerPatch` periodically promote dynamically injected `Default` (`0`), `UI` (`5`), and `HUD` (`9`) child objects onto `Layer.VrUi` (`30`) so `VrCockpitHudCamera` renders them in stereo, and nested `WorldSpace` sub-canvases remain clickable with the VR laser pointer.
     - **3D HUD Projection, Z-Roll & WorldSpace Lock:** NOVR locks `FlightHud` in `WorldSpace` (1000 m projection sphere) so mods cannot accidentally flip it to flat `ScreenSpaceOverlay`, preserves custom `HUDUnitMarker` Z-roll rotations (`NO_Tactitools`) alongside head-tracked billboarding, billboards mod-added marker labels (`VanillaIconsPLUS`), honors `ThemeManager` boresight colors (`LockToneShootPing`), and keeps a `TopRightPanel` placeholder under `HMDCenter` for `HeadMountedDisplay`-anchored RWR mods (`NOX`).
     - **Sharp Cockpit MFD `RenderTexture`s:** Mods drawing onto `TacScreen` or `TargetScreenUI` (or offscreen cameras with `stereoTargetEye = StereoTargetEyeMask.None`) compose directly with NOVR's mipmapped anisotropic screen filter and half-rate display cadence without hitting HMD FOV locks.
     - **Full-Refresh Frame Pacing & Optimization Bridges:** While OpenXR is active, NOVR enforces `Application.targetFrameRate = -1` and `QualitySettings.vSyncCount = 0` so flat FPS caps (`NOFrameLimiter`) never starve 72–144 Hz headsets, and bridges `Apul.NO_Optimisation`'s throttled marker passes to 3D `VrHudProjection`.
   - **Tips for Mod Authors:** Prefer Unity `Canvas` widgets parented under `FlightHud`, `DynamicMap.mapImage`, or cockpit `TacScreen` rather than `OnGUI` or standalone `ScreenSpaceOverlay` canvases. Avoid writing `Camera.main.WorldToScreenPoint` pixel coordinates (`z = 0`) directly to `FlightHud` transforms when `XRSettings.enabled` is true, and check `XRSettings.enabled` before overriding `CameraCockpitState` local rotation or `Camera.main.fieldOfView`.

3. **Desktop `OnGUI` (`IMGUI`) & `ScreenSpaceOverlay` Windows**
   - **Desktop Mirror Only:** Unity's legacy immediate-mode `OnGUI` (`IMGUI`) and camera-less `RenderMode.ScreenSpaceOverlay` root canvases draw exclusively on the 2D desktop mirror window and **cannot render inside an OpenXR headset**.
   - **Isolated Desktop Cursor State (`0.4.8.38+`):** Opening desktop `OnGUI` tools such as **F1** (`BepInEx.ConfigurationManager`) or **F12** (`RuntimeUnityEditor`) sets `UnityEngine.Cursor.visible = true` on the desktop without setting Nuclear Option `CursorManager` flags. NOVR gates VR flight-button suppression and in-cockpit VR laser activation on `CursorManager.GetFlags()` (plus `controlMapper.isOpen`), so leaving an `OnGUI` window open on your monitor never blocks VR triggers/buttons or spawns an orphan laser in mid-air.
   - **3D VR Gun Sight Protection (`0.4.8.38+`):** When an `OnGUI`-only sight mod (`FunnelGunSightMod`) is installed, NOVR prevents it from hiding native `HUDBoresightState` graphics while XR is active so VR pilots retain their stock 3D gun pipper, lead line, and target box.

---

## Status Legend

- **`Compatible`** — Works in VR out of the box (including via built-in `0.4.8.38+` compatibility bridges) with no VR-blocking caveats.
- **`Compatible (with VR notes)`** — Core gameplay and VR features work, with specific VR configuration tips or desktop-mirror-only secondary windows (such as `OnGUI` config panels, fullscreen 2D overlays, or mouse-only map clicks).
- **`Desktop-Only / Incompatible in VR`** — Primary visual/control feature renders only on the 2D desktop mirror, overrides core flight/vehicle loops in ways unsuited to VR headsets, or is a competing VR runtime that must not be installed alongside NOVR Interactive.

---

## Compatibility Tables by Category

### 1. Core Frameworks, Utilities & Custom Maps

| Mod ID & Name | Tested Version | Status | VR Notes & Recommendations |
| --- | --- | --- | --- |
| `BepInEx.ConfigurationManager`<br>*(BepInEx Configuration Manager)* | `18.4.1` | `Compatible (with VR notes)` | **F1** config window uses `OnGUI` and renders on the 2D desktop mirror only. In `0.4.8.38+`, opening **F1** on the desktop never blocks VR flight buttons or activates an orphan VR laser. |
| `RuntimeUnityEditor`<br>*(Runtime Unity Editor)* | `6.3.2.2` | `Compatible (with VR notes)` | **F12** inspector/REPL windows render via `OnGUI` on the desktop mirror only (`MouseInspect` raycasts via `NOVR Main Camera`). `0.4.8.38+` isolates `CursorUnlocker` so VR flight controls stay active while open. |
| `com.nikkorap.blueprinter`<br>*(Blueprinter)* | `2.1.2` | `Compatible` | Full support for `.nobp` aircraft, helicopters, weapons, vehicles, and ships. `0.4.8.38+` supports `Blueprinter` `2.0.x` and `2.1.x` (`2.1.2`) preload gating so **START MISSION** waits until asset conversion finishes. |
| `NOCustomMaps` + `NOCustomMaps.SwissAlps`<br>*(Custom Maps + Swiss Alps)* | `1.4.2` + `0.4.1` | `Compatible (with VR notes)` | `.nomapz` terrains load cleanly into `MapLoader` and Mission Editor (`MapPicker` inherits `Layer.VrUi`), with full 200 km maximized VR map zoom (`0.377×`). Map packs without bundled SP `.json` missions launch via Mission Editor or custom missions (listed under **ALL TAGS**; minimized cockpit map zoom floor is `1.0×`). |
| `NOFrameLimiter`<br>*(NOFrameLimiter)* | `0.0.2` | `Compatible (with VR notes)` | Safe to leave installed for flat sessions. In `0.4.8.38+`, NOVR overrides `Application.targetFrameRate` (`-1`) and `vSyncCount` (`0`) while OpenXR is active so the 60 FPS cap never starves 72–144 Hz headsets. |
| `Apul.NO_Optimisation`<br>*(NO Optimisation)* | `0.34.2.3` | `Compatible` | Detector, missile, datalink, visual-bullet, presentation, and 3D dynamic-map culling optimizations all work. `0.4.8.38+` bridges `FastReproject` and `FastUpdateObjectiveOverlay` to 3D `VrHudProjection` to eliminate 2D marker flicker. |

---

### 2. Popular Aircraft, Helicopters, Weapons & Naval Packs

All 23 content and aircraft-companion packages below were live-tested simultaneously in OpenXR (`45` registered aircraft/vehicles, `130` missiles, `945` weapon mounts, `73` missions, `0` NOVR errors):

| Mod ID & Name | Tested Version | Status | VR Notes & Recommendations |
| --- | --- | --- | --- |
| `aryx.mc260` *(MC-260 Chimera)* | `1.2.4` | `Compatible` | Virtual FS-20 stick/throttle, cockpit displays, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `aryx.f16m` + `F16VaporTuner` *(F-16M + Vapor Tuner)* | `1.2.5` + `1.1.10` | `Compatible` | Virtual HOTAS, cockpit MFDs, seat cutout, and `F16VaporTuner` world-space stereo vapor particles all work cleanly. |
| `aryx.fs41` *(FS-41 Eclipse)* | `1.2.0` | `Compatible` | Virtual FS-20 stick/throttle, cockpit displays, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `aryx.rah72` + `KnockPush` *(RAH-72 Knockout + Pushout)* | `1.1.2` + `1.9.59` | `Compatible` | Detected as `HeloControlsFilter` (native VR collective lever + cyclic). `KnockPush` MFD power gauges, stereo rotor blur, head-gaze chin-gun gimbal clamp, swapped `HUDExtras` (`0.4.8.38+`), and thumbstick pusher-prop axis (Flight Assist off for manual hold) all work. |
| `aryx.f99` *(F-99 Shrike)* | `1.1.4` | `Compatible` | Virtual FS-20 stick/throttle, cockpit displays, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `aryx.weaponpack` *(Aryx Weaponry Pack)* | `1.1.2` | `Compatible` | Custom ordnance mounts, hardpoint selection, HUD weapon readouts, and 3D VR targeting cues work out of the box. |
| `bote` *(Boscali Ocean Training Exercise)* | `1.5.5` | `Compatible` | Playable naval ships (`FleetKarrier`, `AssaultKarrier`, `Destroyer1_Player`, `Frikate1`, `Korvette1`, etc.) work with virtual stick/throttle helm controls, unique layout slots, and bridge seat clearance. |
| `aryx.mig15` *(MiG-15)* | `1.14` | `Compatible` | Virtual FS-20 stick/throttle, cockpit instruments, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `blueprinter.kestrel` *(FQ-106 Kestrel)* | `2.4.0` | `Compatible` | Drone camera viewpoint, virtual stick/throttle controls, and per-airframe widget layout slots work (`SeatClearance` safely no-ops on `virtualPilot`). |
| `kar` *(KAR)* | `1.1.2` | `Compatible` | Driveable ground vehicles (`kar_UGV1`–`kar_truk`) load with unique per-vehicle layout keys and virtual stick/throttle controls (`SeatClearance` safely no-ops on `Driver`). |
| `aryx.navex` *(Aryx Naval Expansion / NAVEX)* | `1.0.4` | `Compatible` | Custom naval vessels, map icons, radar/RWR contacts, and 3D VR target markers work out of the box. |
| `aryx.f22e` + `Aryx_F22E_StrikeRaptor.FCS` *(F-22E + FCS)* | `1.0.5` + `5.6.2` | `Compatible` | Virtual stick, throttle, yaw, and brake inputs feed cleanly upstream into Strike Raptor fly-by-wire `ControlsFilter` laws and thrust vectoring; seat cutout verified. |
| `aryx.oa27` *(OA-27 Cavalier)* | `1.0.3` | `Compatible` | Turboprop virtual stick/throttle, cockpit displays, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `blueprinter.ternion` *(FS-3 Ternion)* | `1.0.1` | `Compatible` | Virtual FS-20 stick/throttle, cockpit MFDs, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `MiG29Fulcrum` *(MiG-29 Fulcrum)* | `0.9.5` | `Compatible` | Virtual FS-20 stick/throttle, cockpit displays, per-aircraft layout slots, and `MiG29_ck_seat` head-clearance cutout (`0.4.8.38+`) verified. |
| `blacknight2u.f117a.nighthawk` *(F-117A Nighthawk)* | `0.6.4` | `Compatible` | Virtual FS-20 stick/throttle, stealth bay/cockpit displays, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `1509_PalaFighter1` *(KR-33 Agni)* | `1.0.2` | `Compatible` | Virtual FS-20 stick/throttle, cockpit MFDs, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `MultiMissile` *(MultiMissile)* | `1.5.0` | `Compatible` | VLS booster, optical cruise-missile seeker, and multi-mount hardpoint logic work with zero VR HUD or input conflicts. |
| `dani.AH31Kukri` *(AH-31 Kukri)* | `1.1.1` | `Compatible` | Detected as `HeloControlsFilter` (native VR collective lever + cyclic), head-tracked chin turret aiming, per-aircraft layout slots, and seat cutout verified. |
| `AGR31Tenpin` *(AGR-31 Tenpin)* | `1.4.0` | `Compatible` | Virtual FS-20 stick/throttle, attack HUD symbology, per-aircraft layout slots, and seat head-clearance cutout verified. |
| `PB22Trident` *(PB-22 Trident)* | `1.2.2` | `Compatible` | Virtual FS-20 stick/throttle, cockpit displays, per-aircraft layout slots, and `PB22_EjectionSeat` head-clearance cutout (`0.4.8.38+`) verified. |
| `MeridianWorks` *(Meridian Works)* | `1.3.0` | `Compatible` | Custom ordnance and equipment integrate cleanly with VR weapon cycling, loadout menus, and 3D HUD targeting. |
| `1509PhoenixShipPack` *(Phoenix's ShipPack)* | `0.2.1` | `Compatible` | Custom naval units, map icons, radar/RWR contacts, and 3D VR target markers work out of the box. |

---

### 3. HUD, MFD, RWR, Map & Audio/Telemetry Mods

| Mod ID & Name | Tested Version | Status | VR Notes & Recommendations |
| --- | --- | --- | --- |
| `NuclearOptionVWS`<br>*(Nuclear Option Voice Warning System)* | `1.3.5` | `Compatible` | Betty/Rita/Xiao906 voice warning packs auto-download and play cleanly; clock/elevation threat callouts remain referenced to the aircraft nose regardless of VR head pose. |
| `NO_Tactitools`<br>*(NO TactiTools)* | `0.7.2` *(pre-release)* | `Compatible (with VR notes)` | **Use pre-release `0.7.2+` on NO `0.34+`** (NOMM's older stable `0.6.0.1` targets `0.32` and fails to patch Rewired). Cockpit MFD widgets, `ILSIndicator`, `SlipIndicator`, `BankIndicator`, and `UnitDistance` marker roll all work in VR (`0.4.8.38+`). Disable `ArtificialHorizon` if misaligned (uses flat 2D screen projection). |
| `NOX`<br>*(Nuclear Option eXtensions)* | `0.3.7` | `Compatible (with VR notes)` | `0.4.8.38+` resolves the `TopRightPanel` error and promotes RWR HUD, squad markers, and respawn timers onto `Layer.VrUi`. Custom `HUDMarker` vertical name offsets use world `+Y` (tilting slightly in steep banks); the Steam lobby friends drawer and `ScopeDisplay` attach to flat menus only. |
| `FrontlineMap`<br>*(Frontline Map)* | `1.4.0` | `Compatible` | Dynamic territory frontline overlay renders cleanly on both the 3D tilted `CockpitMapWidget` and the maximized VR map (`0.4.8.38+`). |
| `WSOYappinator`<br>*(WSO Yappinator)* | `2.1.1` | `Compatible (with VR notes)` | Audio callouts compose cleanly with NOVR's 3D HUD patches. Note: `v2.1.1` (`NO 0.32`) currently logs an upstream `MissingMethodException` on `Aircraft.add_OnRearm` in Nuclear Option `0.34+` unrelated to VR. |
| `FunnelGunSightMod`<br>*(Funnel Gun Sight)* | `1.3.0` | `Desktop-Only / Incompatible in VR` | Draws its gun funnel via `OnGUI` `GL` immediate mode on the 2D desktop mirror only (invisible in VR). Safe to keep installed in `0.4.8.38+`: NOVR automatically retains the stock 3D VR gun pipper and target box while XR is active. |
| `KaceyTronic-RWR`<br>*(KaceyTronic-RWR)* | `1.5.0` | `Compatible (with VR notes)` | Custom RWR scope, warning panel, compact billboard, and audio render on the VR HUD (`0.4.8.38+`). **Keep `HideMinimap = false`** (enabling it also blanks NOVR's 3D `CockpitMapWidget`); tune `ScopePositionX`/`Y` if the default bottom-left anchor sits wide in VR. |
| `MissileCamera`<br>*(Missile Camera)* | `2.1.2` | `Compatible (with VR notes)` | Cockpit MFD (`TacScreen` / `TargetScreenUI`) and PiP missile cameras work cleanly in VR (`0.4.8.38+` unlocks offscreen `StereoTargetEyeMask.None` FOV and keeps `FlightHud` in `WorldSpace`). **Avoid Fullscreen overlay mode in VR** (uses `ScreenSpaceOverlay` on the desktop mirror and blocks flight inputs until exited). |
| `NOXMFD`<br>*(Nuclear Option eXternal MFD)* | `0.86.0` | `Compatible (with VR notes)` | External web/tablet MFD (`:5005`), HOTAS binds, head-tracked TGP snap, and internal cockpit MFD pages (`TacScreen` HSD/RWR/TGP) work sharply in VR. Fullscreen TGP is desktop-only; keep `HudTgpCue`, `HudCompactLayout`, and `HudDeclutter` off in VR. |
| `Com.Hellcat92.FuelBurnEnduranceTimer`<br>*(NO-FuelBurnEnduranceTimer)* | `3.2.0` | `Compatible` | Fuel burn rate and endurance readouts under `HUDCenter` are promoted to `Layer.VrUi` (`0.4.8.38+`) and sit cleanly inside the VR HUD. |
| `Com.Hellcat92.VanillaIconsPLUS`<br>*(NO-VanillaIconsPLUS)* | `1.5.5` | `Compatible` | Custom faction/AA HUD and map colors work out of the box; `0.4.8.38+` promotes HUD and maximized-map player name labels to `Layer.VrUi` and billboards 3D HUD labels toward the headset. |
| `Com.Hellcat92.TargetGridRefHUD`<br>*(NO-TargetGridRefHUD)* | `2.2.0` | `Compatible` | Appends grid coordinates directly to stock `CombatHUD.targetInfo`, inheriting `Layer.VrUi` and 3D head-billboarding automatically. |
| `Apul.NO_HardpointInfo`<br>*(Hardpoint Info)* | `0.34.2.3` | `Compatible` | Hardpoint weapon stats and empty-pylon RCS labels inherit `Layer.VrUi` in aircraft loadout menus and render cleanly in VR. |
| `LockToneShootPing`<br>*(Lock Shoot Tone Ping)* | `1.2.5` | `Compatible` | Missile, laser, bomb, NEZ, and gun shoot-cue audio tones all work in VR (`0.4.8.38+` syncs `HUDBoresightState` priority and `ThemeManager` colors across all NO `0.34` HUD themes). |
| `NOBlackBox`<br>*(NOBlackBox)* | `0.3.8.5` | `Compatible` | Automatically records Tacview `.acmi` flight telemetry—including real **6DoF VR pilot head pitch and yaw** from `NOVR Main Camera` (tiny `"REC"` corner text renders on the desktop mirror only). |
| `com.noaids.cargoassist`<br>*(Cargo Assist)* | `1.0` | `Compatible` | Routes cargo and troop drops through `HUDBombingState`, projecting the 3D VR CCIP pipper, fall-time text, and drop line accurately in stereo. |
| `Nuclear-Option-Mod-WingmanVisual`<br>*(WingmanVisual)* | `1.1.2` | `Compatible` | Tints wingman map icons cleanly on both the 3D `CockpitMapWidget` and `MaximizedMapCanvas` (social hotkeys `P`/`O` use the keyboard). |
| `TargetEstimator`<br>*(Target Estimator)* | `1.0.0` | `Compatible` | Estimated target markers and lines use local map coordinates and render accurately on both the tilted 3D `CockpitMapWidget` and maximized VR map (`0.4.8.38+`). |
| `RepairProgress`<br>*(Repair Progress)* | `1.2.0` | `Desktop-Only / Incompatible in VR` | Floating building repair bars draw via `OnGUI` on the 2D desktop mirror only (invisible in headset; harmless if left installed). |
| `LaserRocketFix`<br>*(LaserRocketFix)* | `1.0.0` | `Compatible` | Fixes unlased laser-rocket aim drift via `WeaponManager.SalvoFire` with zero VR UI, camera, or input conflicts. |
| `Unrestricted-Weapons`<br>*(Unrestricted Weapons)* | `1.6.0` | `Compatible (with VR notes)` | Hardpoint unlocking works in VR, and `0.4.8.38+` promotes the late-spawned dropdown `WeaponSearchOverlay` onto `Layer.VrUi` so it is visible in the headset. Typing in the search filter uses a physical keyboard. |
| `LoadoutPresets`<br>*(Loadout Presets)* | `0.0.7` | `Compatible (with VR notes)` | Per-aircraft `DEFAULT` loadout auto-save and auto-restore work automatically in VR; the named preset manager window (`PresetMenuUI`) is `OnGUI` on the desktop mirror only. |
| `neutral.rain`<br>*(Nuclear Rain)* | `0.2.1` | `Compatible` | World-space rain particles and meshes track `NOVR Main Camera` under `Datum.origin` and render properly in multipass stereo. |
| `WeatherController`<br>*(Weather Controller)* | `3.0.0` | `Compatible (with VR notes)` | Live weather updates work in VR and compose with NOVR's single-player distant cloud-bank hiding; the **F6** control window is `OnGUI` on the desktop mirror only. |

---

### 4. Flight Control, Autopilot, Camera & Total-Conversion Mods

| Mod ID & Name | Tested Version | Status | VR Notes & Recommendations |
| --- | --- | --- | --- |
| `no-autopilot-mod`<br>*(NOAutopilot)* | `6.1.0` | `Compatible (with VR notes)` | `0.4.8.38+` syncs `PilotMotionInputPatch` priority and post-autothrottle tracking—so VR virtual-stick auto-disengage, track override, GCAS override, bumpless virtual throttle re-grab, and VR HUD AP/GCAS chevrons all work. **Keep `EnableMinimapPatches = false`** (default); the AP setpoint window (`OnGUI`) and map right-click waypoints use the desktop mirror / mouse. |
| `WingCommand`<br>*(WingCommand)* | `0.9.2.2` | `Compatible (with VR notes)` | `0.4.8.38+` promotes HUD/map panels and badges to `Layer.VrUi`, enables VR laser clicking on nested `WmcPanel` canvases, keeps the VR quick hand wheel open across multi-page wingman submenus, and syncs `PlayerAutopilot` with virtual HOTAS. Issuing map route orders via right-click requires a physical mouse. |
| `HeliBinds`<br>*(HeliBinds)* | `2.0.0` | `Compatible` | Dedicated Rewired helicopter axes and brake binds coexist cleanly with NOVR—active with physical HOTAS (**F7** motion controls off or virtual handles released) without interfering with virtual collective/cyclic grip. |
| `GearHotkeys`<br>*(Nuclear Option Gear Hotkeys)* | `2.0.0` | `Compatible (with VR notes)` | Dedicated gear up/down hotkeys work cleanly in flight; initial button bind capture uses the `ConfigurationManager` (**F1**) desktop `OnGUI` drawer or `.cfg` file. |
| `ChaseCamPlus`<br>*(ChaseCamPlus)* | `2.0.0` | `Compatible (with VR notes)` | Chase camera framing and 3D chase-view HUD marker projection compose with NOVR. Deflecting the right VR stick in external view enters NOVR manual orbit; chase turret aim follows camera forward rather than headset gaze; avoid `CinematicCamera` horizon roll in VR. |
| `CameraPresets`<br>*(Camera Presets)* | `1.0.0` | `Compatible (with VR notes)` | Saving and loading camera states/transforms on `(Ctrl+)1–9` works with `VrCameraManager` (HMD stereo FOV remains locked; presets saved with `allowInputs = false` pause VR spectator stick orbiting until switched). |
| `GroundControlRts`<br>*(Ground Control RTS)* | `1.0.0.4` | `Compatible (with VR notes)` | **Flying in VR as a pilot against the AI Enemy Commander works**, including pre-match `GC RTS Settings` and VR map route lines. Playing actively in **RTS Commander mode** (`CMD` HUD, unit/economy/draft windows, and mouse tactical map) uses desktop `OnGUI`/mouse controls only. |
| `PlayableVehicles`<br>*(Playable Vehicles)* | `1.2.3` *(pre-release)* | `Desktop-Only / Incompatible in VR` | Not recommended for driving ground/naval vehicles in VR yet: vehicle/ship HUDs, purchase panels, and spawn bars use flat `ScreenSpaceOverlay` (invisible in VR), `FireControlMap.Dock` shifts the world-space VR map out of view, and in-vehicle VR radial menus are unavailable (`0.4.8.38+` protects HMD FOV/pose if installed). |
| `NuclearOption-MouseAim`<br>*(WT Mouse Aim)* | `0.68.0` | `Desktop-Only / Incompatible in VR` | Desktop mouse-aim flight mode (`OnGUI` reticle, OS cursor warping, and Rewired axis overrides that supersede virtual HOTAS). **Disable when flying in VR** (`0.4.8.38+` locks the VR cockpit camera parent against horizon tilt if left installed). |
| `uuvr` / `NOVRMod` / `NuclearOptionVRFix`<br>*(+ upstream `NOVR`)* | `0.4.0` / `1.35` / `1.0` | `Desktop-Only / Incompatible in VR` | **Incompatible — do not install alongside NOVR Interactive.** Competing VR runtimes hook the same camera rigs, render passes, and OpenXR loaders and will cause startup, stereo rendering, or input conflicts. |

---

## Related Documentation

- [Installation & NOMM Setup](../README.md#option-3-nomm-nuclear-option-mod-manager)
- [Controller Bindings & Cockpit Layout](CONTROLLER_BINDINGS.md)
- [PC VR Setup & Troubleshooting (Windows & Linux/Proton)](STEAM_FRAME.md)
- [Contributor Architecture & Harmony Ownership](ARCHITECTURE.md)
