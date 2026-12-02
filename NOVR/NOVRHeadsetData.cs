using System;
using UnityEngine;
using UnityEngine.XR;

namespace NOVR;

[DefaultExecutionOrder(-100)]
public class NOVRHeadsetData : NOVRBehaviour
{
    private static Func<XRNode, Quaternion>? _trackingRotation;
    private static Func<XRNode, Vector3>? _trackingPosition;
    public static Vector3 TranslationAnchor
    {
        get; private set;
    }
    public static Vector3 Translation
    {
        get; private set;
    }
    public static Vector3 TranslationCalibrationOffset
    {
        get; private set;
    }
    public static Vector3 TranslationError => Quaternion.Inverse(RotationCalibrationOffset) * (Translation - TranslationAnchor) - TranslationCalibrationOffset;

    public static Quaternion Rotation
    {
        get; private set;
    }
    public static Quaternion RotationCalibrationOffset { get; private set; } = Quaternion.identity;
    public static Quaternion RotationError => Quaternion.Inverse(RotationCalibrationOffset) * Rotation;

    // One rigid tracking-space transform for the head, grip and aim poses.
    // Previously only orientations were rotated on recenter, leaving controller
    // positions in the old room axes and moving their markers away from the hands.
    internal static Vector3 MapTrackingPosition(Vector3 position) =>
        TranslationAnchor + RotationCalibrationOffset * (TranslationCalibrationOffset + position);

    public static void SetAnchor(Vector3 anchor)
    {
        TranslationAnchor = anchor;
    }

    // Snap turn: yaw the whole mapped tracking space about a point in it,
    // normally the head. Rotation and anchor change together, so that point
    // stays where it is and the head, grips and aim poses turn around it.
    internal static void TurnAbout(Vector3 pivot, float yawDegrees)
    {
        var turn = Quaternion.Euler(0f, yawDegrees, 0f);
        RotationCalibrationOffset = turn * RotationCalibrationOffset;
        TranslationAnchor = pivot + turn * (TranslationAnchor - pivot);
    }

    // Hands back a rotation that was changed by TurnAbout.
    internal static void RestoreRotation(Quaternion rotation) => RotationCalibrationOffset = rotation;

    // Note: despite the historical parameter name, overrideExistingInNonCalibratedAxes == true
    // preserves existing offsets on non-calibrated axes while false clears them to 0.
    // Keep this behavior for public API and existing caller/test compatibility.
    public static void CalibrateTranslation(CalibrationAxes calibrationAxes = CalibrationAxes.All, bool overrideExistingInNonCalibratedAxes = false)
    {
        if (_trackingPosition == null)
            return;
        Vector3 currentError = -_trackingPosition(XRNode.CenterEye);
        bool preserveNonCalibrated = overrideExistingInNonCalibratedAxes;
        TranslationCalibrationOffset = new Vector3(
            (calibrationAxes & CalibrationAxes.X) != 0 ? currentError.x : preserveNonCalibrated ? TranslationCalibrationOffset.x : 0,
            (calibrationAxes & CalibrationAxes.Y) != 0 ? currentError.y : preserveNonCalibrated ? TranslationCalibrationOffset.y : 0,
            (calibrationAxes & CalibrationAxes.Z) != 0 ? currentError.z : preserveNonCalibrated ? TranslationCalibrationOffset.z : 0
        );
    }

    // Note: despite the historical parameter name, overrideExistingInNonCalibratedAxes == true
    // preserves existing offsets on non-calibrated axes while false clears them to 0.
    public static void CalibrateRotation(CalibrationAxes calibrationAxes = CalibrationAxes.Yaw, bool overrideExistingInNonCalibratedAxes = false)
    {
        if (_trackingRotation == null)
            return;
        if (calibrationAxes == CalibrationAxes.None)
        {
            if (!overrideExistingInNonCalibratedAxes)
                RotationCalibrationOffset = Quaternion.identity;
            return;
        }
        var currentRotation = _trackingRotation(XRNode.CenterEye);
        if (calibrationAxes == CalibrationAxes.All)
        {
            RotationCalibrationOffset = Quaternion.Inverse(currentRotation);
            return;
        }

        var currentEuler = currentRotation.eulerAngles;
        var hasX = (calibrationAxes & CalibrationAxes.X) != 0;
        var hasY = (calibrationAxes & CalibrationAxes.Y) != 0;
        var hasZ = (calibrationAxes & CalibrationAxes.Z) != 0;

        // Invert the calibrated rotation as a quaternion rather than negating Euler
        // angles, because Unity applies Z-X-Y Euler rotations non-commutatively.
        var calibrated = Quaternion.Euler(
            hasX ? Mathf.DeltaAngle(0f, currentEuler.x) : 0f,
            hasY ? Mathf.DeltaAngle(0f, currentEuler.y) : 0f,
            hasZ ? Mathf.DeltaAngle(0f, currentEuler.z) : 0f
        );
        var inverseCalibrated = Quaternion.Inverse(calibrated);
        if (!overrideExistingInNonCalibratedAxes)
        {
            RotationCalibrationOffset = inverseCalibrated;
            return;
        }

        var existingEuler = RotationCalibrationOffset.eulerAngles;
        var preserved = Quaternion.Euler(
            hasX ? 0f : existingEuler.x,
            hasY ? 0f : existingEuler.y,
            hasZ ? 0f : existingEuler.z
        );
        RotationCalibrationOffset = preserved * inverseCalibrated;
    }

    protected override void Awake()
    {
        base.Awake();
        // Keep the installed game's existing center-eye API and calibration
        // semantics. Typed delegates avoid boxing two pose structs per sample.
#pragma warning disable CS0618
        _trackingRotation = InputTracking.GetLocalRotation;
        _trackingPosition = InputTracking.GetLocalPosition;
#pragma warning restore CS0618
    }

    protected override void OnBeforeRender()
    {
        base.OnBeforeRender();
        UpdateTransform();
    }

    private void Update()
    {
        UpdateTransform();
    }

    private void LateUpdate()
    {
        UpdateTransform();
    }

    private void UpdateTransform()
    {
        if (_trackingRotation != null && _trackingPosition != null)
        {
            Translation = MapTrackingPosition(_trackingPosition(XRNode.CenterEye));
            Rotation = RotationCalibrationOffset * _trackingRotation(XRNode.CenterEye);
        }
    }
}
