using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.UIStyleSystem;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrUi.HarmonyPatches;

internal static class HUDBoresightStateViewPositionPatch
{
    private const float HudDistance = 1000.0f;
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Image> ProjectedPosition =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Image>("projectedPosition");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Image> TargetPosition =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Image>("targetPosition");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Image> Boresight =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Image>("boresight");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Image> Line =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Image>("line");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Vector3> GunDirectionRelative =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Vector3>("gunDirectionRelative");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, Image> TargetDesignator =
        AccessTools.FieldRefAccess<global::HUDBoresightState, Image>("targetDesignator");
    private static readonly AccessTools.FieldRef<global::HUDBoresightState, ControlsFilter> Controls =
        AccessTools.FieldRefAccess<global::HUDBoresightState, ControlsFilter>("controlsFilter");

    private static Image? _hiddenBoresight;
    private static Image? _hiddenTargetPosition;
    private static Image? _hiddenProjectedPosition;

    [HarmonyPatch(typeof(global::HUDBoresightState), nameof(global::HUDBoresightState.UpdateWeaponDisplay))]
    private static class UpdateWeaponDisplayPatch
    {
        [HarmonyPostfix]
        [HarmonyPriority(Priority.High)]
        private static void Postfix(global::HUDBoresightState __instance, Aircraft aircraft, List<Unit> targetList)
        {
            var mainCamera = APIBus.MainCamera;
            var cockpitHudCamera = APIBus.CockpitHudCamera;
            if (mainCamera == null || cockpitHudCamera == null || aircraft == null)
                return;

            var boresight = Boresight(__instance);
            var targetDesignator = TargetDesignator(__instance);
            if (boresight == null)
                return;

            var hudRotation = cockpitHudCamera.transform.rotation;
            __instance.transform.rotation = hudRotation;
            boresight.transform.rotation = hudRotation;

            var gunDirectionRelative = GunDirectionRelative(__instance);
            var gunDirection = aircraft.transform.TransformDirection(gunDirectionRelative);
            var boresightWorldPosition = aircraft.transform.position + gunDirection * HudDistance;
            var boresightProjected = TryProjectToCockpitHud(boresightWorldPosition, out var boresightHudPosition);
            if (boresightProjected)
            {
                boresight.transform.position = boresightHudPosition;
                RestoreIfHidden(boresight, ref _hiddenBoresight);
            }
            else
            {
                boresight.transform.position = cockpitHudCamera.transform.position + cockpitHudCamera.transform.forward * HudDistance;
                HideGraphic(boresight, ref _hiddenBoresight);
            }

            var colorTheme = ThemeManager.Active?.ColorTheme;
            var allClearColor = colorTheme != null ? colorTheme.AllClear : Color.green;

            if (targetDesignator != null)
            {
                targetDesignator.transform.rotation = hudRotation;
                var designatorAlpha = boresightProjected
                    ? Mathf.Clamp01(Vector3.Distance(targetDesignator.transform.position, boresightHudPosition) * 0.05f - 0.1f)
                    : 1.0f;
                targetDesignator.color = new Color(allClearColor.r, allClearColor.g, allClearColor.b, designatorAlpha);
            }

            var flightHud = SceneSingleton<FlightHud>.i;
            var velocityVector = flightHud != null ? flightHud.velocityVector : null;
            if (velocityVector != null)
            {
                var velocityAlpha = boresightProjected
                    ? Mathf.Clamp01(FastMath.Distance(velocityVector.transform.position, boresightHudPosition) * 0.05f - 0.1f)
                    : 1.0f;
                velocityVector.color = new Color(allClearColor.r, allClearColor.g, allClearColor.b, velocityAlpha);
            }

            if (targetList == null || targetList.Count <= 0)
            {
                ClearHiddenLeadState();
                return;
            }

            var target = targetList[0];
            var networkHq = aircraft.NetworkHQ;
            if (target == null || networkHq == null || !networkHq.IsTargetPositionAccurate(target, 10.0f))
            {
                ClearHiddenLeadState();
                return;
            }

            var controlsFilter = Controls(__instance);
            if (controlsFilter == null)
            {
                ClearHiddenLeadState();
                return;
            }

            controlsFilter.GetAim(target, out GlobalPosition? aimPoint, out GlobalPosition? _);
            if (!aimPoint.HasValue)
            {
                ClearHiddenLeadState();
                return;
            }

            UpdateLeadDisplay(__instance, target, aimPoint.Value, boresightProjected, boresightHudPosition);
        }
    }

