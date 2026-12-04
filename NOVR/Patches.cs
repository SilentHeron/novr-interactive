using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace NOVR;

[HarmonyPatch(typeof(Camera), "set_fieldOfView")]
public static class CameraPatches
{
    [HarmonyPrefix]
    private static bool AllowNonHeadsetFov(Camera __instance)
    {
        // The runtime owns headset projection. Suppress game zoom on those
        // cameras, including repeated setters that otherwise flood Unity's log.
        // Instrument, preview, offscreen and desktop cameras must retain their
        // native FOV: blocking every setter breaks target tracking, landing-camera
        // zoom and mod cameras configured before binding a RenderTexture.
        if (!XRSettings.enabled || __instance.targetTexture != null ||
            __instance.stereoTargetEye == StereoTargetEyeMask.None ||
            __instance.cameraType is not (CameraType.Game or CameraType.VR))
            return true;

        // URP chooses XR through additional camera data. stereoTargetEye alone
        // is not sufficient to opt an URP camera out of headset rendering.
        var data = __instance.GetComponent<UniversalAdditionalCameraData>();
        // Without additional data, URP defaults to XR rendering as well.
        return data != null && !data.allowXRRendering;
    }
}

[HarmonyPatch(typeof(Application), "set_targetFrameRate")]
internal static class TargetFrameRatePatches
{
    [HarmonyPrefix]
    private static void Prefix(ref int value) => Rendering.VrFramePacing.FilterTargetFrameRate(ref value);
}

[HarmonyPatch(typeof(QualitySettings), "set_vSyncCount")]
internal static class VSyncCountPatches
{
    [HarmonyPrefix]
    private static void Prefix(ref int value) => Rendering.VrFramePacing.FilterVSyncCount(ref value);
}
