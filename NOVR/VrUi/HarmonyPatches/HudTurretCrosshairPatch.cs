using HarmonyLib;
using NOVR.VrUi.HarmonyPatches;
using NOVR.VrUi.SpecialBehavior;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrCamera;

internal static class HudTurretCrosshairPatch
{
    // Every crosshair refreshes each frame. Its fields are read through field
    // references; Harmony's Traverse allocated objects and used reflection
    // for each one.
    private static readonly AccessTools.FieldRef<HUDTurretCrosshair, Turret> CrosshairTurret =
        AccessTools.FieldRefAccess<HUDTurretCrosshair, Turret>("turret");
    private static readonly AccessTools.FieldRef<HUDTurretCrosshair, Image> Circle =
        AccessTools.FieldRefAccess<HUDTurretCrosshair, Image>("circle");
    private static readonly AccessTools.FieldRef<HUDTurretCrosshair, Image> ReadinessCircle =
        AccessTools.FieldRefAccess<HUDTurretCrosshair, Image>("readinessCircle");
    private static readonly AccessTools.FieldRef<HUDTurretCrosshair, Image> Crosshair =
        AccessTools.FieldRefAccess<HUDTurretCrosshair, Image>("crosshair");
    private static readonly AccessTools.FieldRef<HUDTurretCrosshair, Gun> CrosshairGun =
        AccessTools.FieldRefAccess<HUDTurretCrosshair, Gun>("gun");

    [HarmonyPatch(typeof(HUDTurretCrosshair), "Refresh")]
    private static class Refresh
    {
        [HarmonyPrefix]
        private static bool Prefix(HUDTurretCrosshair __instance, ref Camera mainCamera, out Vector3 crosshairPosition)
        {
            crosshairPosition = Vector3.zero;

            var vrMainCamera = APIBus.MainCamera;
            var cockpitHudCamera = APIBus.CockpitHudCamera;
            if (vrMainCamera == null || cockpitHudCamera == null)
                return true;

            var turret = CrosshairTurret(__instance);
            var circle = Circle(__instance);
            var readinessCircle = ReadinessCircle(__instance);
            var crosshair = Crosshair(__instance);
            if (turret == null || crosshair == null)
                return false;

            HudElementStyle.Add(circle, HudElementKind.Reticle);
            HudElementStyle.Add(readinessCircle, HudElementKind.Reticle);
            HudElementStyle.Add(crosshair, HudElementKind.Reticle);
            var gun = CrosshairGun(__instance);

            var rawDirection = turret.GetDirection();
            if (!IsFinite(rawDirection) || rawDirection.sqrMagnitude <= Mathf.Epsilon)
            {
                HideCrosshair(crosshair, circle, readinessCircle);
                return false;
            }

            var direction = rawDirection.normalized;
            var localDirection = vrMainCamera.transform.InverseTransformDirection(direction);
            if (!IsFinite(localDirection) || localDirection.z <= 0.0f || localDirection.sqrMagnitude <= Mathf.Epsilon)
            {
                HideCrosshair(crosshair, circle, readinessCircle);
                return false;
            }

            var hudTransform = cockpitHudCamera.transform;
            var crosshairDirection = hudTransform.TransformDirection(localDirection.normalized);
            if (!IsFinite(crosshairDirection) || crosshairDirection.sqrMagnitude <= Mathf.Epsilon)
            {
                HideCrosshair(crosshair, circle, readinessCircle);
                return false;
            }

            crosshairPosition = hudTransform.position + crosshairDirection * VrHudProjection.HudDistance;
            crosshair.transform.position = crosshairPosition;

            var hudUp = hudTransform.up;
            crosshair.transform.rotation = Vector3.Cross(crosshairDirection, hudUp).sqrMagnitude > Mathf.Epsilon
                ? Quaternion.LookRotation(crosshairDirection, hudUp)
                : hudTransform.rotation;
            crosshair.enabled = true;

            var onTarget = turret.IsOnTarget();
            if (gun != null)
            {
                var reloadProgress = gun.GetReloadProgress();
                if (reloadProgress > 0.0f)
                {
                    if (readinessCircle != null)
                    {
                        if (!readinessCircle.enabled)
                            readinessCircle.enabled = true;
                        readinessCircle.fillAmount = reloadProgress;
                    }
                    var reloadColor = Color.red + Color.green * 0.5f;
                    if (crosshair.color != reloadColor)
                        crosshair.color = reloadColor;
                }
                else
                {
                    if (readinessCircle != null && readinessCircle.enabled)
                        readinessCircle.enabled = false;
                    if (crosshair.color != Color.green)
                        crosshair.color = Color.green;
                }
                if (circle != null)
                    circle.enabled = onTarget && reloadProgress <= 0.0f;
            }
            else if (circle != null)
            {
                circle.enabled = onTarget;
            }

            return false;
        }
    }

    private static void HideCrosshair(Image crosshair, Image? circle, Image? readinessCircle)
    {
        crosshair.enabled = false;
        if (circle != null)
            circle.enabled = false;
        if (readinessCircle != null)
            readinessCircle.enabled = false;
    }

    private static bool IsFinite(Vector3 value) =>
        !float.IsNaN(value.x) && !float.IsInfinity(value.x) &&
        !float.IsNaN(value.y) && !float.IsInfinity(value.y) &&
        !float.IsNaN(value.z) && !float.IsInfinity(value.z);
}
