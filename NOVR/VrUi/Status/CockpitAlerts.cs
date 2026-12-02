using System.Collections.Generic;
using HarmonyLib;
using NOVR.MotionControls;
using NOVR.VrUi.HarmonyPatches;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

namespace NOVR.VrUi.SpecialBehavior;

// A presentation-only view of native detections. Never disables ThreatList,
// MessageUI, KillDisplay or RadarWarning: those own sounds, expiry and gameplay.
[DefaultExecutionOrder(120)]
internal sealed partial class CockpitAlerts : MonoBehaviour
{
    private static readonly AccessTools.FieldRef<ThreatList, Dictionary<PersistentID, ThreatItem>> Items = AccessTools.FieldRefAccess<ThreatList, Dictionary<PersistentID, ThreatItem>>("itemLookup");
    private static readonly AccessTools.FieldRef<ThreatItem, Missile> MissileOf = AccessTools.FieldRefAccess<ThreatItem, Missile>("missile");
    private static readonly AccessTools.FieldRef<MessageUI, TextMeshProUGUI> FeedOf = AccessTools.FieldRefAccess<MessageUI, TextMeshProUGUI>("killFeedText");
    private static readonly AccessTools.FieldRef<MessageUI, TextMeshProUGUI> MissionOf = AccessTools.FieldRefAccess<MessageUI, TextMeshProUGUI>("messageText");
    private static readonly AccessTools.FieldRef<MessageUI, ChatBox> ChatOf = AccessTools.FieldRefAccess<MessageUI, ChatBox>("chat");
    private static readonly AccessTools.FieldRef<MessageUI, Image> BackgroundOf = AccessTools.FieldRefAccess<MessageUI, Image>("backgroundImage");
    private static readonly AccessTools.FieldRef<KillDisplay, TextMeshProUGUI> RewardOf = AccessTools.FieldRefAccess<KillDisplay, TextMeshProUGUI>("killText");
    private static readonly AccessTools.FieldRef<KillDisplay, TextMeshProUGUI> RankOf = AccessTools.FieldRefAccess<KillDisplay, TextMeshProUGUI>("rankText");
    private static readonly AccessTools.FieldRef<KillDisplay, Image> RankBackground = AccessTools.FieldRefAccess<KillDisplay, Image>("rankBackground");
    private sealed class Signal
    {
        internal Unit Source = null!;
        internal bool Jam;
        internal Vector3 Direction;
        internal float Expires;
    }

    internal static CockpitAlerts? Instance
    {
        get; private set;
    }
    // Existing notch/backplate callers need to know whether the missile list
    // was actually replaced, not merely whether some other widget is running.
    internal static bool Active => Instance is { } self && self.Replaces("threats", self._missileRoot);
    internal static bool ReplacesEw => Instance is { } self && self.Replaces("ew", self._root);
    internal static bool InRecovery => Instance?._recovering == true;
    private Aircraft? _aircraft;
    private ThreatList? _list;
    private HudCanvasGroupLease? _listHide;
    private HudGraphicVisibilityLease? _rankHide;
    private Image? _rankBackground;
    private MessageUI? _messages;
    private Image? _messageBackground;
    private HudGraphicVisibilityLease? _messageBackgroundHide;
    private CockpitNotificationMirror? _feed, _mission, _reward, _rank;
    private readonly List<Signal> _signals = new();
    private readonly List<ThreatItem> _missiles = new();
    private readonly List<Text> _pins = new();
    private readonly List<Text> _rows = new();
    private GameObject? _root, _threatRoot, _missileRoot;
    private Transform? _feedRoot;
    private Image? _feedBackplate, _missileBackplate;
    private Text? _heading, _missileHeading;
    private bool _active;
    private bool _hadCockpit, _recovering;
    private FlightHud? _sessionHud;
    private CockpitFeedMode _feedMode;
    private HudWidgetPose _feedPose = HudWidgetProfiles.FactoryDefaults["feed"];
    private float _nextRead, _nextFind;
    private static readonly Color MissileColor = new(1f, .34f, .20f);
    private static readonly Color RadarColor = new(1f, .74f, .25f);
    private static readonly Color JamColor = new(.45f, .85f, 1f);
    private CockpitAlertSettings Settings => ModConfiguration.Instance.CockpitAlerts;

