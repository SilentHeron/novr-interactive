using System;

namespace NOVR.VrCamera;

internal static class VrZoomMath
{
    internal const float DefaultMagnification = 2.5f;
    internal const float MinMagnification = 1.5f;
    // Capped at vanilla Nuclear Option's 20-degree cockpit zoom ceiling for multiplayer parity.
    internal const float MaxMagnification = 2.5f;
    internal const float HardMaxZoom = 6.0f;

    internal struct Mat4
    {
        public float M00, M01, M02, M03;
        public float M10, M11, M12, M13;
        public float M20, M21, M22, M23;
        public float M30, M31, M32, M33;
    }

    internal static float NativeMagnification(float baseFovDegrees, float targetFovDegrees)
    {
        if (!Finite(baseFovDegrees) || !Finite(targetFovDegrees) ||
            baseFovDegrees <= 1f || baseFovDegrees >= 179f ||
            targetFovDegrees <= 1f || targetFovDegrees >= 179f ||
            targetFovDegrees >= baseFovDegrees - 0.05f)
            return 1f;

        const double degToHalfRad = Math.PI / 360.0;
        var baseTan = Math.Tan(baseFovDegrees * degToHalfRad);
        var targetTan = Math.Tan(targetFovDegrees * degToHalfRad);
        if (targetTan <= 1e-6)
            return 1f;
        var ratio = (float)(baseTan / targetTan);
        if (!Finite(ratio) || ratio <= 1f)
            return 1f;
        return ratio > HardMaxZoom ? HardMaxZoom : ratio;
    }

    internal static float StepZoom(float current, float target, float unscaledDeltaTime, float rate = 18f)
    {
        if (!Finite(current) || current < 1f)
            current = 1f;
        if (!Finite(target) || target < 1f)
            target = 1f;
        else if (target > HardMaxZoom)
            target = HardMaxZoom;

        if (target <= 1.0005f && Math.Abs(current - 1f) < 0.001f)
            return 1f;
        if (!Finite(unscaledDeltaTime) || unscaledDeltaTime <= 0f)
            return current;

        var dt = unscaledDeltaTime > 0.1f ? 0.1f : unscaledDeltaTime;
        var alpha = 1f - (float)Math.Exp(-rate * dt);
        var next = current + (target - current) * alpha;
        if (target <= 1.0005f && Math.Abs(next - 1f) < 0.001f)
            return 1f;
        return next < 1f ? 1f : next;
    }

    internal static void ExtractEyeWorldPose(in Mat4 view,
        out float px, out float py, out float pz,
        out float fx, out float fy, out float fz)
    {
        // Unity view matrices are rigid world-to-view with -Z camera forward.
        float r0x = view.M00, r0y = view.M01, r0z = view.M02, t0 = view.M03;
        float r1x = view.M10, r1y = view.M11, r1z = view.M12, t1 = view.M13;
        float r2x = -view.M20, r2y = -view.M21, r2z = -view.M22, t2 = -view.M23;

        px = -(t0 * r0x + t1 * r1x + t2 * r2x);
        py = -(t0 * r0y + t1 * r1y + t2 * r2y);
        pz = -(t0 * r0z + t1 * r1z + t2 * r2z);

        var len = (float)Math.Sqrt(r2x * r2x + r2y * r2y + r2z * r2z);
        if (len > 1e-6f)
        {
            var inv = 1f / len;
            fx = r2x * inv;
            fy = r2y * inv;
            fz = r2z * inv;
        }
        else
        {
            fx = 0f; fy = 0f; fz = 1f;
        }
    }

    internal static void ScaleEyeViewBaseline(in Mat4 view,
        float midPx, float midPy, float midPz, float zoom, out Mat4 scaledView)
    {
        scaledView = view;
        if (!Finite(zoom) || zoom <= 1.0005f)
            return;

        ExtractEyeWorldPose(view, out var px, out var py, out var pz, out _, out _, out _);
        var invZ = 1f / zoom;
        var npx = midPx + (px - midPx) * invZ;
        var npy = midPy + (py - midPy) * invZ;
        var npz = midPz + (pz - midPz) * invZ;

        // Replace translation row for the scaled eye position while preserving rotation.
        scaledView.M03 = -(view.M00 * npx + view.M01 * npy + view.M02 * npz);
        scaledView.M13 = -(view.M10 * npx + view.M11 * npy + view.M12 * npz);
        scaledView.M23 = -(view.M20 * npx + view.M21 * npy + view.M22 * npz);
    }

    internal static void ZoomProjection(
        float m00, float m11, float m02, float m12,
        in Mat4 eyeView, float midFx, float midFy, float midFz, float zoom,
        out float zm00, out float zm11, out float zm02, out float zm12)
    {
        if (!Finite(zoom) || zoom <= 1.0005f)
        {
            zm00 = m00; zm11 = m11; zm02 = m02; zm12 = m12;
            return;
        }

        // Project the cyclopean forward direction into this eye's frustum so infinity stays converged on canted lenses.
        var dx = eyeView.M00 * midFx + eyeView.M01 * midFy + eyeView.M02 * midFz;
        var dy = eyeView.M10 * midFx + eyeView.M11 * midFy + eyeView.M12 * midFz;
        var dz = eyeView.M20 * midFx + eyeView.M21 * midFy + eyeView.M22 * midFz;
        if (!Finite(dx) || !Finite(dy) || !Finite(dz) || dz >= -1e-4f)
        {
            dx = 0f; dy = 0f; dz = -1f;
        }

        var w0 = -dz;
        var x0 = (m00 * dx + m02 * dz) / w0;
        var y0 = (m11 * dy + m12 * dz) / w0;

        zm00 = zoom * m00;
        zm11 = zoom * m11;
        zm02 = zoom * m02 - (1f - zoom) * x0;
        zm12 = zoom * m12 - (1f - zoom) * y0;
    }

    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
}
