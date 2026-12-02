using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using NOVR.VrUi.SpecialBehavior;

namespace NOVR.VrUi.HarmonyPatches;

internal static class DynamicMapRotationSafePatch
{
    private static readonly AccessTools.FieldRef<global::DynamicMap, Vector3> MapTarget =
        AccessTools.FieldRefAccess<global::DynamicMap, Vector3>("mapTarget");
    private static readonly AccessTools.FieldRef<global::DynamicMap, bool> IsJumping =
        AccessTools.FieldRefAccess<global::DynamicMap, bool>("isJumping");

    [HarmonyPatch(typeof(global::DynamicMap), "CenterMap")]
    private static class CenterMapPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(global::DynamicMap __instance)
        {
            if (CockpitMapNavigation.TryCenter(__instance))
                return false;
            var cameraManager = SceneSingleton<CameraStateManager>.i;
            if (cameraManager == null || __instance.mapImage == null || __instance.mapBackground == null)
                return false;
            var cameraPosition = cameraManager.transform.GlobalPosition().AsVector3() * __instance.mapDisplayFactor;
            __instance.mapImage.transform.localPosition = MapOffsetToLocalPosition(__instance, cameraPosition);
            return false;
        }
    }

    [HarmonyPatch(typeof(global::DynamicMap), "CenterMinimizedMap")]
    private static class CenterMinimizedMapPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(global::DynamicMap __instance)
        {
            if (CockpitMapNavigation.TryCenter(__instance))
                return false;
            var combatHud = SceneSingleton<CombatHUD>.i;
            var cameraManager = SceneSingleton<CameraStateManager>.i;
            if (combatHud == null || combatHud.aircraft == null || cameraManager == null ||
                __instance.mapImage == null || __instance.mapBackground == null)
                return false;

            var cameraPosition = cameraManager.transform.position.ToGlobalPosition().AsVector3() * __instance.mapDisplayFactor;
            var aircraftForward = combatHud.aircraft.transform.forward with
            {
                y = 0.0f
            };
            var mainCamera = APIBus.MainCamera;
            var viewForward = mainCamera != null
                ? mainCamera.transform.forward
                : cameraManager.transform.forward;
            viewForward.y = 0.0f;
            if (viewForward.sqrMagnitude <= Mathf.Epsilon)
                viewForward = aircraftForward;
            var mapFocusPosition = cameraPosition + aircraftForward.normalized * __instance.mapDisplayFactor * 4000.0f;

            __instance.mapImage.transform.localEulerAngles = new Vector3(0.0f, 0.0f, combatHud.aircraft.transform.eulerAngles.y);
            __instance.mapImage.transform.localPosition = MapOffsetToLocalPosition(__instance, mapFocusPosition);
            if (__instance.viewIndicator != null)
            {
                __instance.viewIndicator.transform.localPosition = new Vector3(cameraPosition.x, cameraPosition.z, 0.0f);
                if (viewForward.sqrMagnitude > Mathf.Epsilon)
                {
                    var viewYaw = Quaternion.LookRotation(viewForward.normalized, Vector3.up).eulerAngles.y;
                    __instance.viewIndicator.transform.rotation = __instance.mapImage.transform.rotation *
                        Quaternion.Euler(0f, 0f, -viewYaw);
                }
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(global::DynamicMap), "JumptoTarget")]
    private static class JumpToTargetPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(global::DynamicMap __instance)
        {
            if (CockpitMapNavigation.TryCenter(__instance))
                return false;
            if (__instance.mapImage == null || __instance.mapBackground == null)
                return false;
            var currentPosition = __instance.mapImage.transform.localPosition;
            var targetPosition = MapOffsetToLocalPosition(__instance, MapTarget(__instance));
            __instance.mapImage.transform.localPosition = Vector3.Lerp(currentPosition, targetPosition, 0.05f);
            if (Vector3.Distance(currentPosition, targetPosition) < 0.1f)
            {
                MapTarget(__instance) = Vector3.zero;
                IsJumping(__instance) = false;
            }

            return false;
        }
    }

    internal static Vector3 MapOffsetToLocalPosition(global::DynamicMap map, Vector3 mapPosition)
    {
        if (map == null || map.mapImage == null || map.mapBackground == null)
            return Vector3.zero;
        var scale = map.mapImage.transform.localScale.x * GetMapBackgroundTransform(map).localScale.x;
        return Quaternion.Euler(0.0f, 0.0f, map.mapImage.transform.localEulerAngles.z) *
               new Vector3(-mapPosition.x, -mapPosition.z, 0.0f) *
               scale;
    }

    internal static float LocalSignedAngle(Vector3 fromLocalPosition, Vector3 toLocalPosition)
    {
        var delta = toLocalPosition - fromLocalPosition;
        return -Mathf.Atan2(delta.x, delta.y) * Mathf.Rad2Deg;
    }

    internal static Transform GetMapBackgroundTransform(global::DynamicMap map)
    {
        return map.mapBackground.transform;
    }

}