    private void Awake() => Instance = this;
    private void OnEnable() => Application.onBeforeRender += Place;

    internal static void Record(Aircraft aircraft, Unit source, bool jam)
    {
        var self = Instance;
        if (self == null || aircraft == null || source == null || !GameManager.GetLocalAircraft(out var local) || local != aircraft)
            return;
        self.SetAircraft(aircraft);
        Signal? signal = null;
        foreach (var candidate in self._signals)
            if (candidate.Source == source && candidate.Jam == jam)
            {
                signal = candidate;
                break;
            }
        if (signal == null)
        {
            // Bound memory and geometry even in missions with many emitters.
            if (self._signals.Count >= 24)
                self._signals.RemoveAt(0);
            signal = new Signal { Source = source, Jam = jam };
            self._signals.Add(signal);
        }
        // Radar bearing is sampled only when the game reports a detection.
        signal.Direction = (source.transform.position - aircraft.transform.position).normalized;
        signal.Expires = Time.timeSinceLevelLoad + (jam ? 1f : 4f);
    }

    private void SetAircraft(Aircraft? aircraft)
    {
        if (aircraft == null)
            aircraft = null;
        if (ReferenceEquals(_aircraft, aircraft))
            return;
        // MessageUI survives aircraft destruction and respawn. Keep its leases
        // and copies alive so a crash cannot reveal the old flat feed for a frame.
        _signals.Clear();
        _missiles.Clear();
        if (_missileRoot != null)
            _missileRoot.SetActive(false);
        foreach (var row in _rows)
            row.text = "";
        _aircraft = aircraft;
        _nextRead = _nextFind = 0;
    }

    private bool Ready() => Settings.Enabled.Value && XRSettings.enabled && _aircraft != null && !LostCockpit(_aircraft) &&
        _aircraft.cockpit != null && !_aircraft.cockpit.IsDetached() &&
        CameraStateManager.cameraMode == CameraMode.cockpit && GameManager.flightControlsEnabled &&
        NOUIManager.I != null && APIBus.MainCamera != null &&
        SceneSingleton<CameraStateManager>.i?.followingUnit == _aircraft &&
        Time.timeScale > 0 && !PlayerSettings.cinematicMode && !DynamicMap.mapMaximized && !CursorManager.GetFlag(CursorFlags.GameMenu) &&
        !NativeRadialMenuState.IsBlockingInput &&
        (GameManager.controlMapper == null || !GameManager.controlMapper.isOpen);

