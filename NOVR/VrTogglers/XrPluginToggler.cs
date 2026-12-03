#if MODERN
using System;
using UnityEngine;
using UnityEngine.XR.Management;

namespace NOVR.VrTogglers;

public abstract class XrPluginToggler: VrToggler
{
    protected XRGeneralSettings _generalSettings = null!;
    protected XRManagerSettings _managerSetings = null!;
    private bool _previousRunInBackground;
    private bool _ownsBackgroundSetting;
    
    protected override bool SetUp()
    {
        _generalSettings = ScriptableObject.CreateInstance<XRGeneralSettings>();
        _managerSetings = ScriptableObject.CreateInstance<XRManagerSettings>();
        _generalSettings.Manager = _managerSetings;
        
#pragma warning disable CS0618
        /*
         * ManagerSettings.loaders is deprecated but very useful, allows me to add the xr loader without reflection.
         * Should be fine unless the game's Unity version gets majorly updated, in which case the whole mod will be
         * broken, so I'll have to update it anyway.
         */
        _managerSetings.loaders.Add(CreateLoader());
#pragma warning restore CS0618
        
        return true;
    }

    protected override bool EnableVr()
    {
        // Setup configures the loader list once. DeinitializeLoader clears the
        // active loader, so every later enable must initialize it again.
        if (_managerSetings.activeLoader == null)
            _managerSetings.InitializeLoaderSync();
        var loader = _managerSetings.activeLoader;
        if (loader == null)
            throw new Exception("Cannot initialize OpenXR Loader. Check that your headset is connected in VR mode (not 2D streaming) and SteamVR (or your headset's runtime) is set as the active OpenXR runtime.");

        _previousRunInBackground = Application.runInBackground;
        _ownsBackgroundSetting = true;
        Application.runInBackground = true;
        var started = false;
        try
        {
            started = _managerSetings.isInitializationComplete && loader.Start();
        }
        catch
        {
            try { _managerSetings.DeinitializeLoader(); }
            finally { RestoreBackgroundSetting(); }
            throw;
        }

        if (started && _managerSetings.activeLoader != null)
            return true;

        try
        {
            if (_managerSetings.activeLoader != null)
                _managerSetings.DeinitializeLoader();
        }
        finally { RestoreBackgroundSetting(); }
        return false;
    }

    protected override bool DisableVr()
    {
        try
        {
            // The manager stops subsystems as part of deinitialization.
            if (_managerSetings != null && _managerSetings.activeLoader != null)
                _managerSetings.DeinitializeLoader();
            return _managerSetings == null || _managerSetings.activeLoader == null;
        }
        finally { RestoreBackgroundSetting(); }
    }

    private void RestoreBackgroundSetting()
    {
        if (!_ownsBackgroundSetting) return;
        Application.runInBackground = _previousRunInBackground;
        _ownsBackgroundSetting = false;
    }

    protected abstract XRLoader CreateLoader();
}
#endif
