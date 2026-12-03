using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace UnityEngine.XR.OpenXR;

public static class NovrControllerProfiles
{
    private static readonly FieldInfo FeaturesField = RequireField(typeof(OpenXRSettings), "features");
    private static readonly FieldInfo NameUiField = RequireField(typeof(OpenXRFeature), "nameUi");
    private static readonly FieldInfo FeatureIdField = RequireField(typeof(OpenXRFeature), "featureIdInternal");
    private static readonly FieldInfo CompanyField = RequireField(typeof(OpenXRFeature), "company");
    private static readonly FieldInfo ExtensionsField = RequireField(typeof(OpenXRFeature), "openxrExtensionStrings");
    private static readonly FieldInfo RequiredField = RequireField(typeof(OpenXRFeature), "required");

    // NOVR creates its loader at runtime, without Unity's serialized XR settings asset.
    // Register input profiles before loader initialization, or only the HMD is exposed.
    public static void EnableNovrControllerProfiles(this OpenXRSettings settings)
    {
        if (settings == null)
            throw new ArgumentNullException(nameof(settings));
        var existing = (OpenXRFeature[]?)FeaturesField.GetValue(settings);
        var profiles = existing != null ? new List<OpenXRFeature>(existing) : new List<OpenXRFeature>();

        AddProfile<OculusTouchControllerProfile>(profiles, OculusTouchControllerProfile.featureId);
        // Standard Touch remains available on SteamVR. These optional profiles
        // use their existing OnInstanceCreate extension guards, so a runtime
        // without Plus/Pro support simply keeps the standard Touch bindings.
        TryAddOptional(() => AddQuestPlus(profiles));
        TryAddOptional(() => AddQuestPro(profiles));
        AddProfile<ValveIndexControllerProfile>(profiles, ValveIndexControllerProfile.featureId);
        AddProfile<HTCViveControllerProfile>(profiles, HTCViveControllerProfile.featureId);
        AddProfile<MicrosoftMotionControllerProfile>(profiles, MicrosoftMotionControllerProfile.featureId);
        TryAddOptional(() => AddSteamFrame(profiles));
        // Gaze is optional input, independent of the rendering backend. The
        // feature's extension guard leaves unsupported headsets fully usable.
        TryAddOptional(() => AddEyeGaze(profiles));

        FeaturesField.SetValue(settings, profiles.ToArray());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddQuestPlus(List<OpenXRFeature> profiles)
    {
        var feature = AddProfile<MetaQuestTouchPlusControllerProfile>(profiles, MetaQuestTouchPlusControllerProfile.featureId);
        ExtensionsField.SetValue(feature, "XR_META_touch_controller_plus");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddQuestPro(List<OpenXRFeature> profiles)
    {
        var feature = AddProfile<MetaQuestTouchProControllerProfile>(profiles, MetaQuestTouchProControllerProfile.featureId);
        ExtensionsField.SetValue(feature, "XR_FB_touch_controller_pro");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddSteamFrame(List<OpenXRFeature> profiles)
    {
        var feature = AddProfile<Valve.OpenXR.Utils.SteamFrameControllerProfile>(
            profiles, Valve.OpenXR.Utils.SteamFrameControllerProfile.featureId);
        CompanyField.SetValue(feature, "Valve");
        ExtensionsField.SetValue(feature, "XR_VALVE_frame_controller_interaction");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AddEyeGaze(List<OpenXRFeature> profiles)
    {
        var feature = AddProfile<EyeGazeInteraction>(profiles, EyeGazeInteraction.featureId);
        ExtensionsField.SetValue(feature, EyeGazeInteraction.extensionString);
        RequiredField.SetValue(feature, false);
    }

    private static void TryAddOptional(Action add)
    {
        try
        {
            add();
        }
        catch (Exception error) when (error is TypeLoadException or MissingMemberException)
        {
        }
    }

    private static T AddProfile<T>(List<OpenXRFeature> profiles, string id) where T : OpenXRInteractionFeature
    {
        T? feature = null;
        for (var i = 0; i < profiles.Count; i++)
        {
            if (profiles[i] is T existing)
            {
                feature = existing;
                break;
            }
        }
        if (feature == null)
        {
            feature = (T)(object)ScriptableObject.CreateInstance(typeof(T));
            NameUiField.SetValue(feature, typeof(T).Name);
            FeatureIdField.SetValue(feature, id);
            CompanyField.SetValue(feature, "Unity");
            profiles.Add(feature);
        }
        feature.enabled = true;
        return feature;
    }

    private static FieldInfo RequireField(Type type, string name)
    {
        for (var current = type; current != null; current = current.BaseType)
        {
            var field = current.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (field != null)
                return field;
        }
        throw new MissingFieldException(type.FullName, name);
    }
}
