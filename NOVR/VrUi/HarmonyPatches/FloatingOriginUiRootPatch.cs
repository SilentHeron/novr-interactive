using System.Collections.Generic;
using HarmonyLib;
using NOVR.VrUi.SpecialBehavior;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NOVR.VrUi.HarmonyPatches;

internal static class FloatingOriginUiRootPatch
{
    private const float OriginShiftEpsilonSqr = 0.001f;
    private static readonly List<PositionZeroBehavior> CachedRoots = new();
    private static int _cachedSceneHandle = -1;

    [HarmonyPatch(typeof(global::FloatingOrigin), nameof(global::FloatingOrigin.OriginShift))]
    private static class OriginShiftPatch
    {
        [HarmonyPrefix]
        private static void Prefix(out Vector3 __state)
        {
            __state = global::Datum.originPosition;
        }

        [HarmonyPostfix]
        private static void Postfix(Vector3 __state)
        {
            if ((global::Datum.originPosition - __state).sqrMagnitude <= OriginShiftEpsilonSqr)
            {
                return;
            }

            StabilizePositionZeroUiRoots();
        }

        private static void StabilizePositionZeroUiRoots()
        {
            var activeScene = SceneManager.GetActiveScene();
            if (!activeScene.IsValid())
                return;

            var sceneHandle = activeScene.handle;
            var needsRefresh = sceneHandle != _cachedSceneHandle || CachedRoots.Count == 0;
            if (!needsRefresh)
            {
                for (var i = 0; i < CachedRoots.Count; i++)
                {
                    var behavior = CachedRoots[i];
                    if (behavior == null || behavior.gameObject.scene.handle != sceneHandle)
                    {
                        needsRefresh = true;
                        break;
                    }
                }
            }

            if (needsRefresh)
            {
                CachedRoots.Clear();
                _cachedSceneHandle = sceneHandle;
                var all = Resources.FindObjectsOfTypeAll<PositionZeroBehavior>();
                for (var i = 0; i < all.Length; i++)
                {
                    var behavior = all[i];
                    if (behavior != null && behavior.gameObject.scene.handle == sceneHandle)
                        CachedRoots.Add(behavior);
                }
            }

            for (var i = 0; i < CachedRoots.Count; i++)
            {
                var behavior = CachedRoots[i];
                if (behavior != null)
                    behavior.transform.position = Vector3.zero;
            }
        }
    }
}
