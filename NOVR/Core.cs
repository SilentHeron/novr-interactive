using System;
using NOVR.VrCamera;
using NOVR.VrTogglers;
using NOVR.VrUi;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace NOVR;

public class Core : MonoBehaviour
{

    private bool _quitting;

    private NOVRHeadsetData? _headsetData;
    private NOUIManager? _vrUi;
    private VrTogglerManager? _vrTogglerManager;
    private Action? _beforeQuit;
    private readonly VrStartRetry _vrRetry = new();
    private VrStartNotice? _vrNotice;

    private Aircraft? _aircraft;

    public static void Create()
    {
        new GameObject("NOVR").AddComponent<Core>();
    }

    private void Awake()
    {
        DontDestroyOnLoad(gameObject);
        gameObject.AddComponent<VrCameraManager>();
        gameObject.AddComponent<VrCameraZoom>();
        gameObject.AddComponent<APIBus>();
        gameObject.AddComponent<MotionControls.CockpitProfiles>();
        gameObject.AddComponent<VrUi.SpecialBehavior.HudElementStyleDriver>();
        gameObject.AddComponent<VrUi.SpecialBehavior.CockpitHudWidgets>();
        gameObject.AddComponent<VrUi.SpecialBehavior.CockpitStatusSources>();
        gameObject.AddComponent<VrUi.SpecialBehavior.VrDamageOverlay>();
        gameObject.AddComponent<VrUi.SpecialBehavior.CockpitMapWidget>();
        gameObject.AddComponent<VrUi.SpecialBehavior.CockpitMapInteraction>();
        gameObject.AddComponent<VrUi.SpecialBehavior.MapStickHints>();
        gameObject.AddComponent<VrCamera.AircraftWalkaround>();
        gameObject.AddComponent<VrUi.Controllers.MenuControllerModels>();
        gameObject.AddComponent<MotionControls.CockpitLayout>();
        gameObject.AddComponent<MotionControls.MotionFlightController>();
        gameObject.AddComponent<MotionControls.HelmetNightVision>();
        gameObject.AddComponent<MotionControls.PilotHandVisuals>();
        gameObject.AddComponent<MotionControls.PilotHandUiDepth>();
        gameObject.AddComponent<MotionControls.FlightControlUiDepth>();
        gameObject.AddComponent<Comfort.SeatClearance>();
        gameObject.AddComponent<VrUi.SpecialBehavior.CockpitWidgetDepthMaterials>();
        gameObject.AddComponent<MotionControls.InteractionAudio>();
        gameObject.AddComponent<MotionControls.ControllerActions>();
        gameObject.AddComponent<MotionControls.NativeHandOptionWheel>();
        gameObject.AddComponent<MotionControls.TargetAcquisitionCue>();
        gameObject.AddComponent<MotionControls.PcVrCapabilities>();
        gameObject.AddComponent<Rendering.FixedFoveationRuntime>();
        gameObject.AddComponent<Rendering.VrImageQuality>();
        gameObject.AddComponent<Rendering.CockpitScreenCadence>();
        gameObject.AddComponent<VrUi.WristMenu>();
    }

    private void OnApplicationQuit()
    {
        _quitting = true;
        ShutdownVr();
        NOVRPlugin.ConfigSaves?.Flush(always: true);
    }

    private void OnDestroy()
    {
        ShutdownVr();
        if (_quitting)
            return;
        NOVRPlugin.ConfigSaves?.Flush();
        Debug.Log("NOVR has been destroyed. This shouldn't have happened. Recreating...");

        Create();
    }

    private void Start()
    {
        _headsetData = NOVRBehaviour.Create<NOVRHeadsetData>(transform);
        _vrUi = NOVRBehaviour.Create<NOUIManager>(transform);
        _vrNotice = gameObject.AddComponent<VrStartNotice>();
        _vrTogglerManager = new VrTogglerManager();
        _beforeQuit = ShutdownVr;
        Compatibility.VrModeRestart.BeforeQuit = _beforeQuit;
        ReportVrStart();
    }

    private void ShutdownVr()
    {
        if (_beforeQuit != null && ReferenceEquals(Compatibility.VrModeRestart.BeforeQuit, _beforeQuit))
            Compatibility.VrModeRestart.BeforeQuit = null;
        var manager = _vrTogglerManager;
        _vrTogglerManager = null;
        if (manager != null && !manager.TryDisable())
            Debug.LogWarning("[NOVR] Could not cleanly shut down VR: " + (manager.LastFailure ?? "unknown error."));
    }

    private void Update()
    {
        NOVRPlugin.ConfigSaves?.Tick(Time.unscaledTime);
        if (_vrTogglerManager == null || _vrTogglerManager.IsVrEnabled)
            return;
        var now = Time.unscaledTime;
        // A headset that was still waking up gets a few automatic attempts;
        // after that the key leaves the timing to the player.
        if (_vrRetry.Due(now) || Keyboard.current?.f11Key.wasPressedThisFrame == true)
        {
            _vrTogglerManager.TryEnable();
            ReportVrStart();
        }
        else if (_vrNotice != null)
            _vrNotice.SecondsUntilRetry = _vrRetry.SecondsUntilRetry(now);
    }

    private void ReportVrStart()
    {
        if (_vrTogglerManager == null)
            return;
        if (_vrTogglerManager.IsVrEnabled)
        {
            if (_vrNotice != null && _vrNotice.enabled)
                Debug.Log("[NOVR] VR started.");
            _vrRetry.Succeeded();
            if (_vrNotice != null)
                _vrNotice.Hide();
            return;
        }
        var now = Time.unscaledTime;
        _vrRetry.Failed(now);
        var reason = _vrTogglerManager.LastFailure ?? "The VR runtime did not start.";
        Debug.LogWarning("[NOVR] VR did not start: " + reason + (_vrRetry.WaitingToRetry
            ? " Trying again in " + _vrRetry.SecondsUntilRetry(now).ToString("0") + " s."
            : " Press F11 to try again, or use Restart without VR on the desktop window (launch option: -novr-flat)."));
        if (_vrNotice != null)
            _vrNotice.Show(reason, _vrRetry.SecondsUntilRetry(now));
    }

    private void FixedUpdate()
    {
        var previousAircraft = _aircraft;
        GameManager.GetLocalAircraft(out _aircraft);
        if (_aircraft != previousAircraft)
            NOVRHeadsetData.CalibrateTranslation();
    }

}
