# NOVR Interactive 0.4.8.38 — experimental

Broad third-party mod compatibility release tested across **63 popular NOMM / NOMNOM mods** (top aircraft/weapon packs, Blueprinter `2.1.2`, HUD/RWR/map overlays, autopilot/flight-control plugins, and desktop `OnGUI` tools). Full matrix: [Mod Compatibility Guide](MOD_COMPATIBILITY.md).

- **Blueprinter `2.0.x` / `2.1.x` (`2.1.2`) readiness:** Extended mission-launch preload gating to support `Blueprinter 2.1.2` (and contract-verified `2.0.x`/`2.1.x` builds) so `START MISSION` stays safely locked while asset bundles finish loading.
- **VR Frame-Pacing & `NOFrameLimiter` protection:** Enforced `Application.targetFrameRate = -1` and `QualitySettings.vSyncCount = 0` while XR is active (restoring flat settings when exiting VR), preventing both stock `PlayerSettings` (`60 FPS`) and `NOFrameLimiter` from capping headset frame pacing.
- **Dynamic VR HUD & Map Layer Promotion:** Added zero-allocation periodic `Layer.VrUi` descendant sync on VR canvases and `TMP_Dropdown` popups, WorldSpace HUD lock, and `CockpitMapWidget` `worldCamera` binding—unblocking VR visibility and pointer interaction for `KaceyTronic-RWR`, `NOX`, `FrontlineMap` (maximized map), `FuelBurnEnduranceTimer`, `VanillaIconsPLUS`, `NO_Tactitools` HUD indicators, `TargetEstimator`, `WingCommand`, and `Unrestricted-Weapons`.
- **Autopilot, Radial Submenus & Camera Coexistence:**
  - Ordered `PilotMotionInputPatch` priorities and added downstream autothrottle observation so `no-autopilot-mod` and `WingCommand` (`PlayerAutopilot`) respond cleanly to VR stick disengage, temporary override, GCAS override, and bumpless virtual-throttle tracking.
  - Kept `NativeHandOptionWheel` open across in-place `actionsMain` swaps (`WingCommand` multi-page radial submenus).
  - Protected VR cockpit camera orientation against late camera-override mods (`NuclearOption-MouseAim`) and allowed offscreen `StereoTargetEyeMask.None` mod cameras (`MissileCamera`) to configure FOV freely.
- **HUD Markers, Boresight Themes & Mod Bridges:**
  - Retained `TopRightPanel` layout placeholder under `HMDCenter` to eliminate `NOX`'s 90 Hz `RWRDisplay` `NullReferenceException`.
  - Preserved downstream `HUDUnitMarker` Z-roll (`NO_Tactitools` distance arc) alongside 3D VR head-billboarding and `VanillaIconsPLUS` player-name labels.
  - Aligned `HUDBoresightStateViewPositionPatch` colors with `ThemeManager.Active.ColorTheme` (`LockToneShootPing` gun shoot-cue support).
  - Added safe runtime bridges for `FunnelGunSightMod` (retaining the 3D VR gun pipper since `OnGUI` sights draw only on the desktop mirror) and `Apul.NO_Optimisation` (bridging throttled HUD/objective reprojection to 3D VR HUD space without flicker).
- **Desktop `OnGUI` Cursor Isolation & Modded Seat Clearance:**
  - Gated VR flight-button suppression and gameplay VR cursor visibility on `CursorManager.GetFlags()` instead of raw `Cursor.visible`, preventing `BepInEx.ConfigurationManager` (`F1`) and `RuntimeUnityEditor` (`F12`) from blocking VR flight controls.
  - Added prefixed seat-mesh recognition (`*_ejectionseat`, `*_ck_seat`) in `SeatCandidatePolicy`, enabling head-clearance cutouts in `PB-22 Trident` and `MiG-29 Fulcrum`.
