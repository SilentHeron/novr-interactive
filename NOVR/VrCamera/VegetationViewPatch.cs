using HarmonyLib;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR.VrCamera;

// The native vegetation pass caches the original, aircraft-facing camera at
// Start. NOVR renders its tracked child instead. Use that child for this pass
// so detailed trees do not disappear when the pilot looks out of a side window.
internal static class VegetationViewPatch
{
    private static readonly Plane[] Planes = new Plane[6];
    private static readonly Vector4[] PlaneVectors = new Vector4[6];

    private static bool IsTrackedView(Camera? camera) => XRSettings.enabled && camera != null &&
        camera.isActiveAndEnabled && camera.GetComponent<NOVRPoseDriver>() != null;

    [HarmonyPatch(typeof(DetailRenderer), "LateUpdate")]
    private static class TrackedVegetationCamera
    {
        [HarmonyPrefix]
        private static void Prefix(ref Camera ___camera, out Camera? __state)
        {
            __state = null;
            var tracked = APIBus.MainCamera;
            if (!IsTrackedView(tracked) || ___camera == tracked)
                return;
            __state = ___camera;
            ___camera = tracked!;
        }

        // Scope the substitution to vegetation, including exceptional exits.
        // CameraStateManager and the non-VR camera cache retain native ownership.
        [HarmonyFinalizer]
        private static void Finalizer(ref Camera ___camera, Camera? __state)
        {
            if (__state != null)
                ___camera = __state;
        }
    }

    [HarmonyPatch(typeof(ShaderGlobalManager), nameof(ShaderGlobalManager.SetCameraPlanes))]
    private static class StereoVegetationPlanes
    {
        [HarmonyPostfix]
        private static void Postfix(Camera camera)
        {
            if (!IsTrackedView(camera) || !camera.stereoEnabled)
                return;
            var leftEye = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left);
            var rightEye = camera.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right);
            if (!TryExtents(leftEye, out var left) || !TryExtents(rightEye, out var right))
                return;

            // GeometryUtility's Camera overload uses the mono projection, which
            // can be much narrower than the headset. Bound both eyes using each
            // eye's stereo view and projection matrices so canted headsets do
            // not clip peripheral vegetation, without altering render LOD/matrices.
            var monoView = camera.worldToCameraMatrix;
            var leftView = camera.GetStereoViewMatrix(Camera.StereoscopicEye.Left);
            var rightView = camera.GetStereoViewMatrix(Camera.StereoscopicEye.Right);
            var xMinAngle = float.PositiveInfinity;
            var xMaxAngle = float.NegativeInfinity;
            var yMinAngle = float.PositiveInfinity;
            var yMaxAngle = float.NegativeInfinity;
            var maxEyeOffset = 0f;
            ExpandEyeAngles(monoView, leftView, left, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle, ref maxEyeOffset);
            ExpandEyeAngles(monoView, rightView, right, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle, ref maxEyeOffset);
            if (!MotionControls.FlightControlMath.IsFinite(xMinAngle) || !MotionControls.FlightControlMath.IsFinite(xMaxAngle) ||
                !MotionControls.FlightControlMath.IsFinite(yMinAngle) || !MotionControls.FlightControlMath.IsFinite(yMaxAngle) ||
                xMinAngle >= xMaxAngle || yMinAngle >= yMaxAngle)
                return;

