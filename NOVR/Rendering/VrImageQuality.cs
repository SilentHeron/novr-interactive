using UnityEngine;
using UnityEngine.XR;

namespace NOVR.Rendering;

// Keeps the image options that are not tied to one object in step with VR and
// their settings: the resting vignette every frame (after the game's physics
// step may have rewritten it) and the cockpit screen textures once a second.
internal sealed class VrImageQuality : MonoBehaviour
{
    private readonly RestingVignette _vignette = new();
    private float _nextSync;

    private void LateUpdate()
    {
        var settings = ModConfiguration.Instance.ImageQuality;
        var vr = XRSettings.enabled;
        VrFramePacing.Sync(vr);
        _vignette.Tick(vr && settings.RemoveRestingVignette.Value);
        if (Time.unscaledTime < _nextSync)
            return;
        _nextSync = Time.unscaledTime + 1f;
        CockpitScreenFilter.Sync(vr && settings.FilterCockpitScreens.Value);
    }

    private void OnDisable()
    {
        VrFramePacing.Sync(false);
        _vignette.Tick(false);
        CockpitScreenFilter.Sync(false);
        _nextSync = 0;
    }

    private void OnDestroy() => OnDisable();

    private void OnApplicationQuit() => OnDisable();
}

// OpenXR owns frame pacing while active. Neither the game's default 60 FPS cap
// nor a frame-limiter mod should throttle Unity's main loop below the headset's
// refresh rate, and leaving VR restores the last flat settings requested.
internal static class VrFramePacing
{
    private static bool _active;
    private static bool _applying;
    private static int _savedTargetFrameRate = -1;
    private static int _savedVSyncCount;

    internal static void Sync(bool vr)
    {
        if (vr)
        {
            if (!_active)
            {
                _savedTargetFrameRate = Application.targetFrameRate;
                _savedVSyncCount = QualitySettings.vSyncCount;
                _active = true;
            }
            if (Application.targetFrameRate != -1 || QualitySettings.vSyncCount != 0)
                Apply(-1, 0);
            return;
        }
        if (!_active)
            return;
        _active = false;
        Apply(_savedTargetFrameRate, _savedVSyncCount);
    }

    internal static void FilterTargetFrameRate(ref int value)
    {
        if (_applying || !XRSettings.enabled)
            return;
        if (!_active)
        {
            _savedVSyncCount = QualitySettings.vSyncCount;
            _active = true;
            if (_savedVSyncCount != 0)
            {
                _applying = true;
                try { QualitySettings.vSyncCount = 0; }
                finally { _applying = false; }
            }
        }
        _savedTargetFrameRate = value;
        value = -1;
    }

    internal static void FilterVSyncCount(ref int value)
    {
        if (_applying || !XRSettings.enabled)
            return;
        if (!_active)
        {
            _savedTargetFrameRate = Application.targetFrameRate;
            _active = true;
            if (_savedTargetFrameRate != -1)
            {
                _applying = true;
                try { Application.targetFrameRate = -1; }
                finally { _applying = false; }
            }
        }
        _savedVSyncCount = value;
        value = 0;
    }

    private static void Apply(int targetFrameRate, int vSyncCount)
    {
        _applying = true;
        try
        {
            if (Application.targetFrameRate != targetFrameRate)
                Application.targetFrameRate = targetFrameRate;
            if (QualitySettings.vSyncCount != vSyncCount)
                QualitySettings.vSyncCount = vSyncCount;
        }
        finally
        {
            _applying = false;
        }
    }
}
