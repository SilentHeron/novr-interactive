using BepInEx.Configuration;
using NOVR.MotionControls;
using UnityEngine;

internal static class MotionControlMigrationChecks
{
    private const string Section = "Motion Controls";
    private static readonly string[] Flags =
    {
        "Stronger Haptics Applied", "Mechanical Audio Defaults Applied", "Frame Comfort Defaults Applied",
        "Compact Travel Defaults Applied", "Upright Glove Defaults Applied", "Wider Handle Reach Applied",
        "Default Enabled Applied"
    };

    internal static void Run(Action<bool, string> check)
    {
        foreach (var travel in new[] { .25f, .22f, .12f })
            foreach (var wrist in new[] { Vector3.zero, new Vector3(25, 0, 0), new Vector3(0, 0, 90) })
            {
                var config = Stored(1, .25f, travel, wrist);
                var settings = new MotionControlSettings(config);
                check(settings.HapticStrength.Value == 1.5f && settings.InteractionVolume.Value == .4f,
                    "Historical default feedback levels migrate to the same current values.");
                check(settings.ThrottleTravel.Value == .12f && settings.GloveRotation.Value == new Vector3(0, 0, 90),
                    "Ordered travel and wrist migrations reach the current defaults from every previous stock state.");
                check(config.BoundKeys.Where(Flags.Contains).SequenceEqual(Flags),
                    "Historical migration flags are bound and applied in their original order.");
                foreach (var key in Flags)
                    check(config.Bind(Section, key, false, "").Value, "Each historical flag keeps its persisted key.");
                settings.HapticStrength.Value = 1;
                settings.InteractionVolume.Value = .25f;
                settings.ThrottleTravel.Value = .25f;
                settings.GloveRotation.Value = Vector3.zero;
                var reloaded = new MotionControlSettings(config);
                check(reloaded.HapticStrength.Value == 1 && reloaded.InteractionVolume.Value == .25f &&
                    reloaded.ThrottleTravel.Value == .25f && reloaded.GloveRotation.Value == Vector3.zero,
                    "Already-applied migrations never overwrite later user changes, even when they match old defaults.");
            }
        foreach (var level in new[] { 0f, .6f, 1.0002f, 2f })
        {
            var customWrist = new Vector3(10, -8, 70);
            var settings = new MotionControlSettings(Stored(level, .7f, .18f, customWrist));
            check(settings.HapticStrength.Value == level && settings.InteractionVolume.Value == .7f &&
                settings.ThrottleTravel.Value == .18f && settings.GloveRotation.Value == customWrist,
                "Custom and disabled feedback, travel and wrist settings survive migration.");
        }
        foreach (var radius in new[] { .03f, .10f, .12f, .15f, .18f, .3f })
        {
            var config = new ConfigFile();
            config.Seed(Section, "Grab Radius", radius);
            var settings = new MotionControlSettings(config);
            check(settings.GrabRadius.Value == (radius == .12f ? .15f : radius),
                "Only the old stock handle reach migrates; custom small/large grab distances survive.");
            settings.GrabRadius.Value = .12f;
            var reloaded = new MotionControlSettings(config);
            check(reloaded.GrabRadius.Value == .12f,
                "Returning to the old reach after the upgrade remains a deliberate saved preference.");
        }
        var legacyDisabled = new ConfigFile();
        legacyDisabled.Seed(Section, "Enabled", false);
        var migratedEnabled = new MotionControlSettings(legacyDisabled);
        check(migratedEnabled.Enabled.Value,
            "Pre-graduation false Motion Controls Enabled upgrades once to true when Default Enabled Applied is unseeded.");
        migratedEnabled.Enabled.Value = false;
        var optedOut = new MotionControlSettings(legacyDisabled);
        check(!optedOut.Enabled.Value,
            "Disabling motion controls after the one-time default upgrade preserves the user's opt-out.");

        var seededOptOut = new ConfigFile();
        seededOptOut.Seed(Section, "Enabled", false);
        seededOptOut.Seed(Section, "Default Enabled Applied", true);
        check(!new MotionControlSettings(seededOptOut).Enabled.Value,
            "Saved Motion Controls Enabled = false is preserved when Default Enabled Applied is seeded true.");

        var stock = new MotionControlSettings(new ConfigFile());
        check(stock.Enabled.Value && stock.HapticStrength.Value == 1.5f && stock.InteractionVolume.Value == .4f &&
            stock.ThrottleTravel.Value == .12f && stock.GloveRotation.Value == new Vector3(0, 0, 90) && stock.GrabRadius.Value == .15f,
            "A new configuration retains current defaults.");
    }

    private static ConfigFile Stored(float haptic, float volume, float travel, Vector3 wrist)
    {
        var config = new ConfigFile();
        config.Seed(Section, "Interaction Haptic Strength", haptic);
        config.Seed(Section, "Interaction Sound Volume", volume);
        config.Seed(Section, "Throttle Travel", travel);
        config.Seed(Section, "Glove Wrist Rotation", wrist);
        return config;
    }
}