    private void LateUpdate()
    {
        GameManager.GetLocalAircraft(out var aircraft);
        SetAircraft(aircraft);
        var wasActive = _active;
        _active = Ready();
        if (wasActive && !_active)
            ThreatItemNotchDirectionPatch.RestoreCompactIndicators();
        var playing = GameManager.gameState == GameState.SinglePlayer || GameManager.gameState == GameState.Multiplayer;
        var hud = SceneSingleton<FlightHud>.i;
        if (hud == null)
            hud = null;
        if (!playing || !XRSettings.enabled || !ReferenceEquals(hud, _sessionHud))
            _hadCockpit = false;
        _sessionHud = hud;
        if (!playing || !XRSettings.enabled)
            ReleaseSources();
        var lostCockpit = LostCockpit(_aircraft);
        if (playing && XRSettings.enabled && !lostCockpit && CameraStateManager.cameraMode == CameraMode.cockpit)
            _hadCockpit = true;
        _recovering = XRSettings.enabled && playing && _hadCockpit && lostCockpit;
        // Joining as a spectator need not visit a cockpit first. Own the native
        // feed in external views even while a map/menu hides our presentation.
        var spectatorReady = NOUIManager.I != null && APIBus.CockpitHudCamera != null &&
            SceneSingleton<CameraStateManager>.i != null &&
            CameraStateManager.cameraMode is CameraMode.orbit or CameraMode.free or CameraMode.chase or CameraMode.tv;
        CockpitStatusSources.RefreshInstructions();
        if (_active || (_hadCockpit || spectatorReady) && playing && XRSettings.enabled && (Settings.Enabled.Value || _recovering) && NOUIManager.I != null)
        {
            EnsureUi();
            if (Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 1;
                FindSources();
            }
            if (_active && Time.unscaledTime >= _nextRead)
            {
                _nextRead = Time.unscaledTime + .1f;
                RefreshThreats();
            }
        }
        if (CockpitHudWidgets.CurrentAircraft == _aircraft && CockpitHudWidgets.Owns("feed") && CockpitHudWidgets.Instance != null)
            _feedPose = CockpitHudWidgets.Instance.GetCockpitPose("feed");
        var chat = _messages != null ? ChatOf(_messages) : null;
        var chatOpen = chat != null && chat.gameObject.activeSelf;
        var unobstructed = NOUIManager.I != null && APIBus.MainCamera != null &&
            !PlayerSettings.cinematicMode && !DynamicMap.mapMaximized && !CursorManager.GetFlag(CursorFlags.GameMenu) && !chatOpen &&
            !NativeRadialMenuState.IsBlockingInput &&
            (GameManager.controlMapper == null || !GameManager.controlMapper.isOpen);
        _feedMode = CockpitFeedPresentation.Choose((Settings.Enabled.Value || _recovering) && XRSettings.enabled, playing, unobstructed,
            _active, _hadCockpit, lostCockpit, spectatorReady);
        Place();
        var hasThreats = _missiles.Count > 0;
        var hasEw = hasThreats || _signals.Count > 0;
        var recovery = _feedMode is CockpitFeedMode.Recovery or CockpitFeedMode.Spectator;
        var feedVisible = _feedMode == CockpitFeedMode.Cockpit ? WidgetVisible("feed") : recovery && _feedPose.Visible;
        // Ownership, not whether there is currently text, controls the source.
        // Hiding the widget must never bring back its old vanilla duplicate.
        var suppressNativeFeed = CockpitFeedPresentation.SuppressNative(
            (Settings.Enabled.Value || _recovering) && XRSettings.enabled, playing, _hadCockpit, spectatorReady);
        var feedOpacity = recovery ? _feedPose.Opacity : 1;
        var feedTextScale = recovery ? _feedPose.TextScale : CockpitHudWidgets.GetTextScale("feed");
        if (_root != null)
            _root.SetActive(WidgetVisible("ew") && hasEw);
        if (_missileRoot != null)
            _missileRoot.SetActive(WidgetVisible("threats") && hasThreats);
        if (_feedRoot != null)
            _feedRoot.gameObject.SetActive(feedVisible);
        if (Active)
            _listHide?.Apply(0);
        else
            _listHide?.Restore();
        _feed?.Refresh(feedVisible, Settings.Feed.Value, true, feedOpacity, suppressNativeFeed, feedTextScale);
        // Typing/expanded chat keeps its native history and input presentation.
        // Outside chat, mirror only the latest two live mission-message lines.
        _mission?.Refresh(feedVisible && !chatOpen, true, false, feedOpacity, suppressNativeFeed && !chatOpen, feedTextScale);
        _reward?.Refresh(feedVisible, true, false, feedOpacity, suppressNativeFeed, feedTextScale);
        _rank?.Refresh(feedVisible, true, false, feedOpacity, suppressNativeFeed, feedTextScale);
        var hasFeed = _feed?.Visible == true || _mission?.Visible == true || _reward?.Visible == true || _rank?.Visible == true;
        if (suppressNativeFeed)
            _rankHide?.Apply();
        else
            _rankHide?.Restore();
        if (_messageBackgroundHide != null && _messages != null)
        {
            if (suppressNativeFeed && !chatOpen)
                _messageBackgroundHide.Apply();
            else
                _messageBackgroundHide.Restore();
        }
        if (_feedBackplate != null)
        {
            _feedBackplate.enabled = feedVisible && hasFeed && (recovery || !CockpitHudWidgets.Owns("feed"));
            _feedBackplate.color = new Color(.015f, .025f, .03f, recovery ? _feedPose.Background : .12f);
        }
        if (_missileBackplate != null)
            _missileBackplate.enabled = !CockpitHudWidgets.Owns("threats");
        if (_heading != null)
            _heading.enabled = CockpitHudWidgets.Editing;
        if (_missileHeading != null)
            _missileHeading.enabled = CockpitHudWidgets.Editing;
        CockpitHudWidgets.SetHasContent("threats", _active && hasThreats);
        CockpitHudWidgets.SetHasContent("ew", _active && hasEw);
        CockpitHudWidgets.SetHasContent("feed", _active && hasFeed);
    }