            const float edgeMargin = 3f * Mathf.Deg2Rad;
            const float angleLimit = 89f * Mathf.Deg2Rad;
            var xMin = Mathf.Tan(Mathf.Max(-angleLimit, xMinAngle - edgeMargin));
            var xMax = Mathf.Tan(Mathf.Min(angleLimit, xMaxAngle + edgeMargin));
            var yMin = Mathf.Tan(Mathf.Max(-angleLimit, yMinAngle - edgeMargin));
            var yMax = Mathf.Tan(Mathf.Min(angleLimit, yMaxAngle + edgeMargin));
            var near = camera.nearClipPlane;
            var far = camera.farClipPlane;
            if (near <= 0 || far <= near)
                return;
            var projection = Matrix4x4.Frustum(xMin * near, xMax * near, yMin * near, yMax * near, near, far);
            GeometryUtility.CalculateFrustumPlanes(projection * monoView, Planes);
            var planePadding = Mathf.Max(.08f, Mathf.Min(maxEyeOffset, .5f) + .04f);
            for (var i = 0; i < Planes.Length; i++)
            {
                var normal = Planes[i].normal;
                // Keep near vegetation shared by both eyes despite their lateral
                // offsets. Native per-tree bounds and distance remain.
                PlaneVectors[i] = new Vector4(normal.x, normal.y, normal.z, Planes[i].distance + planePadding);
            }
            Shader.SetGlobalVectorArray(ShaderGlobalManager.ID_Global_FrustumPlanes, PlaneVectors);
        }

        private static void ExpandEyeAngles(Matrix4x4 monoView, Matrix4x4 eyeView, Vector4 extents,
            ref float xMinAngle, ref float xMaxAngle, ref float yMinAngle, ref float yMaxAngle, ref float maxEyeOffset)
        {
            var eyeToMono = Matrix4x4.identity;
            if (IsValidViewMatrix(monoView) && IsValidViewMatrix(eyeView))
            {
                eyeToMono = monoView * eyeView.inverse;
                var eyeOrigin = eyeToMono.MultiplyPoint3x4(Vector3.zero);
                if (MotionControls.FlightControlMath.IsFinite(eyeOrigin.x) &&
                    MotionControls.FlightControlMath.IsFinite(eyeOrigin.y) &&
                    MotionControls.FlightControlMath.IsFinite(eyeOrigin.z))
                    maxEyeOffset = Mathf.Max(maxEyeOffset, eyeOrigin.magnitude);
            }
            ExpandCorner(eyeToMono, extents.x, extents.z, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle);
            ExpandCorner(eyeToMono, extents.y, extents.z, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle);
            ExpandCorner(eyeToMono, extents.x, extents.w, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle);
            ExpandCorner(eyeToMono, extents.y, extents.w, ref xMinAngle, ref xMaxAngle, ref yMinAngle, ref yMaxAngle);
        }

        private static void ExpandCorner(Matrix4x4 eyeToMono, float ex, float ey,
            ref float xMinAngle, ref float xMaxAngle, ref float yMinAngle, ref float yMaxAngle)
        {
            var dir = eyeToMono.MultiplyVector(new Vector3(ex, ey, -1f));
            var xAngle = Mathf.Atan2(dir.x, -dir.z);
            var yAngle = Mathf.Atan2(dir.y, -dir.z);
            if (xAngle < xMinAngle) xMinAngle = xAngle;
            if (xAngle > xMaxAngle) xMaxAngle = xAngle;
            if (yAngle < yMinAngle) yMinAngle = yAngle;
            if (yAngle > yMaxAngle) yMaxAngle = yAngle;
        }

        private static bool IsValidViewMatrix(Matrix4x4 matrix) =>
            MotionControls.FlightControlMath.IsFinite(matrix.m00) && MotionControls.FlightControlMath.IsFinite(matrix.m01) &&
            MotionControls.FlightControlMath.IsFinite(matrix.m02) && MotionControls.FlightControlMath.IsFinite(matrix.m03) &&
            MotionControls.FlightControlMath.IsFinite(matrix.m10) && MotionControls.FlightControlMath.IsFinite(matrix.m11) &&
            MotionControls.FlightControlMath.IsFinite(matrix.m12) && MotionControls.FlightControlMath.IsFinite(matrix.m13) &&
            MotionControls.FlightControlMath.IsFinite(matrix.m20) && MotionControls.FlightControlMath.IsFinite(matrix.m21) &&
            MotionControls.FlightControlMath.IsFinite(matrix.m22) && MotionControls.FlightControlMath.IsFinite(matrix.m23) &&
            Mathf.Abs(matrix.determinant) > 1e-4f;
    }

    // The game centres its grass/tree position window ahead of this pass's
    // camera. With the tracked head substituted above (and CameraStateManager's
    // main camera already pointing at the tracked view), that bias would swing
    // the window and its outer edge with every head turn, popping trees in and
    // out around the horizon. Keep the native rig's forward for the bias; the
    // head still owns the camera position and the stereo frustum planes.
    [HarmonyPatch(typeof(ShaderGlobalManager), "CalculateCameraTarget")]
    private static class StableDetailWindow
    {
        [HarmonyPrefix]
        private static void Prefix(ref Vector3 forward)
        {
            if (!IsTrackedView(APIBus.MainCamera))
                return;
            var rig = SceneSingleton<CameraStateManager>.i;
            if (rig == null)
                return;
            var stable = rig.transform.forward;
            if (MotionControls.FlightControlMath.IsFinite(stable.x) && MotionControls.FlightControlMath.IsFinite(stable.y) &&
                MotionControls.FlightControlMath.IsFinite(stable.z) && stable.sqrMagnitude > .5f)
                forward = stable;
        }
    }

    private static bool TryExtents(Matrix4x4 projection, out Vector4 extents)
    {
        extents = default;
        if (!MotionControls.FlightControlMath.IsFinite(projection.m00) || !MotionControls.FlightControlMath.IsFinite(projection.m11) ||
            !MotionControls.FlightControlMath.IsFinite(projection.m02) || !MotionControls.FlightControlMath.IsFinite(projection.m12) ||
            projection.m00 <= .01f || projection.m11 <= .01f)
            return false;
        extents = new Vector4((projection.m02 - 1) / projection.m00, (projection.m02 + 1) / projection.m00,
            (projection.m12 - 1) / projection.m11, (projection.m12 + 1) / projection.m11);
        return true;
    }
}
