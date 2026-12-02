using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrUi.HarmonyPatches;

internal static class FlightHudVelocityVectorPatch
{
    private const float VelocityVectorProjectionDistance = 1000.0f;
    private static readonly AccessTools.FieldRef<global::FlightHud, Transform> CockpitTransform =
        AccessTools.FieldRefAccess<global::FlightHud, Transform>("cockpitTransform");
    private static readonly AccessTools.FieldRef<global::FlightHud, Rigidbody> CockpitRb =
        AccessTools.FieldRefAccess<global::FlightHud, Rigidbody>("cockpitRB");

    [HarmonyPatch(typeof(global::FlightHud), "Update")]
    private static class UpdatePatch
    {
        [HarmonyPostfix]
        private static void Postfix(global::FlightHud __instance)
        {
            var velocityVector = __instance.velocityVector;
            if (velocityVector == null)
                return;

            var cockpitTransform = CockpitTransform(__instance);
            var cockpitRb = CockpitRb(__instance);
            if (cockpitTransform == null || cockpitRb == null)
                return;

            var velocity = cockpitRb.velocity;
            var active = velocity.sqrMagnitude > 100.0f;
            if (velocityVector.gameObject.activeSelf != active)
                velocityVector.gameObject.SetActive(active);
            if (!active)
                return;

            var mainCamera = APIBus.MainCamera;
            var cockpitHudCamera = APIBus.CockpitHudCamera;
            if (mainCamera == null || cockpitHudCamera == null)
                return;

            var velocityWorldPosition = cockpitTransform.position + velocity * VelocityVectorProjectionDistance;
            if (!VrHudProjection.TryProjectToCockpitHud(velocityWorldPosition, out var hudPosition))
            {
                velocityVector.enabled = false;
                return;
            }

            velocityVector.enabled = true;
            velocityVector.transform.position = hudPosition;
            velocityVector.transform.rotation = cockpitHudCamera.transform.rotation;
        }
    }
}
