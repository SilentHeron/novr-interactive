using NOVR.VrUi;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace NOVR.MotionControls;

// NOVR's own look-direction cue (the game's diamond by default) replaces the
// native designator image; its adjusted centre defines the selection ray.
[DefaultExecutionOrder(110)]
internal sealed class TargetAcquisitionCue : MonoBehaviour
{
    private Image? _native;
    private CanvasGroup? _nativeGroup;
    private bool _ownsNativeGroup;
    private float _originalAlpha;
    private GameObject? _view;
    private Canvas? _canvas;
    private CanvasGroup? _group;
    private float _opacity;

    private void LateUpdate()
    {
        var hud = SceneSingleton<CombatHUD>.i;
        var native = hud != null ? hud.targetDesignator : null;
        if (native == null)
            native = null;
        if (!ReferenceEquals(native, _native))
        {
            ReleaseNative();
            _native = native;
            if (native != null)
            {
                var existing = native.GetComponent<CanvasGroup>();
                _ownsNativeGroup = existing == null;
                _nativeGroup = existing != null ? existing : native.gameObject.AddComponent<CanvasGroup>();
                _originalAlpha = _nativeGroup.alpha;
            }
        }
        if (!XRSettings.enabled || NOUIManager.I == null)
        {
            Restore();
            Hide();
            return;
        }
        if (_nativeGroup != null)
            _nativeGroup.alpha = 0;
        // Native weapon states disable the image with landing gear down. Its
        // transform still supplies the aim direction for our independent cue.
        var ready = hud != null && hud.aircraft != null && _native != null && _native.gameObject.activeInHierarchy &&
            CameraStateManager.cameraMode == CameraMode.cockpit && hud.aircraft.cockpit != null && !hud.aircraft.cockpit.IsDetached() &&
            GameManager.flightControlsEnabled && Time.timeScale > 0 && !WristMenu.IsOpen && !CockpitLayout.Active && !DynamicMap.mapMaximized &&
            !CursorManager.GetFlag(CursorFlags.GameMenu) && (GameManager.controlMapper == null || !GameManager.controlMapper.isOpen) &&
            (SceneSingleton<RadialMenuMain>.i == null || !RadialMenuMain.IsInUse());
        var candidate = ready && TargetCueCandidates.Nearby(hud);
        var selecting = ready && (ControllerActions.Instance?.TargetSelecting == true || GameManager.playerInput.GetButton("Select"));
        var show = TargetCueVisibility.Show(ModConfiguration.Instance.TargetCue.Value, ready, candidate, selecting);
        var desired = show ? candidate || selecting ? 1f : .8f : 0;
        _opacity = Mathf.MoveTowards(_opacity, desired, Time.unscaledDeltaTime * 6);
        if (!ready || _opacity <= .001f)
        {
            Hide();
            return;
        }
        var camera = APIBus.CockpitHudCamera;
        if (camera == null)
        {
            Hide();
            return;
        }
        var direction = _native!.transform.position - camera.transform.position;
        if (Vector3.Dot(direction, camera.transform.forward) <= 0)
        {
            Hide();
            return;
        }
        EnsureView(camera);
        _canvas!.worldCamera = camera;
        _group!.alpha = _opacity;
        // GazeRingGraphic applies the same local offset used by GazeCueRay.
        _view!.transform.SetPositionAndRotation(camera.transform.position + camera.transform.forward * GazeCueSettings.ViewDepthMeters, camera.transform.rotation);
        _view.SetActive(true);
    }
    private void EnsureView(Camera camera)
    {
        if (_view != null)
            return;
        _view = new GameObject("NOVR contextual target cue", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        _view.transform.SetParent(transform, false);
        _view.transform.localScale = Vector3.one * GazeCueSettings.CanvasScale;
        _canvas = _view.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.WorldSpace;
        _canvas.worldCamera = camera;
        _canvas.overrideSorting = true;
        _canvas.sortingOrder = 180;
        _group = _view.GetComponent<CanvasGroup>();
        _group.blocksRaycasts = false;
        GazeRingGraphic.Create(_view.transform);
        LayerHelper.SetLayerRecursive(_view.transform, LayerHelper.GetVrUiLayer());
    }
    private void Restore()
    {
        if (_nativeGroup != null)
            _nativeGroup.alpha = _originalAlpha;
    }
    private void ReleaseNative()
    {
        Restore();
        if (_ownsNativeGroup && _nativeGroup != null)
            Destroy(_nativeGroup);
        _ownsNativeGroup = false;
        _nativeGroup = null;
        _native = null;
    }
    private void Hide()
    {
        if (_view != null)
            _view.SetActive(false);
    }
    private void OnDisable()
    {
        ReleaseNative();
        Hide();
    }
    private void OnDestroy()
    {
        OnDisable();
        if (_view != null)
            Destroy(_view);
    }
}
