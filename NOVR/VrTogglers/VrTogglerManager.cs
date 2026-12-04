using System;
using System.IO;

namespace NOVR.VrTogglers;

public class VrTogglerManager
{
    private readonly VrToggler _toggler;

    public bool IsVrEnabled => _toggler.IsVrEnabled;

    // Why the last start attempt failed; null once VR is running.
    public string? LastFailure { get; private set; }

    public Exception? LastException { get; private set; }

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
            LastException = null;
            LastFailure = _toggler.IsVrEnabled ? null : "The VR runtime did not start.";
        }
        catch (Exception error)
        {
            LastException = error;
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
            var detail = DescribeSetupCause(cause);
            return "NOVR's OpenXR runtime files are missing or mismatched (" + detail +
                   "). Extract both plugins/NOVR and patchers/NOVR into BepInEx or run NOVR.Installer.";
        }
        fatalSetupFailure = false;
        return error.Message;
    }

    private static string DescribeSetupCause(Exception cause)
    {
        var typeName = cause.GetType().Name;
        if (cause is TypeLoadException typeLoad && !string.IsNullOrWhiteSpace(typeLoad.TypeName))
            return typeName + ": " + typeLoad.TypeName;
        if (cause is FileNotFoundException fileNotFound && !string.IsNullOrWhiteSpace(fileNotFound.FileName))
            return typeName + ": " + fileNotFound.FileName;
        if (!string.IsNullOrWhiteSpace(cause.Message))
        {
            var concise = cause.Message.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (concise.Length > 120)
                concise = concise.Substring(0, 120) + "...";
            return typeName + ": " + concise;
        }
        return typeName;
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
