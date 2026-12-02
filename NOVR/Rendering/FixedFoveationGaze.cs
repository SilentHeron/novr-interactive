using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.OpenXR;

namespace NOVR.Rendering;

internal sealed partial class FixedFoveationRuntime
{
    private readonly NovrEyeGazeReadState[] _eyeGazeState = { NovrEyeGazeReadState.Unavailable, NovrEyeGazeReadState.Unavailable };
    private readonly int[] _eyeGazeFrame = { -1, -1 };
    private int _asymmetricGazeFailureFrame = -1;
    private bool _gazeReadWarning;
    private readonly FoveationGazeStabilizer _gazeStabilizer = new();

    private void ResetGazeTracking()
    {
        _eyeGazeState[0] = _eyeGazeState[1] = NovrEyeGazeReadState.Unavailable;
        _eyeGazeFrame[0] = _eyeGazeFrame[1] = -1;
        _asymmetricGazeFailureFrame = -1;
        _gazeStabilizer.Reset();
    }

    private bool TryGetRecentGazeState(out NovrEyeGazeReadState state)
    {
        var latest = Math.Max(_eyeGazeFrame[0], _eyeGazeFrame[1]);
        if (latest < 0 || Time.frameCount - latest > 1)
        {
            state = NovrEyeGazeReadState.Unavailable;
            return false;
        }
        // Any eye that rendered on the latest frame and failed gaze drives the
        // reported state so a single-eye fallback is never masked by the other.
        for (var eye = 0; eye < 2; eye++)
        {
            if (_eyeGazeFrame[eye] == latest && _eyeGazeState[eye] != NovrEyeGazeReadState.Tracked)
            {
                state = _eyeGazeState[eye];
                return true;
            }
        }
        state = NovrEyeGazeReadState.Tracked;
        return true;
    }

    private FixedFoveationLevel CurrentRenderLevel => FixedFoveationPolicy.WithGazeFallback(_level,
        ModConfiguration.Instance.FixedFoveation.UseEyeTracking.Value,
        TryGetRecentGazeState(out var state) && state == NovrEyeGazeReadState.Tracked);

    private FixedFoveationLevel RenderLevelForEye(int eye)
    {
        var now = Time.frameCount;
        var other = 1 - eye;
        var thisTracked = eye >= 0 && eye <= 1 && _eyeGazeFrame[eye] == now && _eyeGazeState[eye] == NovrEyeGazeReadState.Tracked;
        var otherFailedSameFrame = other >= 0 && other <= 1 && _eyeGazeFrame[other] == now && _eyeGazeState[other] != NovrEyeGazeReadState.Tracked;
        var recentAsymmetricFailure = _asymmetricGazeFailureFrame >= 0 && now - _asymmetricGazeFailureFrame <= 1;
        return FixedFoveationPolicy.WithGazeFallback(_level,
            ModConfiguration.Instance.FixedFoveation.UseEyeTracking.Value,
            thisTracked && !otherFailedSameFrame && !recentAsymmetricFailure);
    }

    internal static string EyeTrackingStatus
    {
        get
        {
            if (!ModConfiguration.Instance.FixedFoveation.UseEyeTracking.Value) return "Centre: fixed.";
            var owner = _instance;
            if (owner == null || !IsAvailable) return "Eye tracking inactive on this setup.";
            if (owner._level == FixedFoveationLevel.Off) return "Eye tracking selected; foveation is Off.";
            if (!owner.TryGetRecentGazeState(out var recentState)) return "Eye tracking: waiting for a flight view.";
            var state = recentState switch
            {
                NovrEyeGazeReadState.Tracked => "Centre: following tracked eyes.",
                NovrEyeGazeReadState.Unsupported => "Fixed fallback: runtime has no eye-gaze support.",
                NovrEyeGazeReadState.Unfocused => "Fixed fallback: VR session is not focused.",
                NovrEyeGazeReadState.Untracked => "Fixed fallback: eyes are not tracked.",
                NovrEyeGazeReadState.Stale => "Fixed fallback: waiting for fresh eye tracking.",
                NovrEyeGazeReadState.Invalid => "Fixed fallback: eye pose is invalid.",
                _ => "Fixed fallback: no eye gaze. Check headset settings."
            };
            return owner.CurrentRenderLevel != owner._level ? state + " Using Strong." : state;
        }
    }

