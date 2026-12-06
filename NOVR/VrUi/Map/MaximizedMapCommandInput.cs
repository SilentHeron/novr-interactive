namespace NOVR.MotionControls;

// Motion-controller secondary click (unit move/waypoint order) and multi-select /
// waypoint-chain modifier (LeftShift) for the maximized DynamicMap.
// Uses ControllerButtonGate so any grip or face button already held when the map
// opens must be released before it can issue a command or chain modifier.
internal sealed class MaximizedMapCommandInput
{
    private readonly ControllerButtonGate _commandGrip = new();
    private readonly ControllerButtonGate _commandPrimary = new();
    private readonly ControllerButtonGate _appendGrip = new();

    public bool CommandPressed
    {
        get; private set;
    }

    public bool AppendHeld
    {
        get; private set;
    }

    public void Update(
        bool overMap,
        bool overSelectableUi,
        bool pointerValid,
        float pointerGrip,
        bool pointerPrimary,
        bool otherValid,
        float otherGrip)
    {
        // Off-hand grip acts as LeftShift both when left-clicking map icons to
        // multi-select friendly units and when dropping chained waypoints.
        // Pointer-hand grip or Primary (A/X) issues a right-click move order on
        // the map surface or over unit icons, but never on Selectable UI buttons.
        var modifierContext = overMap && otherValid;
        var commandContext = overMap && !overSelectableUi && pointerValid;

        _appendGrip.Update(modifierContext, otherGrip);
        _commandGrip.Update(commandContext, pointerGrip);
        _commandPrimary.Update(commandContext, pointerPrimary ? 1f : 0f);

        AppendHeld = _appendGrip.Held;
        CommandPressed = _commandGrip.Pressed || _commandPrimary.Pressed;
    }

    public void Reset()
    {
        _commandGrip.Reset();
        _commandPrimary.Reset();
        _appendGrip.Reset();
        CommandPressed = AppendHeld = false;
    }
}
