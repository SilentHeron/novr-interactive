# NOVR Interactive 0.4.8.37 — experimental

Focused compliance, multiplayer parity, and packaging polish on top of `0.4.8.36` for NOMM / NOMNOM registry compatibility:

- **Multiplayer fairness parity:**
  - Capped configurable **VR Zoom Magnification** at **2.5×** (matching Nuclear Option's vanilla 20° cockpit zoom ceiling) so VR zoom never exceeds flat-screen optical zoom in PvP.
  - Restricted **Hide Distant Cloud Banks** to single-player / offline sessions; multiplayer sessions now always preserve the game's native distant cloud rendering.
- **Assembly version metadata & packaging checks:**
  - Embedded matching `AssemblyVersion`, `AssemblyFileVersion`, and `AssemblyInformationalVersion` (`0.4.8.37`) in `NOVR.dll` and `NOVR.Patcher.dll`, enforced automatically during release packaging via `ValidatePackageVersion`.
- **Artwork & third-party license clarity:**
  - Replaced `NOVR/Assets/Controllers/touch-diagram.png` with clean original project-authored vector line artwork licensed under the repository's GPL-3.0-or-later / CC0-1.0 terms.
  - Expanded [Third-party notices](THIRD_PARTY_NOTICES.md) with explicit attributions for Khronos `openxr_loader.dll` (Apache-2.0) and Unity XR Management / OpenXR runtime assemblies (Unity Companion License).
- **NOMM / upgrade compatibility (carried forward from `0.4.8.36`):**
  - Automatic OpenXR runtime self-bootstrap under NOMM (`plugins`-only layouts), safe upgrade replacement of upstream NOVR `0.4.4` assemblies, and explicit OpenXR InputSystem device layout registration.
