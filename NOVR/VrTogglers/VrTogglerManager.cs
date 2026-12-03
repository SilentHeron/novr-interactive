using System;
using System.IO;

namespace NOVR.VrTogglers;

public class VrTogglerManager
{
    private readonly VrToggler _toggler;

    public bool IsVrEnabled => _toggler.IsVrEnabled;

    // Why the last start attempt failed; null once VR is running.
    public string? LastFailure { get; private set; }

    public bool IsFatalSetupFailure { get; private set; }

    public VrTogglerManager() : this(new XrPluginOpenXrToggler())
    {
    }

    internal VrTogglerManager(VrToggler toggler)
    {
        _toggler = toggler;
        TryEnable();
    }

    // A headset or runtime that is not ready is an expected state, not a
    // reason to abandon startup: report it and let the caller try again.
    public bool TryEnable()
    {
        try
        {
            _toggler.SetVrEnabled(true);
            IsFatalSetupFailure = false;
            LastFailure = _toggler.IsVrEnabled ? null : "The VR runtime did not start.";
        }
        catch (Exception error)
        {
            LastFailure = FormatFailure(error, out var fatalSetupFailure);
            IsFatalSetupFailure = fatalSetupFailure;
        }
        return _toggler.IsVrEnabled;
    }

    internal static string FormatFailure(Exception error, out bool fatalSetupFailure)
    {
        var cause = UnwrapSetupFailure(error);
        if (cause != null)
        {
            fatalSetupFailure = true;
            return "NOVR's OpenXR runtime files are missing or mismatched (" + cause.GetType().Name +
                   "). Extract both plugins/NOVR and patchers/NOVR into BepInEx or run NOVR.Installer.";
        }
        fatalSetupFailure = false;
        return error.Message;
    }

    private static Exception? UnwrapSetupFailure(Exception error)
    {
        for (var current = error; current != null; current = current.InnerException)
        {
            if (current is MissingMethodException or FileNotFoundException or TypeLoadException or DllNotFoundException or BadImageFormatException)
                return current;
        }
        return null;
    }

    public bool TryDisable()
    {
        try
        {
            _toggler.SetVrEnabled(false);
            return !_toggler.IsVrEnabled;
        }
        catch (System.Exception error)
        {
            LastFailure = error.Message;
            return false;
        }
    }

    public void ToggleVr()
    {
        _toggler.SetVrEnabled(!_toggler.IsVrEnabled);
    }
}