    internal static bool LostCockpit(Aircraft? aircraft)
    {
        if (aircraft == null || aircraft.disabled || aircraft.HasEjected() || aircraft.cockpit == null || aircraft.cockpit.IsDetached() || aircraft.pilots == null)
            return true;
        foreach (var pilot in aircraft.pilots)
            if (pilot != null && !pilot.dead && !pilot.ejected)
                return false;
        return true;
    }

    private bool WidgetVisible(string id) => _active &&
        (!CockpitHudWidgets.Owns(id) || CockpitHudWidgets.CurrentAircraft == _aircraft && CockpitHudWidgets.IsVisible(id));

    private bool Replaces(string id, GameObject? root) => WidgetVisible(id) && root != null && root.activeInHierarchy;

    private void FindSources()
    {
        var flightHud = SceneSingleton<FlightHud>.i;
        var list = flightHud != null ? flightHud.GetComponentInChildren<ThreatList>(true) : null;
        if (list == null)
            list = null;
        if (!ReferenceEquals(_list, list))
        {
            _listHide?.Release();
            _list = list;
            _listHide = list != null ? new HudCanvasGroupLease(list.gameObject) : null;
        }
        var messages = SceneSingleton<MessageUI>.i;
        if (messages == null)
            messages = null;
        _messages = messages;
        var messageBackground = messages != null ? BackgroundOf(messages) : null;
        if (messageBackground == null)
            messageBackground = null;
        if (!ReferenceEquals(_messageBackground, messageBackground))
        {
            _messageBackgroundHide?.Release();
            _messageBackground = messageBackground;
            _messageBackgroundHide = messageBackground != null ? new HudGraphicVisibilityLease(messageBackground) : null;
        }
        var source = messages != null ? FeedOf(messages) : null;
        if (source == null)
            source = null;
        if (!ReferenceEquals(_feed?.Source, source))
        {
            _feed?.Release();
            _feed = source == null ? null : new CockpitNotificationMirror(source, _feedRoot!, new Vector2(0, 53), new Vector2(480, 96), CockpitTextPresentation.FeedFontSize, true);
        }
        var mission = messages != null ? MissionOf(messages) : null;
        if (mission == null)
            mission = null;
        if (!ReferenceEquals(_mission?.Source, mission))
        {
            _mission?.Release();
            _mission = mission == null ? null : new CockpitNotificationMirror(mission, _feedRoot!, new Vector2(0, -54), new Vector2(480, 84), 22);
        }
        var kills = SceneSingleton<KillDisplay>.i;
        var reward = kills != null ? RewardOf(kills) : null;
        if (reward == null)
            reward = null;
        if (!ReferenceEquals(_reward?.Source, reward))
        {
            _reward?.Release();
            _reward = reward == null ? null : new CockpitNotificationMirror(reward, _feedRoot!, new Vector2(0, 126), new Vector2(480, 48), 24);
        }
        var rank = kills != null ? RankOf(kills) : null;
        if (rank == null)
            rank = null;
        if (!ReferenceEquals(_rank?.Source, rank))
        {
            _rank?.Release();
            _rank = rank == null ? null : new CockpitNotificationMirror(rank, _feedRoot!, new Vector2(0, -126), new Vector2(480, 48), 22);
        }
        var background = kills != null ? RankBackground(kills) : null;
        if (background == null)
            background = null;
        if (!ReferenceEquals(_rankBackground, background))
        {
            _rankHide?.Release();
            _rankBackground = background;
            _rankHide = background == null ? null : new HudGraphicVisibilityLease(background);
        }
    }