    private static void UpdateLeadDisplay(
        global::HUDBoresightState state,
        Unit target,
        GlobalPosition aimPoint,
        bool boresightProjected,
        Vector3 boresightHudPosition)
    {
        var boresight = Boresight(state);
        var targetPosition = TargetPosition(state);
        var projectedPosition = ProjectedPosition(state);
        var line = Line(state);
        var cockpitHudCamera = APIBus.CockpitHudCamera;
        if (boresight == null || targetPosition == null || projectedPosition == null || line == null || cockpitHudCamera == null)
            return;

        if ((PlayerSettings.lagPip && !boresightProjected) ||
            !TryProjectToCockpitHud(target.transform.position, out var targetHudPosition) ||
            !TryProjectToCockpitHud(aimPoint.ToLocalPosition(), out var aimHudPosition))
        {
            HideGraphic(targetPosition, ref _hiddenTargetPosition);
            HideGraphic(projectedPosition, ref _hiddenProjectedPosition);
            line.enabled = false;
            return;
        }

        RestoreIfHidden(targetPosition, ref _hiddenTargetPosition);
        RestoreIfHidden(projectedPosition, ref _hiddenProjectedPosition);

        var hudRotation = cockpitHudCamera.transform.rotation;
        targetPosition.transform.position = targetHudPosition;
        targetPosition.transform.rotation = hudRotation;

        var projectedHudPosition = PlayerSettings.lagPip
            ? boresightHudPosition - aimHudPosition + targetHudPosition
            : aimHudPosition;
        projectedPosition.transform.position = projectedHudPosition;
        projectedPosition.transform.rotation = hudRotation;

        var lineParent = line.transform.parent;
        var startWorld = PlayerSettings.lagPip ? boresightHudPosition : targetHudPosition;
        var startLocal = lineParent != null ? lineParent.InverseTransformPoint(startWorld) : startWorld;
        var endLocal = lineParent != null ? lineParent.InverseTransformPoint(projectedHudPosition) : projectedHudPosition;
        var delta = startLocal - endLocal;
        delta.z = 0.0f;

        line.transform.localPosition = (startLocal + endLocal) * 0.5f;
        var angleDegrees = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
        line.transform.localRotation = lineParent != null
            ? Quaternion.Euler(0.0f, 0.0f, angleDegrees)
            : hudRotation * Quaternion.Euler(0.0f, 0.0f, angleDegrees);

        var magnitude = delta.magnitude;
        var colorTheme = ThemeManager.Active?.ColorTheme;
        var allClearColor = colorTheme != null ? colorTheme.AllClear : Color.green;
        var warningColor = colorTheme != null ? colorTheme.Warning : Color.yellow;
        boresight.color = boresightProjected && FastMath.InRange(projectedHudPosition, boresightHudPosition, 15.0f)
            ? allClearColor
            : warningColor;
        if (magnitude > 14.0f)
        {
            line.enabled = true;
            magnitude -= 14.0f;
        }
        else
        {
            line.enabled = false;
        }

        line.transform.localScale = new Vector3(magnitude, 1.0f, 1.0f);
    }

    private static void HideGraphic(Image graphic, ref Image? hiddenSlot)
    {
        if (graphic.enabled)
        {
            graphic.enabled = false;
            hiddenSlot = graphic;
        }
    }

    private static void RestoreIfHidden(Image graphic, ref Image? hiddenSlot)
    {
        if (ReferenceEquals(hiddenSlot, graphic))
        {
            graphic.enabled = true;
            hiddenSlot = null;
        }
    }

    private static void ClearHiddenLeadState()
    {
        _hiddenTargetPosition = null;
        _hiddenProjectedPosition = null;
    }

    private static bool TryProjectToCockpitHud(Vector3 worldPosition, out Vector3 hudPosition) =>
        VrHudProjection.TryProjectToCockpitHud(worldPosition, out hudPosition);
}
