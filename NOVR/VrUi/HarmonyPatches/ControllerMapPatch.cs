using HarmonyLib;
using NOVR.MotionControls;
using NOVR.VrUi.SpecialBehavior;
using UnityEngine;

namespace NOVR.VrUi.HarmonyPatches;

internal static class ControllerMapPatch
{
    private static readonly MaximizedMapCommandInput CommandInput = new();
    private static bool _inMapControls;
    private static bool _inIconClick;
    private static int _sampledFrame = -1;

    private static void SampleMaximizedMapInput(VrUiCursor? cursor, out bool pointerLeft, out ControllerSample pointerHand, out ControllerSample otherHand)
    {
        pointerLeft = cursor?.IsControllerPointer == true
            ? cursor.PointerHandLeft
            : ModConfiguration.Instance.MotionControls.LeftHanded.Value;
        pointerHand = TrackedControllers.Read(pointerLeft);
        otherHand = TrackedControllers.Read(!pointerLeft);

        if (_sampledFrame == Time.frameCount)
            return;
        _sampledFrame = Time.frameCount;

        var mapReady = DynamicMap.mapMaximized &&
                       cursor?.ControllerOverMap == true &&
                       !WristMenu.IsOpen &&
                       !NativeHandOptionWheel.IsOpen &&
                       TrackedControllers.Available;
        var pointerAvailable = mapReady && pointerHand.Valid && !NativeHandOptionWheel.OwnsHand(pointerLeft);
        var otherAvailable = mapReady && otherHand.Valid && !NativeHandOptionWheel.OwnsHand(!pointerLeft);
        CommandInput.Update(
            mapReady,
            cursor?.ControllerOverSelectable == true,
            pointerAvailable,
            pointerHand.Grip,
            pointerHand.Primary,
            otherAvailable,
            otherHand.Grip);
    }

    [HarmonyPatch(typeof(DynamicMap), "MapControls")]
    private static class MapControls
    {
        [HarmonyPrefix]
        private static void Prefix(DynamicMap __instance, ref Vector2 ___positionOffset, System.Action? ___onMapChanged)
        {
            var cursor = VrUiCursor.I;
            SampleMaximizedMapInput(cursor, out var left, out var pointerHand, out var otherHand);
            _inMapControls = DynamicMap.mapMaximized && cursor?.ControllerOverMap == true;
            if (_inMapControls && CommandInput.CommandPressed && __instance.selectedIcons != null && __instance.selectedIcons.Count > 0)
                InteractionHaptics.Pulse(pointerHand.Device, .20f, .025f);

            if (cursor?.ControllerOverMap != true || WristMenu.IsOpen || NativeHandOptionWheel.IsOpen || !TrackedControllers.Available)
                return;
            if (pointerHand.Valid && !NativeHandOptionWheel.OwnsHand(left))
            {
                var zoom = PointerGeometry.Zoom(__instance.GetZoomLevel(), pointerHand.Axis.y, Time.unscaledDeltaTime);
                if (!Mathf.Approximately(zoom, __instance.GetZoomLevel()))
                    __instance.SetZoomLevel(zoom);
            }
            if (otherHand.Valid && !NativeHandOptionWheel.OwnsHand(!left))
            {
                var pan = new Vector2(FlightControlMath.Axis(otherHand.Axis.x, 0.2f, 1), FlightControlMath.Axis(otherHand.Axis.y, 0.2f, 1));
                ___positionOffset += pan * (300f * Mathf.Min(Time.unscaledDeltaTime, 0.05f) / Mathf.Max(1, __instance.GetZoomLevel()));
                if (pan.sqrMagnitude > 0)
                    ___onMapChanged?.Invoke();
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer() => _inMapControls = false;
    }

    [HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.ClickIcon))]
    private static class IconClickModifier
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            var cursor = VrUiCursor.I;
            if (!DynamicMap.mapMaximized || cursor?.ControllerOverMap != true)
                return;
            SampleMaximizedMapInput(cursor, out _, out _, out _);
            _inIconClick = true;
        }

        [HarmonyFinalizer]
        private static void Finalizer() => _inIconClick = false;
    }

    [HarmonyPatch(typeof(Input), nameof(Input.GetMouseButtonDown), new[] { typeof(int) })]
    private static class MapRightClickOrderPatch
    {
        [HarmonyPostfix]
        private static void Postfix(int __0, ref bool __result)
        {
            if (_inMapControls && __0 == 1 && CommandInput.CommandPressed)
                __result = true;
        }
    }

    [HarmonyPatch(typeof(Input), nameof(Input.GetKey), new[] { typeof(KeyCode) })]
    private static class MapShiftChainPatch
    {
        [HarmonyPostfix]
        private static void Postfix(KeyCode __0, ref bool __result)
        {
            if ((_inMapControls || _inIconClick) && __0 == KeyCode.LeftShift && CommandInput.AppendHeld)
                __result = true;
        }
    }

    [HarmonyPatch(typeof(DynamicMap), "SetZoomLevel")]
    private static class Zoom
    {
        [HarmonyPrefix]
        private static bool Prefix(DynamicMap __instance, float __0, ref Vector2 ___positionOffset, Vector2 ___stationaryOffset, System.Action? ___onMapChanged)
        {
            // The selected cockpit map retains its center; an unselected map
            // resumes ownship-follow. Neither uses a desktop mouse pivot.
            if (CockpitMapNavigation.TrySetZoom(__instance, __0))
            {
                ___onMapChanged?.Invoke();
                return false;
            }
            if (!DynamicMap.mapMaximized && CockpitMapWidget.Owns(__instance.transform))
            {
                var previous = __instance.GetZoomLevel();
                if (previous <= 0 || !FlightControlMath.IsFinite(__0))
                    return false;
                var zoom = Mathf.Clamp(__0, 1, 12);
                __instance.mapImage.transform.localScale *= zoom / previous;
                __instance.mapScaleCenter.localScale = Vector3.one * zoom;
                ___onMapChanged?.Invoke();
                return false;
            }
            var cursor = VrUiCursor.I;
            if (cursor?.ControllerOverMap != true)
                return true;
            var oldScale = __instance.GetZoomLevel();
            if (oldScale <= 0 || !FlightControlMath.IsFinite(__0))
                return false;
            var image = __instance.mapImage.transform;
            var anchor = cursor.CursorPosition;
            var localAnchor = image.InverseTransformPoint(anchor);
            var newScale = Mathf.Clamp(__0, 1, 40);
            image.localScale *= newScale / oldScale;
            image.position += anchor - image.TransformPoint(localAnchor);
            __instance.mapScaleCenter.localScale = Vector3.one * newScale;
            // Preserve the point under the laser when native MapControls lays out the map.
            ___positionOffset = -___stationaryOffset - (Vector2)image.localPosition / image.localScale.x;
            ___onMapChanged?.Invoke();
            return false;
        }
    }
}
