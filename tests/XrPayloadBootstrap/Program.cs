using NOVR.Compatibility;

var checks = 0;
void Check(bool condition, string reason)
{
    checks++;
    if (!condition)
        throw new Exception(reason);
}

var root = Path.Combine(Path.GetTempPath(), "novr-bootstrap-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);

static void WritePayloadFiles(string copyToGameRoot, string arch, string suffix)
{
    WriteFile(Path.Combine(copyToGameRoot, "Data", "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json"), "manifest-" + suffix);
    WriteFile(Path.Combine(copyToGameRoot, "Data", "Managed", "Unity.XR.Management.dll"), "mgmt-" + suffix);
    WriteFile(Path.Combine(copyToGameRoot, "Data", "Managed", "Unity.XR.OpenXR.dll"), "openxr-" + suffix);
    WriteFile(Path.Combine(copyToGameRoot, "Plugins", arch, "openxr_loader.dll"), "loader-" + suffix);
    WriteFile(Path.Combine(copyToGameRoot, "Plugins", arch, "UnityOpenXR.dll"), "native-" + suffix);
}

static void WriteFile(string path, string contents)
{
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, contents);
}

static void AssertTargetFiles(string dataDir, string suffix, Func<bool, string, bool> check)
{
    check(File.ReadAllText(Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json")) == "manifest-" + suffix, "manifest matches");
    check(File.ReadAllText(Path.Combine(dataDir, "Managed", "Unity.XR.Management.dll")) == "mgmt-" + suffix, "management dll matches");
    check(File.ReadAllText(Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll")) == "openxr-" + suffix, "openxr dll matches");
    check(File.ReadAllText(Path.Combine(dataDir, "Plugins", "openxr_loader.dll")) == "loader-" + suffix, "loader dll matches");
    check(File.ReadAllText(Path.Combine(dataDir, "Plugins", "UnityOpenXR.dll")) == "native-" + suffix, "native dll matches");
}

try
{
    var logs = new List<string>();

    // 1. Standard BepInEx/plugins/NOVR + BepInEx/patchers/NOVR/CopyToGame fresh install.
    {
        var caseRoot = Path.Combine(root, "case1-standard");
        var bepDir = Path.Combine(caseRoot, "BepInEx");
        var modDir = Path.Combine(bepDir, "plugins", "NOVR");
        var dataDir = Path.Combine(caseRoot, "NuclearOption_Data");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(dataDir);
        WritePayloadFiles(Path.Combine(bepDir, "patchers", "NOVR", "CopyToGame"), "x64", "v1");

        var first = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(first.Status == XrPayloadBootstrapStatus.RestartRequired && first.CopiedNative && first.CopiedManaged && !first.SyncedPatcher,
            "Fresh standard install copies native+managed files and requests restart.");
        AssertTargetFiles(dataDir, "v1", (c, m) => { Check(c, m); return true; });

        var second = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(second.Status == XrPayloadBootstrapStatus.Ready && !second.CopiedNative && !second.CopiedManaged,
            "Second run is Ready with zero copies.");
    }

    // 2. NOMM nested BepInEx/plugins/NOVR-Interactive/{plugins/NOVR, patchers/NOVR}.
    {
        var caseRoot = Path.Combine(root, "case2-nomm-nested");
        var bepDir = Path.Combine(caseRoot, "BepInEx");
        var nommModRoot = Path.Combine(bepDir, "plugins", "NOVR-Interactive");
        var modDir = Path.Combine(nommModRoot, "plugins", "NOVR");
        var sourcePatcherDir = Path.Combine(nommModRoot, "patchers", "NOVR");
        var dataDir = Path.Combine(caseRoot, "NuclearOption_Data");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(dataDir);
        WritePayloadFiles(Path.Combine(sourcePatcherDir, "CopyToGame"), "x64", "nomm");
        WriteFile(Path.Combine(sourcePatcherDir, "NOVR.Patcher.dll"), "patcher-bin");

        var first = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(first.Status == XrPayloadBootstrapStatus.RestartRequired && first.CopiedNative && first.CopiedManaged && first.SyncedPatcher,
            "NOMM nested install copies runtime payload, syncs BepInEx/patchers/NOVR, and requests restart.");
        AssertTargetFiles(dataDir, "nomm", (c, m) => { Check(c, m); return true; });
        Check(File.ReadAllText(Path.Combine(bepDir, "patchers", "NOVR", "NOVR.Patcher.dll")) == "patcher-bin",
            "NOVR.Patcher.dll synced into BepInEx/patchers/NOVR.");
        Check(File.Exists(Path.Combine(bepDir, "patchers", "NOVR", "CopyToGame", "Data", "Managed", "Unity.XR.OpenXR.dll")),
            "CopyToGame synced into BepInEx/patchers/NOVR.");
    }

    // 3. Upgrade from Normal NOVR: native files identical, only Unity.XR.OpenXR.dll differs -> Ready immediately.
    {
        var caseRoot = Path.Combine(root, "case3-normal-novr-upgrade");
        var bepDir = Path.Combine(caseRoot, "BepInEx");
        var modDir = Path.Combine(bepDir, "plugins", "NOVR");
        var dataDir = Path.Combine(caseRoot, "NuclearOption_Data");
        Directory.CreateDirectory(modDir);
        WritePayloadFiles(Path.Combine(bepDir, "patchers", "NOVR", "CopyToGame"), "x64", "new");
        // Populate game data with identical native files + Management.dll, older Unity.XR.OpenXR.dll.
        WriteFile(Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json"), "manifest-new");
        WriteFile(Path.Combine(dataDir, "Plugins", "openxr_loader.dll"), "loader-new");
        WriteFile(Path.Combine(dataDir, "Plugins", "UnityOpenXR.dll"), "native-new");
        WriteFile(Path.Combine(dataDir, "Managed", "Unity.XR.Management.dll"), "mgmt-new");
        WriteFile(Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll"), "openxr-old-upstream");

        var result = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(result.Status == XrPayloadBootstrapStatus.Ready && !result.CopiedNative && result.CopiedManaged,
            "Managed-only upgrade from upstream NOVR returns Ready without requiring restart.");
        AssertTargetFiles(dataDir, "new", (c, m) => { Check(c, m); return true; });

        WriteFile(Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll"), "openxr-already-loaded-stale");
        var loadedResult = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add, managedAlreadyLoaded: true);
        Check(loadedResult.Status == XrPayloadBootstrapStatus.RestartRequired && !loadedResult.CopiedNative && loadedResult.CopiedManaged,
            "Managed-only upgrade requests restart when stale XR assembly is already loaded in AppDomain.");
    }

    // 4. Legacy VR DLL cleanup in Plugins/x86_64 while preserving current root openxr_loader.dll.
    {
        var caseRoot = Path.Combine(root, "case4-legacy-cleanup");
        var bepDir = Path.Combine(caseRoot, "BepInEx");
        var modDir = Path.Combine(bepDir, "plugins", "NOVR");
        var dataDir = Path.Combine(caseRoot, "NuclearOption_Data");
        Directory.CreateDirectory(modDir);
        WritePayloadFiles(Path.Combine(bepDir, "patchers", "NOVR", "CopyToGame"), "x64", "clean");
        WriteFile(Path.Combine(dataDir, "Plugins", "x86_64", "openvr_api.dll"), "legacy-openvr");
        WriteFile(Path.Combine(dataDir, "Plugins", "x86_64", "openxr_loader.dll"), "duplicate-loader");
        WriteFile(Path.Combine(dataDir, "Plugins", "XRSDKOpenVR.dll"), "obsolete-root-openvr");
        WriteFile(Path.Combine(dataDir, "Plugins", "openxr_loader.dll"), "loader-clean");

        var result = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(result.Status == XrPayloadBootstrapStatus.RestartRequired, "Native manifest + UnityOpenXR copied -> RestartRequired.");
        Check(!File.Exists(Path.Combine(dataDir, "Plugins", "x86_64", "openvr_api.dll")), "Legacy openvr_api.dll in subdir removed.");
        Check(!File.Exists(Path.Combine(dataDir, "Plugins", "x86_64", "openxr_loader.dll")), "Duplicate openxr_loader.dll in subdir removed.");
        Check(!File.Exists(Path.Combine(dataDir, "Plugins", "XRSDKOpenVR.dll")), "Obsolete root XRSDKOpenVR.dll removed.");
        Check(File.ReadAllText(Path.Combine(dataDir, "Plugins", "openxr_loader.dll")) == "loader-clean", "Current root openxr_loader.dll preserved.");
    }

    // 5. Missing CopyToGame: Ready when all 5 files already exist, MissingPayload otherwise.
    {
        var caseRoot = Path.Combine(root, "case5-no-source");
        var bepDir = Path.Combine(caseRoot, "BepInEx");
        var modDir = Path.Combine(bepDir, "plugins", "NOVR");
        var dataDir = Path.Combine(caseRoot, "NuclearOption_Data");
        Directory.CreateDirectory(modDir);
        Directory.CreateDirectory(dataDir);

        var missing = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(missing.Status == XrPayloadBootstrapStatus.MissingPayload &&
              missing.Message != null &&
              missing.Message.Contains("NOMM", StringComparison.Ordinal) &&
              missing.Message.Contains("patchers/NOVR", StringComparison.Ordinal),
            "Missing CopyToGame + missing game files reports actionable NOMM/patcher message.");

        WriteFile(Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json"), "ok");
        WriteFile(Path.Combine(dataDir, "Plugins", "openxr_loader.dll"), "ok");
        WriteFile(Path.Combine(dataDir, "Plugins", "UnityOpenXR.dll"), "ok");
        WriteFile(Path.Combine(dataDir, "Managed", "Unity.XR.Management.dll"), "ok");
        WriteFile(Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll"), "ok");
        var present = XrPayloadBootstrap.EnsureInstalled(modDir, dataDir, bepDir, true, logs.Add);
        Check(present.Status == XrPayloadBootstrapStatus.Ready, "No CopyToGame is still Ready if target files already exist.");
    }
}
finally
{
    Directory.Delete(root, true);
}

Console.WriteLine($"{checks} source-linked XR payload bootstrap checks passed.");
