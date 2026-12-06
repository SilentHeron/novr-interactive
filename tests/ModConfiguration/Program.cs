using System.Reflection;
using BepInEx.Configuration;
using NOVR;
using NOVR.Rendering;

var checks = 0;
void Check(bool condition, string label)
{
    checks++;
    if (!condition)
        throw new InvalidOperationException(label);
}
void Throws<T>(Action action, string label) where T : Exception
{
    try
    {
        action();
    }
    catch (T) { Check(true, label); return; }
    throw new InvalidOperationException(label);
}

Check(ModConfiguration.Current == null, "Startup exposes no configuration before binding.");
Throws<InvalidOperationException>(() => _ = ModConfiguration.Instance, "Required access before initialization fails clearly.");
Throws<ArgumentNullException>(() => _ = new ModConfiguration(null!), "A missing ConfigFile is rejected.");
Check(ModConfiguration.Current == null, "Invalid construction cannot publish settings.");

var firstFailure = new ConfigFile { BeforeBind = _ => throw new IOException("Unreadable configuration") };
Throws<IOException>(() => _ = new ModConfiguration(firstFailure), "A binding failure propagates.");
Check(ModConfiguration.Current == null, "First binding failure leaves no partially populated singleton.");

var firstFile = new ConfigFile();
firstFile.BeforeBind = _ => Check(ModConfiguration.Current == null, "Reentrant binding callback cannot observe unfinished settings.");
var first = new ModConfiguration(firstFile);
Check(ReferenceEquals(first, ModConfiguration.Instance), "Completed settings become current.");
Check(ReferenceEquals(firstFile, first.Config), "The caller's ConfigFile is retained.");
foreach (var field in typeof(ModConfiguration).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
    Check(field.GetValue(first) != null, $"Published settings include {field.Name}.");
Check(first.NativeMenuScale.Value == 1.25f && first.FlightHudScale.Value == .38f,
    "Lifecycle changes preserve existing menu and HUD defaults.");
Check(!first.VrGameAntialiasing.Value && !first.FixedFoveation.FullRateFoliage.Value,
    "Costly game SMAA and full-rate foliage are opt-in.");
Check(first.FixedFoveation.RequestedLevel == FixedFoveationLevel.Off,
    "New configurations leave experimental fixed foveated rendering off.");
Check(!first.FixedFoveation.UseEyeTracking.Value,
    "Optional eye-tracked foveation is disabled for new configurations.");

Check(first.ImageQuality.DitherGradients.Value && first.ImageQuality.RemoveRestingVignette.Value &&
      first.ImageQuality.FilterCockpitScreens.Value && first.ImageQuality.SmoothCockpitMap.Value,
    "The four low-cost image options are on for new configurations.");
Check(firstFile.BoundKeys.Count(key => key is "Dither Gradients" or "Remove Resting Vignette" or "Filter Cockpit Screens" or "Smooth Cockpit Map") == 4,
    "Each image option is its own setting.");
Check(first.ShareEyeShadows.Value && first.HalfRateCockpitScreens.Value,
    "Shared eye shadows and half-rate cockpit screens are enabled by default for new configurations.");
Check(firstFile.BoundKeys.Count(key => key is "Share Shadows Between Eyes" or "Share Shadows Default Applied" or "Half-Rate Cockpit Screens") == 3,
    "VR performance defaults and the one-time shadow migration flag are bound.");
Check(first.SeatClearanceEnabled.Value, "Head clearance is enabled by default for new settings.");
Check(first.MotionControls.Enabled.Value, "Motion controls are enabled by default for new settings.");
Check(first.SeatClearanceRadius.Value == .25f, "Head clearance starts at a 25 cm radius.");
var clearanceRange = firstFile.Descriptions[("Comfort", "Head Clearance Radius")].AcceptableValues as AcceptableValueRange<float>;
Check(clearanceRange is { Minimum: .05f, Maximum: .40f }, "The config declares the same 5–40 cm bounds used by the menu.");

// Failure late in startup is especially dangerous: earlier binds have already succeeded.
foreach (var failAt in new[] { 2, firstFile.BindCount / 2, firstFile.BindCount })
{
    var failingFile = new ConfigFile();
    failingFile.BeforeBind = count =>
    {
        Check(ReferenceEquals(first, ModConfiguration.Current), "A replacement remains private throughout construction.");
        if (count == failAt)
            throw new IOException("Configuration bind failed");
    };
    Throws<IOException>(() => _ = new ModConfiguration(failingFile), $"Failure on binding {failAt} propagates.");
    Check(ReferenceEquals(first, ModConfiguration.Instance), "A failed replacement retains the last complete settings.");
}

var nextFile = new ConfigFile();
nextFile.Seed("Comfort", "Head Clearance", false);
nextFile.Seed("Comfort", "Head Clearance Radius", .16f);
nextFile.Seed("VR Performance", "Fixed Foveated Rendering", FixedFoveationLevel.Balanced);
nextFile.Seed("VR Performance", "Eye Tracked Foveation", true);
nextFile.Seed("VR Performance", "Half-Rate Cockpit Screens", false);
nextFile.Seed("VR Image", "Remove Resting Vignette", false);
nextFile.Seed("VR Image", "Smooth Cockpit Map", false);
nextFile.BeforeBind = _ => Check(ReferenceEquals(first, ModConfiguration.Current), "Successful replacement publishes only after its last bind.");
var next = new ModConfiguration(nextFile);
Check(ReferenceEquals(next, ModConfiguration.Instance), "A successful replacement becomes current.");
Check(!next.SeatClearanceEnabled.Value && next.SeatClearanceRadius.Value == .16f,
    "Saved head-clearance opt-out and custom radius survive configuration initialization.");
Check(!next.ImageQuality.RemoveRestingVignette.Value && !next.ImageQuality.SmoothCockpitMap.Value &&
      next.ImageQuality.DitherGradients.Value && next.ImageQuality.FilterCockpitScreens.Value,
    "Image options a player switched off stay off; the others keep their defaults.");
Check(!next.HalfRateCockpitScreens.Value && first.HalfRateCockpitScreens.Value,
    "Saved half-rate cockpit screen opt-out survives binding without changing the previous configuration.");
Check(next.FixedFoveation.RequestedLevel == FixedFoveationLevel.Balanced,
    "An explicit saved fixed-foveation preference survives configuration initialization.");
Check(next.FixedFoveation.UseEyeTracking.Value && !first.FixedFoveation.UseEyeTracking.Value,
    "Saved eye tracking survives binding without changing the previous configuration object.");
Check(ReferenceEquals(firstFile, first.Config), "Replacing current settings does not mutate the previous object.");
Check(firstFile.BindCount == nextFile.BindCount, "Every settings binding is still performed.");
foreach (var savedRadius in new[] { .05f, .12f, .25f, .40f })
{
    var savedFile = new ConfigFile();
    savedFile.Seed("Comfort", "Head Clearance Radius", savedRadius);
    var saved = new ModConfiguration(savedFile);
    Check(saved.SeatClearanceRadius.Value == savedRadius, "Existing radius choices, including the former 12 cm default, remain unchanged.");
}
foreach (var strength in Enum.GetValues<FixedFoveationLevel>())
    foreach (var eyeTracking in new[] { false, true })
    {
        var savedFile = new ConfigFile();
        savedFile.Seed("VR Performance", "Fixed Foveated Rendering", strength);
        savedFile.Seed("VR Performance", "Eye Tracked Foveation", eyeTracking);
        savedFile.Seed("Comfort", "Head Clearance Radius", .18f);
        var saved = new ModConfiguration(savedFile);
        Check(saved.FixedFoveation.RequestedLevel == strength && saved.FixedFoveation.UseEyeTracking.Value == eyeTracking,
            "Every strength, including Extreme/Maximum, retains independent fixed/eye-tracking preference through full configuration binding.");
        Check(saved.SeatClearanceRadius.Value == .18f && saved.NativeMenuScale.Value == first.NativeMenuScale.Value,
            "Adding stronger rendering modes does not migrate unrelated comfort or interface preferences.");
        Check(savedFile.BoundKeys.Count(key => key == "Fixed Foveated Rendering") == 1,
            "The original strength key remains the only persisted strength control.");
    }
var legacyShadowFile = new ConfigFile();
legacyShadowFile.Seed("VR Performance", "Share Shadows Between Eyes", false);
var legacyShadow = new ModConfiguration(legacyShadowFile);
Check(legacyShadow.ShareEyeShadows.Value,
    "Pre-graduation false Share Shadows Between Eyes is enabled once when the migration flag is unseeded.");
Check(legacyShadowFile.BindCount == firstFile.BindCount,
    "Migrating shared eye shadows performs the exact same configuration bindings.");
legacyShadow.ShareEyeShadows.Value = false;
var optedOutShadow = new ModConfiguration(legacyShadowFile);
Check(!optedOutShadow.ShareEyeShadows.Value,
    "Disabling shared eye shadows after the one-time migration preserves the user's opt-out.");

var seededOptOutFile = new ConfigFile();
seededOptOutFile.Seed("VR Performance", "Share Shadows Between Eyes", false);
seededOptOutFile.Seed("VR Performance", "Share Shadows Default Applied", true);
var seededOptOut = new ModConfiguration(seededOptOutFile);
Check(!seededOptOut.ShareEyeShadows.Value,
    "Saved Share Shadows Between Eyes = false is preserved when Share Shadows Default Applied is seeded true.");
Check(seededOptOutFile.BindCount == firstFile.BindCount,
    "Preserving shared eye shadows opt-out keeps BindCount deterministic.");

MotionControlMigrationChecks.Run(Check);
Console.WriteLine($"PASS {checks} configuration lifecycle checks (production ModConfiguration, configuration boundary doubles).");
