# NOMNOM Registry Submission Guide

`docs/nomnom/NOVR-Interactive.json` is pre-validated against [KopterBuzz/NOMNOM](https://github.com/KopterBuzz/NOMNOM)'s `ValidationSchema.json` and `Validate-JsonContent.ps1`.

## Submitting to NOMNOM

1. Fork `https://github.com/KopterBuzz/NOMNOM`.
2. Copy `docs/nomnom/NOVR-Interactive.json` into `modManifests/NOVR-Interactive.json` on a branch off `main`.
3. Open a Pull Request to `KopterBuzz/NOMNOM` (`main` branch) and include the reviewer audit notes below.

## Release Asset Order Rule for Auto-Updates

NOMNOM's hourly updater (`Get-ModReleaseArtifact.ps1`) selects **`Assets[0]`** (the first uploaded asset on each GitHub Release) when `releaseAssetName` is omitted. Always upload **`NOVR-Interactive-<version>.zip` first** before attaching `.sha256`, `NOVR.Installer-Win.exe`, or `NOVR.Installer-Linux` (for example: `gh release create vX.Y.Z.W dist/NOVR-Interactive-X.Y.Z.W.zip dist/NOVR-Interactive-X.Y.Z.W.zip.sha256 dist/NOVR.Installer-Win.exe dist/NOVR.Installer-Linux`).

## Reviewer / Security Audit Notes (Copy into PR Description)

- **Source availability & un-obfuscated builds (Policy 1.1 & 2.2):**
  - `plugins/NOVR/NOVR.dll` and `patchers/NOVR/NOVR.Patcher.dll`: compiled from `NOVR/` and `NOVR.Patcher/` (`0.4.8.39` CLR/Win32 `AssemblyVersion` & `FileVersion` matching `[BepInPlugin]`).
  - `patchers/NOVR/CopyToGame/Data/Managed/Unity.XR.Management.dll` and `Unity.XR.OpenXR.dll`: compiled from full C# sources in `NOVR.XR.Management/` and `NOVR.XR.OpenXR/`.
  - `plugins/NOVR/Native/NovrFoveation.dll`: optional Windows D3D11 variable-rate shading helper compiled from full C++ source in `native/foveation/` (`native/foveation/build.sh`; `ilspycmd` skips native C++ DLLs as non-managed PE).
  - `openxr_loader.dll` and `UnityOpenXR.dll`: standard Khronos (Apache-2.0) and Unity OpenXR native runtime libraries (same XR runtime role as `uuvr`).
- **AI assistance transparency (Policy 1.2):**
  - Explicitly declared as `"isAiAssisted": "True"` in `NOVR-Interactive.json` and in `README.md`.
- **Runtime file staging & D3D11 restart guard (Policy 2.1):**
  - Because NOMM installs archives under `BepInEx/plugins/NOVR-Interactive/`, `NOVR.Compatibility.XrPayloadBootstrap` stages the required Unity OpenXR Subsystems into `NuclearOption_Data/` and `BepInEx/patchers/NOVR/` on first VR startup (no-op when disabled in NOMM via `PluginPresence`).
  - `D3D11Startup` and `FlatModeSwitch` invoke `Process.Start` solely on Nuclear Option's own executable with loop-prevention flags (`-force-d3d11` when launched on D3D12/Vulkan, or `-novr-flat` when the player explicitly requests flat-screen mode from the VR menu).
- **Licensing & attributions (Policy 3.1 & 3.2):**
  - Forked from `InfernoSuperNova/novr` and `Raicuparta/uuvr` under GPL-3.0-or-later with full copyright notices in `LICENSE`, `README.md`, and `docs/THIRD_PARTY_NOTICES.md`. No Shockfront Studios assets or game assemblies are included in the repository or release archive.
- **Multiplayer parity (Policy 4):**
  - Client-only VR presentation and motion-control input (`"isClientOrServer": "Client"`).
  - Gaze target selection only picks from `CombatHUD` unit markers already exposed by the player's faction datalink.
  - Configurable VR Zoom is capped at `2.5x` (matching Nuclear Option's native `20°` cockpit zoom), and `HideDistantCloudsInVr` is automatically disabled in `GameState.Multiplayer` so cloud rendering matches flat-screen players.