    private void Place()
    {
        if (_feedMode is CockpitFeedMode.Recovery or CockpitFeedMode.Spectator)
            PlaceRecoveryFeed();
        if (!_active || _root == null || _aircraft == null || _aircraft.cockpitViewPoint == null)
            return;
        var gameCamera = APIBus.MainCamera;
        var hudCamera = APIBus.CockpitHudCamera;
        if (gameCamera == null || hudCamera == null || NOUIManager.I == null)
            return;
        var gameRoot = gameCamera.transform.parent;
        var uiRoot = hudCamera.transform.parent;
        if (gameRoot == null || uiRoot == null)
            return;
        var ewOwned = AttachWidget("ew", _root.transform, new Vector2(260, 260));
        var threatsOwned = AttachWidget("threats", _missileRoot!.transform, new Vector2(520, 200));
        var feedOwned = AttachWidget("feed", _feedRoot!, new Vector2(520, 300));
        var eye = _aircraft.cockpitViewPoint;
        // Same cockpit-to-UI-space conversion as the dashboard. Physical leaning,
        // head turns and saved seat shifts do not drag the overlay around.
        if (!ewOwned)
        {
            var position = CockpitWidgetSpace.ToWorld(eye.position, eye.rotation, new Vector3(-.30f, Settings.Height.Value, 1.4f));
            _root.transform.SetPositionAndRotation(uiRoot.TransformPoint(gameRoot.InverseTransformPoint(position)),
                uiRoot.rotation * Quaternion.Inverse(gameRoot.rotation) * eye.rotation);
            _root.transform.localScale = Vector3.one * (.00085f * Settings.Scale.Value);
        }
        // Other aircraft retain the factory-seat reference; without a fitted
        // coaming profile, place the two feeds below the forward eye line.
        if (!threatsOwned)
            PlaceWindow(_missileRoot!.transform, CockpitWidgetSpace.ToWorld(eye.position, eye.rotation, new Vector3(-.30f, Settings.Height.Value + .18f, 1.4f)),
            eye.rotation * Quaternion.Euler(5, -12, 0), .0007f, gameRoot, uiRoot);
        if (!feedOwned)
            PlaceWindow(_feedRoot!, CockpitWidgetSpace.ToWorld(eye.position, eye.rotation, new Vector3(.30f, Settings.Height.Value + .18f, 1.4f)),
            eye.rotation * Quaternion.Euler(5, 12, 0), .0007f, gameRoot, uiRoot);
    }

    private void PlaceRecoveryFeed()
    {
        if (_feedRoot == null || NOUIManager.I == null)
            return;
        var camera = APIBus.CockpitHudCamera;
        if (camera == null)
            return;
        if (_feedRoot.parent != transform)
            _feedRoot.SetParent(transform, false);
        // Spectator/crash views use a readable below-left panel rather than an
        // arbitrary previous aircraft's physical widget size or placement.
        var placement = CockpitFeedPresentation.ViewPlacement(Settings.Scale.Value);
        _feedRoot.SetPositionAndRotation(camera.transform.TransformPoint(new Vector3(placement.x, placement.y, placement.z)), camera.transform.rotation);
        _feedRoot.localScale = Vector3.one * placement.scale;
        var canvas = _feedRoot.GetComponent<Canvas>();
        if (canvas != null)
            canvas.worldCamera = camera;
    }