    internal static void SetEyeTracking(bool enabled)
    {
        if (enabled && !IsAvailable) return;
        ModConfiguration.Instance.FixedFoveation.UseEyeTracking.Value = enabled;
        if (_instance != null)
        {
            _instance.ResetGazeTracking();
            _instance._nextStatus = 0;
        }
    }

    private bool ResolveCenter(CameraData cameraData, Matrix4x4 projection, bool flippedTarget, out float x, out float y)
    {
        if (!FixedFoveationCameraPolicy.TryCenter(projection.m02, projection.m12, out x, out y)) return false;
        var eye = cameraData.xr.multipassId;
        var useGaze = _level != FixedFoveationLevel.Off && ModConfiguration.Instance.FixedFoveation.UseEyeTracking.Value;
        if (useGaze)
            ResolveGaze(cameraData, projection, eye, ref x, ref y);
        if (!useGaze)
        {
            // Fallback and fixed centres never inherit a held gaze.
            _gazeStabilizer.Reset();
        }
        else if (eye >= 0 && eye <= 1 && _eyeGazeState[eye] != NovrEyeGazeReadState.Tracked)
        {
            // Only clear the failing eye's deadband so a single-eye projection
            // glitch does not wipe the other eye's stabilized centre.
            _gazeStabilizer.Reset(eye);
        }
        // URP draws this bracketed opaque pass into an intermediate texture
        // whenever a camera stack or post-processing is active. On Direct3D the
        // engine flips that projection, so the top of the eye image lands on the
        // last target rows. The rate texture addresses target rows, not the
        // upright image: mirror the centre so the protected region stays where
        // the pilot actually looks. A fixed centre barely moves (its vertical
        // asymmetry is small); an eye-tracked centre would otherwise move
        // opposite to vertical gaze and expose coarse shading in the fovea.
        if (flippedTarget) y = 1 - y;
        return true;
    }

    private void ResolveGaze(CameraData cameraData, Matrix4x4 projection, int eye, ref float x, ref float y)
    {
        // The input reader shares one fresh sample between both eyes. Remove
        // its head rotation from the actual camera pose to recover the complete
        // tracking origin, including NOVR's recenter calibration. Use the actual
        // eye view as well as its projection: eyes can be independently canted.
        var now = Time.frameCount;
        var state = NovrEyeGazeReadState.Unavailable;
        try
        {
            state = NovrEyeGaze.Read(out var pose);
            if (state == NovrEyeGazeReadState.Tracked)
            {
                // The small test regions need fresher input than the legacy presets.
                // This is sample age, not a claim about end-to-end tracking latency.
                if (_level > FixedFoveationLevel.Strong && pose.AgeSeconds > .05)
                {
                    state = NovrEyeGazeReadState.Stale;
                }
                else
                {
                    var camera = cameraData.camera;
                    var eyeView = cameraData.xr.GetViewMatrix(0);
                    var originRotation = camera.transform.rotation * Quaternion.Inverse(pose.HeadRotation);
                    var direction = eyeView.MultiplyVector(originRotation * (pose.Rotation * Vector3.forward));
                    // MultiplyVector excludes seat/aircraft translation. Eye view uses
                    // -Z forward; the projection helper accepts Unity +Z directions.
                    if (FoveationGazePolicy.TryProject(direction.x, direction.y, -direction.z,
                        projection.m00, projection.m11, projection.m02, projection.m12, out var gazeX, out var gazeY))
                    {
                        var target = cameraData.cameraTargetDescriptor;
                        _gazeStabilizer.Stabilize(eye, target.width, target.height, ref gazeX, ref gazeY);
                        x = gazeX; y = gazeY;
                    }
                    else state = NovrEyeGazeReadState.Invalid;
                }
            }
        }
        catch (Exception error)
        {
            state = NovrEyeGazeReadState.Unavailable;
            if (!_gazeReadWarning)
            {
                _gazeReadWarning = true;
                Debug.LogWarning("[NOVR] Eye input unavailable; using fixed foveation: " + error.Message);
            }
        }
        if (eye >= 0 && eye <= 1)
        {
            _eyeGazeFrame[eye] = now;
            _eyeGazeState[eye] = state;
            var other = 1 - eye;
            if (_eyeGazeFrame[other] == now && (state == NovrEyeGazeReadState.Tracked) != (_eyeGazeState[other] == NovrEyeGazeReadState.Tracked))
                _asymmetricGazeFailureFrame = now;
        }
    }
}
