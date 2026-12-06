using System;
using NOVR.VrCamera;
using NOVR.VrTogglers;
using NOVR.VrUi;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

namespace NOVR;

public class Core : MonoBehaviour
{
    private static Core? _instance;

    private bool _quitting;

    private NOVRHeadsetData? _headsetData;
    private NOUIManager? _vrUi;
    private VrTogglerManager? _vrTogglerManager;
    private Action? _beforeQuit;
    private readonly VrStartRetry _vrRetry = new();
    private VrStartNotice? _vrNotice;
    private bool _vrStartupBlocked;

    private Aircraft? _aircraft;

    public static void Create()
    {
        if (_instance != null)
            return;
        var root = new GameObject("NOVR")
        {
            hideFlags = HideFlags.DontUnloadUnusedAsset
        };
        _instance = root.AddComponent<Core>();
    }

    private void Awake()
    {
        _instance = this;
        gameObject.hideFlags |= HideFlags.DontUnloadUnusedAsset;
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
        Compatibility.ThirdPartyModBridges.Install();
    }

    private void OnApplicationQuit()
    {
        _quitting = true;
        ShutdownVr();
        NOVRPlugin.ConfigSaves?.Flush(always: true);
    }

    private void OnDestroy()
    {
        if (ReferenceEquals(_instance, this))
            _instance = null;
        ShutdownVr();
        if (_quitting)
            return;
        NOVRPlugin.ConfigSaves?.Flush();
        Debug.Log("NOVR has been destroyed. This shouldn't have happened. Recreating...");

        Create();
    }

    private void Start()
    {
        Compatibility.ThirdPartyModBridges.Install();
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
        Rendering.VrFramePacing.Sync(false);
    }

    private void Update()
    {
        NOVRPlugin.ConfigSaves?.Tick(Time.unscaledTime);
        if (_vrTogglerManager == null || _vrTogglerManager.IsVrEnabled || _vrStartupBlocked)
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
            _vrStartupBlocked = false;
            Rendering.VrFramePacing.Sync(XRSettings.enabled);
            if (_vrNotice != null && _vrNotice.enabled)
                Debug.Log("[NOVR] VR started.");
            _vrRetry.Succeeded();
            if (_vrNotice != null)
                _vrNotice.Hide();
            return;
        }
        if (Application.platform == RuntimePlatform.WindowsPlayer &&
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 &&
            SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
        {
            _vrStartupBlocked = true;
            var apiReason = "Game is running on " + SystemInfo.graphicsDeviceType +
                            " instead of Direct3D 11. Restart with -force-d3d11 (or launch through Steam without -force-vulkan / -force-d3d12).";
            Debug.LogWarning("[NOVR] VR did not start: " + apiReason);
            if (_vrNotice != null)
                _vrNotice.Show(apiReason, -1f, retryable: false);
            return;
        }
        if (_vrTogglerManager.IsFatalSetupFailure)
        {
            _vrStartupBlocked = true;
            var setupReason = _vrTogglerManager.LastFailure ?? "NOVR's OpenXR runtime files are missing or mismatched.";
            if (_vrTogglerManager.LastException != null)
                Debug.LogError("[NOVR] VR did not start: " + setupReason + "\n" + _vrTogglerManager.LastException);
            else
                Debug.LogWarning("[NOVR] VR did not start: " + setupReason);
            if (_vrNotice != null)
                _vrNotice.Show(setupReason, -1f, retryable: false);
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