    private bool AttachWidget(string id, Transform window, Vector2 dimensions)
    {
        if (CockpitHudWidgets.CurrentAircraft == _aircraft && CockpitHudWidgets.TryGetContent(id, out var content))
        {
            if (window.parent != content)
                window.SetParent(content, false);
            var rect = (RectTransform)window;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.sizeDelta = dimensions;
            var scale = Mathf.Min(content.rect.width / dimensions.x, content.rect.height / dimensions.y);
            window.localPosition = Vector3.zero;
            window.localRotation = Quaternion.identity;
            window.localScale = Vector3.one * scale;
            return true;
        }
        if (window.parent != transform)
            window.SetParent(transform, false);
        return false;
    }

    // Called by the widget manager before destroying its content slots. Alert
    // views belong to this component and must not be destroyed with a layout.
    internal static void ReleaseWidgetParents()
    {
        var self = Instance;
        if (self == null)
            return;
        foreach (var root in new[] { self._root?.transform, self._missileRoot?.transform, self._feedRoot })
            if (root != null)
            {
                root.SetParent(self.transform, false);
                root.gameObject.SetActive(false);
            }
        self._active = false;
        self._listHide?.Restore();
        // LateUpdate chooses recovery or native presentation before rendering.
        // Do not reveal native feed sources during the widget teardown itself.
        ThreatItemNotchDirectionPatch.RestoreCompactIndicators();
    }

    private void PlaceWindow(Transform window, Vector3 position, Quaternion rotation, float scale, Transform gameRoot, Transform uiRoot)
    {
        window.SetPositionAndRotation(uiRoot.TransformPoint(gameRoot.InverseTransformPoint(position)),
            uiRoot.rotation * Quaternion.Inverse(gameRoot.rotation) * rotation);
        window.localScale = Vector3.one * (scale * Settings.Scale.Value);
    }

