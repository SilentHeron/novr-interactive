using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace NOVR.Rendering;

// Interleaved half-rate rendering for cockpit off-screen instrument cameras
// (tactical screen on even frames, target camera on odd frames). Cameras are
// suppressed immediately before rendering and restored right after rendering
// (and before any game FixedUpdate/Update) so game scripts always see the true
// camera.enabled state.
[DefaultExecutionOrder(-30000)]
internal sealed class CockpitScreenCadence : MonoBehaviour
{
    private sealed class Entry
    {
        internal readonly Camera Primary;
        internal Camera? Secondary;
        internal int Phase;
        internal bool Warmed;

        internal Entry(Camera primary, Camera? secondary, int phase)
        {
            Primary = primary;
            Secondary = secondary;
            Phase = phase;
        }
    }

    private static readonly List<Entry> Entries = new();
    private static readonly List<Camera> Suppressed = new();
    private static int _lastSkippedFrame = -1000;
    private static int _appliedFrame = -1;

    internal static bool Enabled => ModConfiguration.Current?.HalfRateCockpitScreens.Value == true;
    internal static void SetEnabled(bool enabled) => ModConfiguration.Instance.HalfRateCockpitScreens.Value = enabled;
    // True while half-rate suppression is actively skipping cockpit screen frames.
    internal static bool Active => Time.frameCount - _lastSkippedFrame < 10;

    internal static void TrackTactical(Camera? camera) => Track(camera, null, 0);

    internal static void TrackTarget(Camera? worldCamera, Camera? uiCamera) =>
        Track(worldCamera, ReferenceEquals(uiCamera, worldCamera) ? null : uiCamera, 1);

    private static void Track(Camera? primary, Camera? secondary, int phase)
    {
        if (primary == null)
            return;
        Entry? existing = null;
        for (var i = Entries.Count - 1; i >= 0; i--)
        {
            var entry = Entries[i];
            if (entry.Primary == null)
            {
                Entries.RemoveAt(i);
                continue;
            }
            if (ReferenceEquals(entry.Primary, primary))
                existing = entry;
        }
        if (existing != null)
        {
            existing.Secondary = secondary;
            existing.Phase = phase;
            existing.Warmed = false;
        }
        else
        {
            Entries.Add(new Entry(primary, secondary, phase));
        }
    }

    private void OnEnable()
    {
        Application.onBeforeRender -= BeforeRender;
        Application.onBeforeRender += BeforeRender;
        RenderPipelineManager.endFrameRendering -= AfterFrame;
        RenderPipelineManager.endFrameRendering += AfterFrame;
        _appliedFrame = -1;
    }

    private void FixedUpdate() => Restore();

    private void Update() => Restore();

    private void BeforeRender()
    {
        var frame = Time.frameCount;
        if (_appliedFrame == frame)
            return;
        Restore();
        _appliedFrame = frame;

        if (!Enabled || !XRSettings.enabled ||
            CameraStateManager.cameraMode != CameraMode.cockpit ||
            DynamicMap.mapMaximized)
        {
            ResetWarmthAndPrune();
            return;
        }

        for (var i = Entries.Count - 1; i >= 0; i--)
        {
            var entry = Entries[i];
            var primary = entry.Primary;
            if (primary == null)
            {
                Entries.RemoveAt(i);
                continue;
            }
            if (entry.Secondary == null)
                entry.Secondary = null;

            var target = primary.targetTexture;
            if (!primary.enabled || !primary.gameObject.activeInHierarchy ||
                target == null || !target.IsCreated())
            {
                entry.Warmed = false;
                continue;
            }

            if (!entry.Warmed)
            {
                entry.Warmed = true;
                continue;
            }

            if ((frame & 1) != entry.Phase)
            {
                _lastSkippedFrame = frame;
                Suppress(primary);
                var secondary = entry.Secondary;
                if (secondary != null && secondary.enabled)
                    Suppress(secondary);
            }
        }
    }

    private void AfterFrame(ScriptableRenderContext context, Camera[] cameras) => Restore();

    private static void Suppress(Camera camera)
    {
        camera.enabled = false;
        Suppressed.Add(camera);
    }

    private static void ResetWarmthAndPrune()
    {
        for (var i = Entries.Count - 1; i >= 0; i--)
        {
            var entry = Entries[i];
            if (entry.Primary == null)
                Entries.RemoveAt(i);
            else
                entry.Warmed = false;
        }
    }

    private static void Restore()
    {
        for (var i = 0; i < Suppressed.Count; i++)
        {
            var camera = Suppressed[i];
            if (camera != null)
                camera.enabled = true;
        }
        Suppressed.Clear();
    }

    private void OnDisable()
    {
        Application.onBeforeRender -= BeforeRender;
        RenderPipelineManager.endFrameRendering -= AfterFrame;
        _appliedFrame = -1;
        _lastSkippedFrame = -1000;
        Restore();
        ResetWarmthAndPrune();
    }

    private void OnDestroy() => OnDisable();
}
