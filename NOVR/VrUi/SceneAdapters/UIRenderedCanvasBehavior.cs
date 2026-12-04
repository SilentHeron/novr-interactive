using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR.VrUi.SpecialBehavior;

public class UIRenderedCanvasBehavior : MonoBehaviour
{
    private const float LayerSyncIntervalSeconds = 0.25f;
    private static readonly List<Transform> SharedTransforms = new(64);

    private bool _initialized;
    private Canvas? _canvas;
    private float _nextLayerSync;

    protected virtual bool ShouldInitializeCanvas => true;

    public virtual void Awake() => Initialize();

    public virtual void OnEnable() => Initialize();

    protected virtual void Update()
    {
        RefreshCanvasCamera();
        SyncDescendantLayersIfDue();
    }

    private void Initialize()
    {
        if (!ShouldInitializeCanvas)
            return;
        if (!_initialized)
        {
            _initialized = true;
            ApplyVrUiLayerRecursive(transform);
            _nextLayerSync = Time.unscaledTime + LayerSyncIntervalSeconds;
            transform.localPosition = transform.localPosition with
            {
                z = 0
            };
        }
        _canvas = gameObject.GetComponent<Canvas>();
        if (_canvas == null)
            return;
        _canvas.renderMode = RenderMode.WorldSpace;
        _canvas.planeDistance = 1f;
        RefreshCanvasCamera();
    }

    private void RefreshCanvasCamera()
    {
        if (_canvas == null)
            return;
        if (XRSettings.enabled && _canvas.renderMode != RenderMode.WorldSpace)
        {
            _canvas.renderMode = RenderMode.WorldSpace;
            _canvas.overrideSorting = false;
        }
        // The UI manager can arrive after Awake or recreate its camera during
        // a scene change. Rebind without replaying the canvas/layout setup.
        var camera = APIBus.CockpitHudCamera;
        if (!ReferenceEquals(_canvas.worldCamera, camera))
            _canvas.worldCamera = camera;
    }

    private void SyncDescendantLayersIfDue()
    {
        if (!_initialized || !XRSettings.enabled || gameObject.layer != (int)LayerHelper.Layers.VrUi)
            return;
        var now = Time.unscaledTime;
        if (now < _nextLayerSync)
            return;
        _nextLayerSync = now + LayerSyncIntervalSeconds;
        if (_canvas == null && HasManagedVrUiAncestor())
            return;

        SharedTransforms.Clear();
        try
        {
            GetComponentsInChildren(true, SharedTransforms);
            const int vrUiLayer = (int)LayerHelper.Layers.VrUi;
            for (var i = 0; i < SharedTransforms.Count; i++)
            {
                var node = SharedTransforms[i];
                if (node == null)
                    continue;
                var nodeObject = node.gameObject;
                if (ShouldPromoteToVrUiLayer(nodeObject.layer))
                    nodeObject.layer = vrUiLayer;
            }
        }
        finally
        {
            SharedTransforms.Clear();
        }
    }

    private bool HasManagedVrUiAncestor()
    {
        for (var current = transform.parent; current != null; current = current.parent)
        {
            if (current.gameObject.layer == (int)LayerHelper.Layers.VrUi &&
                current.GetComponent<UIRenderedCanvasBehavior>() != null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ShouldPromoteToVrUiLayer(int layer) =>
        layer == (int)LayerHelper.Layers.Default ||
        layer == (int)LayerHelper.Layers.UI ||
        layer == (int)LayerHelper.Layers.HUD;

    private static void ApplyVrUiLayerRecursive(Transform root)
    {
        LayerHelper.SetLayerRecursive(root, LayerHelper.GetVrUiLayer());
    }


    protected static Transform? FindChildStartingWith(Transform parent, string childNamePrefix)
    {
        for (var i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i);
            if (child.name.StartsWith(childNamePrefix, StringComparison.Ordinal))
            {
                return child;
            }

            var nestedChild = FindChildStartingWith(child, childNamePrefix);
            if (nestedChild != null)
            {
                return nestedChild;
            }
        }

        return null;
    }
}
