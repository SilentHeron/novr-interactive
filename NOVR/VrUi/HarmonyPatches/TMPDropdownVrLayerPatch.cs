using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NOVR.VrUi.HarmonyPatches;

internal static class TMPDropdownVrLayerPatch
{
    private static readonly FieldInfo DropdownField = AccessTools.Field(typeof(TMP_Dropdown), "m_Dropdown");

    [HarmonyPatch(typeof(TMP_Dropdown), nameof(TMP_Dropdown.Show))]
    private static class ShowPatch
    {
        [HarmonyPostfix]
        private static void Postfix(TMP_Dropdown __instance)
        {
            if (__instance == null || !IsInVrLayerHierarchy(__instance.transform))
                return;

            var dropdown = (GameObject)DropdownField.GetValue(__instance);
            if (dropdown == null)
                return;

            LayerHelper.SetLayerRecursive(dropdown.transform, LayerHelper.Layers.VrUi);

            var mask = dropdown.gameObject.GetComponentInChildren<Mask>();
            if (mask)
                mask.enabled = false;

            var sync = dropdown.GetComponent<DropdownVrLayerSync>();
            if (sync == null)
                sync = dropdown.AddComponent<DropdownVrLayerSync>();
            sync.Arm();
        }
    }

    // Mods such as Unrestricted-Weapons inject a search overlay one frame after
    // TMP_Dropdown.Show() builds m_Dropdown. Sweep for a few frames and on any
    // hierarchy change so late Default/UI/HUD children inherit Layer.VrUi.
    internal sealed class DropdownVrLayerSync : MonoBehaviour
    {
        private const int SyncFrameWindow = 6;
        private static readonly List<Transform> SharedNodes = new(32);

        private int _remainingFrames = SyncFrameWindow;

        internal void Arm()
        {
            _remainingFrames = SyncFrameWindow;
            enabled = true;
            PromoteDescendants();
        }

        private void OnTransformChildrenChanged() => Arm();

        private void LateUpdate()
        {
            PromoteDescendants();
            if (--_remainingFrames <= 0)
                enabled = false;
        }

        private void PromoteDescendants()
        {
            SharedNodes.Clear();
            try
            {
                GetComponentsInChildren(true, SharedNodes);
                const int vrUiLayer = (int)LayerHelper.Layers.VrUi;
                for (var i = 0; i < SharedNodes.Count; i++)
                {
                    var node = SharedNodes[i];
                    if (node == null)
                        continue;
                    var nodeObject = node.gameObject;
                    var layer = nodeObject.layer;
                    if (layer == (int)LayerHelper.Layers.Default ||
                        layer == (int)LayerHelper.Layers.UI ||
                        layer == (int)LayerHelper.Layers.HUD)
                    {
                        nodeObject.layer = vrUiLayer;
                    }
                }
            }
            finally
            {
                SharedNodes.Clear();
            }
        }
    }

    private static bool IsInVrLayerHierarchy(Transform transform)
    {
        var vrLayer = LayerHelper.Layers.VrUi;
        while (transform != null)
        {
            if (transform.gameObject.layer == (int)vrLayer)
                return true;

            transform = transform.parent;
        }

        return false;
    }
}