    private void EnsureUi()
    {
        if (_root != null)
            return;
        _root = new GameObject("NOVR frameless cockpit alerts", typeof(RectTransform), typeof(Canvas));
        _root.transform.SetParent(transform, false);
        ((RectTransform)_root.transform).sizeDelta = new Vector2(260, 260);
        var canvas = _root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = APIBus.CockpitHudCamera;
        var group = _root.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        _threatRoot = new GameObject("Threat scope", typeof(RectTransform));
        _threatRoot.transform.SetParent(_root.transform, false);
        _missileRoot = CreateWindow("NOVR incoming missile window", out _missileBackplate);
        _feedRoot = CreateWindow("NOVR notifications window", out _feedBackplate, 300).transform;
        _missileHeading = Label(_missileRoot.transform, "", new Vector2(0, 69), new Vector2(480, 32), 24);
        _missileHeading.alignment = TextAnchor.MiddleLeft;
        for (var i = 0; i < 36; i++)
        {
            var angle = i * Mathf.PI * 2 / 36;
            var tick = new GameObject("Bearing tick", typeof(RectTransform), typeof(Image));
            tick.transform.SetParent(_threatRoot.transform, false);
            var rect = (RectTransform)tick.transform;
            rect.anchoredPosition = new Vector2(Mathf.Sin(angle) * 58, Mathf.Cos(angle) * 58);
            rect.sizeDelta = new Vector2(1, i % 9 == 0 ? 9 : 3);
            rect.localRotation = Quaternion.Euler(0, 0, -angle * Mathf.Rad2Deg);
            var image = tick.GetComponent<Image>();
            image.raycastTarget = false;
            image.color = new Color(.55f, .7f, .72f, .45f);
        }
        Label(_threatRoot.transform, "12", new Vector2(0, 85), new Vector2(40, 25), 16);
        Label(_threatRoot.transform, "6", new Vector2(0, -85), new Vector2(40, 25), 16);
        Label(_threatRoot.transform, "9", new Vector2(-94, 0), new Vector2(30, 25), 16);
        Label(_threatRoot.transform, "3", new Vector2(94, 0), new Vector2(30, 25), 16);
        Label(_threatRoot.transform, "▲", Vector2.zero, new Vector2(30, 30), 20);
        _heading = Label(_threatRoot.transform, "", new Vector2(0, 116), new Vector2(240, 24), 17);
        for (var i = 0; i < 4; i++)
        {
            var row = i < 3
                ? Label(_missileRoot.transform, "", new Vector2(0, 29 - i * 51), new Vector2(480, 48), 20)
                : Label(_threatRoot.transform, "", new Vector2(0, -116), new Vector2(240, 24), 15);
            row.alignment = i < 3 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
            _rows.Add(row);
        }
        for (var i = 0; i < 40; i++)
            _pins.Add(Label(_threatRoot.transform, "", Vector2.zero, new Vector2(24, 24), 20));
        LayerHelper.SetLayerRecursive(_root.transform, LayerHelper.GetVrUiLayer());
        LayerHelper.SetLayerRecursive(_missileRoot.transform, LayerHelper.GetVrUiLayer());
    }
    private GameObject CreateWindow(string name, out Image backplate, float height = 200)
    {
        var window = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
        window.transform.SetParent(transform, false);
        ((RectTransform)window.transform).sizeDelta = new Vector2(520, height);
        var canvas = window.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = APIBus.CockpitHudCamera;
        var group = window.GetComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;
        // A faint glass-like tint and text shadow retain contrast over sky and
        // terrain, without an opaque panel, border, or controller hit target.
        var background = new GameObject("Transparent backing", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(window.transform, false);
        ((RectTransform)background.transform).sizeDelta = new Vector2(520, height);
        backplate = background.GetComponent<Image>();
        backplate.color = new Color(.015f, .025f, .03f, .12f);
        backplate.raycastTarget = false;
        LayerHelper.SetLayerRecursive(window.transform, LayerHelper.GetVrUiLayer());
        return window;
    }
    private static Text Label(Transform parent, string value, Vector2 position, Vector2 size, int fontSize)
    {
        var go = new GameObject("Alert text", typeof(RectTransform), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        var text = go.GetComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
        text.text = value;
        text.fontSize = fontSize;
        text.supportRichText = false;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.color = new Color(.72f, .82f, .84f);
        text.rectTransform.sizeDelta = size;
        text.rectTransform.anchoredPosition = position;
        var shadow = go.GetComponent<Shadow>();
        shadow.effectColor = new Color(0, 0, 0, .85f);
        shadow.effectDistance = new Vector2(1, -1);
        return text;
    }
    private void ReleaseSources()
    {
        _listHide?.Release();
        _rankHide?.Release();
        _messageBackgroundHide?.Release();
        _feed?.Release();
        _mission?.Release();
        _reward?.Release();
        _rank?.Release();
        _feed = _mission = _reward = _rank = null;
        _list = null;
        _listHide = null;
        _rankHide = null;
        _rankBackground = null;
        _messageBackground = null;
        _messageBackgroundHide = null;
        _messages = null;
        _nextFind = 0;
    }
    private void OnDisable()
    {
        Application.onBeforeRender -= Place;
        _active = _hadCockpit = _recovering = false;
        _sessionHud = null;
        _feedMode = CockpitFeedMode.Native;
        ReleaseSources();
        ThreatItemNotchDirectionPatch.RestoreCompactIndicators();
        if (_root != null)
            _root.SetActive(false);
        if (_missileRoot != null)
            _missileRoot.SetActive(false);
        if (_feedRoot != null)
            _feedRoot.gameObject.SetActive(false);
    }
    private void OnDestroy()
    {
        ReleaseSources();
        if (Instance == this)
            Instance = null;
    }
}
