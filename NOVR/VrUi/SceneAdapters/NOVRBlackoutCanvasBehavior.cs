using System;
using UnityEngine;

namespace NOVR.VrUi.SpecialBehavior;

public class NOVRBlackoutCanvasBehavior : MonoBehaviour
{
    private Canvas? _canvas;

    protected virtual void Awake()
    {
        _canvas = gameObject.GetComponent<Canvas>();
        if (_canvas == null)
            throw new Exception($"{typeof(NOVRBlackoutCanvasBehavior)} attached to {typeof(GameObject)} without {typeof(Canvas)} component.");

        ApplyVrUiLayerRecursive(_canvas.transform);
        _canvas.renderMode = RenderMode.WorldSpace;
        _canvas.worldCamera = APIBus.CockpitHudCamera;
        _canvas.planeDistance = 1f;
    }

    private void Update()
    {
        var camera = APIBus.CockpitHudCamera;
        if (camera == null)
            return;

        if (_canvas != null && _canvas.worldCamera != camera)
            _canvas.worldCamera = camera;

        transform.rotation = camera.transform.rotation;
        transform.position = camera.transform.position
                             + camera.transform.forward;
    }

    private static void ApplyVrUiLayerRecursive(Transform root)
    {
        LayerHelper.SetLayerRecursive(root, LayerHelper.GetVrUiLayer());
    }
}
