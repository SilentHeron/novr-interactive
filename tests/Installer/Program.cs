using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NOVR.Installer;
using NOVR.Installer.Models;
using NOVR.Installer.Services;

var checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
async Task Reject(Func<Task> action, string name)
{
    try
    {
        await action();
    }
    catch (Exception ex) when (ex is not TestFailure) { Check(true, name + " (" + ex.GetType().Name + ")"); return; }
    throw new TestFailure("Expected rejection: " + name);
}
void RejectSync(Action action, string name) => Reject(() => { action(); return Task.CompletedTask; }, name).GetAwaiter().GetResult();
var root = Path.Combine(Path.GetTempPath(), "novr-installer-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Check(new ReleaseVersion("v0.4.7.3\nmetadata") > new ReleaseVersion("0.4.7.2"), "four-part tags compare their revision");
    Check(new ReleaseVersion("0.4.7") == new ReleaseVersion("0.4.7.0"), "three- and four-part equivalents compare equally");
    Check(new ReleaseVersion("0.4.7").GetHashCode() == new ReleaseVersion("0.4.7.0").GetHashCode(), "version equality hash contract");
    Check(default(ReleaseVersion) < new ReleaseVersion("0.4.7.3"), "default version comparison is safe");
    foreach (var value in new[] { "", "0.4", "0.4.7.-1", "0.4.7.3-preview", "0.4.7.3.1" })
    {
        RejectSync(() => _ = new ReleaseVersion(value), "reject invalid tag " + value);
        Check(!ReleaseVersion.TryParse(value, out _), "TryParse rejects invalid tag " + value);
    }
    Check(!ReleaseVersion.TryParse(null, out _) && !ReleaseVersion.TryParse("   ", out _), "TryParse rejects null and whitespace");
    Check(ReleaseVersion.TryParse("v0.4.8.35\nmetadata", out var parsedVersion) && parsedVersion == new ReleaseVersion("0.4.8.35"),
        "TryParse parses valid release tag");

    var library = Path.Combine(root, "external Steam library", "steamapps");
    var protonGame = Path.Combine(library, "common", "Nuclear Option");
    var exactPrefix = Path.Combine(library, "compatdata", "2168680", "pfx");
    var unrelatedPrefix = Path.Combine(library, "compatdata", "999999", "pfx");
    Directory.CreateDirectory(protonGame);
    Directory.CreateDirectory(unrelatedPrefix);
    File.WriteAllText(Path.Combine(unrelatedPrefix, "user.reg"), "other game settings");
    Check(ProtonPrefixService.FindPrefix(protonGame) is null, "another game's prefix is never selected when Nuclear Option has none");
    Directory.CreateDirectory(exactPrefix);
    File.WriteAllText(Path.Combine(exactPrefix, "user.reg"), "Nuclear Option settings");
    Directory.SetLastWriteTimeUtc(exactPrefix, DateTime.UtcNow.AddDays(-1));
    Check(ProtonPrefixService.FindPrefix(protonGame) == exactPrefix, "selected external library resolves only app2168680 despite a newer unrelated prefix");
    Check(ProtonPrefixService.FindPrefix(protonGame + Path.DirectorySeparatorChar) == exactPrefix, "trailing game-directory separator resolves the same prefix");
    var otherLibraryGame = Path.Combine(root, "other library", "steamapps", "common", "Nuclear Option");
    Directory.CreateDirectory(otherLibraryGame);
    Check(ProtonPrefixService.FindPrefix(otherLibraryGame) is null, "missing selected-library prefix never falls back to another library");
    Check(ProtonPrefixService.FindPrefix(Path.Combine(root, "custom game")) is null, "custom installation receives guidance without guessing a Steam prefix");
    var guidance = ProtonPrefixService.SetupGuidance(protonGame, linux: true);
    Check(guidance.Contains("WINEDLLOVERRIDES=\"winhttp=n,b\" %command%") && guidance.Contains("Preserve existing launch options"), "Linux guidance gives the exact per-game override and preserves existing options");
    Check(guidance.Contains("Manual Proton setup") && guidance.Contains("has not changed Wine/Proton settings") && guidance.Contains(exactPrefix), "Linux result clearly reports a manual step and the matching prefix without claiming configuration");
    Check(ProtonPrefixService.SetupGuidance(otherLibraryGame, linux: true).Contains("No existing Nuclear Option prefix"), "missing prefix is reported honestly with launch-option guidance still available");
    Check(ProtonPrefixService.SetupGuidance("\0not a path", linux: false) == "Proton/Wine override is only needed on Linux.", "Windows behavior is unchanged and never inspects Proton paths");
    var prefixFiles = Directory.GetFiles(library, "*", SearchOption.AllDirectories).Order().ToArray();
    var prefixProgress = new List<string>();
    var prefixService = new ProtonPrefixService();
    var prefixResult = await prefixService.TryConfigureWinHttpOverrideAsync(
        new GameInstallInfo(protonGame, true, true, InstallState.FullyInstalled, null),
        new ImmediateProgress(prefixProgress.Add), default);
    Check(Directory.GetFiles(library, "*", SearchOption.AllDirectories).Order().SequenceEqual(prefixFiles) &&
          File.ReadAllText(Path.Combine(exactPrefix, "user.reg")) == "Nuclear Option settings" &&
          File.ReadAllText(Path.Combine(unrelatedPrefix, "user.reg")) == "other game settings", "actual installer setup leaves both registries and prefix files untouched");
    Check(prefixResult == ProtonPrefixService.SetupGuidance(protonGame, OperatingSystem.IsLinux()), "public setup path reports the current platform's guidance");
    if (OperatingSystem.IsLinux())
        Check(prefixProgress.Single().Contains("manual"), "Linux progress never presents automatic configuration as successful");
    else
        Check(prefixProgress.Count == 0, "Windows has no Proton setup progress or side effects");
    await Reject(() => prefixService.TryConfigureWinHttpOverrideAsync(
        new GameInstallInfo(protonGame, true, true, InstallState.FullyInstalled, null),
        new ImmediateProgress(_ => throw new TestFailure("Cancelled setup reported progress")), new CancellationToken(true)),
        "cancelled setup stops before inspecting or reporting Proton setup");

    var zip = MakeZip(root, "valid.zip");
    NovrPackage.Validate(zip, "v0.4.7.3");
    Check(true, "validate complete package");
    Check(NovrPackage.ReadVersion(zip).ToString() == "0.4.7.3", "offline package identifies own version");
    foreach (var (name, extra, omit) in new[] {
        ("traversal", "../outside.dll", ""), ("backslash", "plugins\\NOVR\\evil.dll", ""),
        ("absolute", "/tmp/evil.dll", ""), ("case alias", "plugins/NOVR/novr.dll", ""),
        ("other plugin", "plugins/Other/Other.dll", ""), ("colon", "plugins/NOVR/a:b.dll", ""),
        ("missing patcher", "", "patchers/NOVR/NOVR.Patcher.dll") })
    {
        var malformed = MakeZip(root, Guid.NewGuid() + ".zip", extra, omit);
        RejectSync(() => NovrPackage.Validate(malformed, "0.4.7.3"), name + " is refused before install");
    }
    RejectSync(() => NovrPackage.Validate(zip, "0.4.7.2"), "mismatched release metadata rejected");
    var linkZip = MakeZip(root, "link.zip");
    using (var archive = ZipFile.Open(linkZip, ZipArchiveMode.Update))
        archive.GetEntry("plugins/NOVR/NOVR.dll")!.ExternalAttributes = unchecked((int)0xA1FF0000);
    RejectSync(() => NovrPackage.Validate(linkZip, "0.4.7.3"), "archive symbolic links rejected");

    // #19: Enforce bounded version.txt (4096 B cap), expanded payload cap, and header/stream size agreement.
    var oversizedVersionZip = Path.Combine(root, "oversized-version.zip");
    using (var archive = ZipFile.Open(oversizedVersionZip, ZipArchiveMode.Create))
    {
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/NOVR.dll").Open()))
            w.Write("new-plugin");
        using (var w = new StreamWriter(archive.CreateEntry("patchers/NOVR/NOVR.Patcher.dll").Open()))
            w.Write("new-patcher");
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/version.txt").Open()))
            w.Write("0.4.7.3\n" + new string('a', 5000));
    }
    RejectSync(() => NovrPackage.ReadVersion(oversizedVersionZip), "oversized version.txt rejected by ReadVersion");
    RejectSync(() => NovrPackage.Validate(oversizedVersionZip, "0.4.7.3"), "oversized version.txt rejected by Validate");

    var forgedVersionZip = Path.Combine(root, "forged-version.zip");
    using (var archive = ZipFile.Open(forgedVersionZip, ZipArchiveMode.Create))
    {
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/NOVR.dll").Open()))
            w.Write("new-plugin");
        using (var w = new StreamWriter(archive.CreateEntry("patchers/NOVR/NOVR.Patcher.dll").Open()))
            w.Write("new-patcher");
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/version.txt").Open()))
            w.Write("0.4.7.3");
    }
    ForgeZipEntryLength(forgedVersionZip, "plugins/NOVR/version.txt", 32);
    RejectSync(() => NovrPackage.ReadVersion(forgedVersionZip), "forged-length version.txt rejected by ReadVersion");
    RejectSync(() => NovrPackage.Validate(forgedVersionZip, "0.4.7.3"), "forged-length version.txt rejected by Validate");

    var oversizedPayloadZip = Path.Combine(root, "oversized-payload.zip");
    using (var archive = ZipFile.Open(oversizedPayloadZip, ZipArchiveMode.Create))
    {
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/NOVR.dll").Open()))
            w.Write(new string('x', 2048));
        using (var w = new StreamWriter(archive.CreateEntry("patchers/NOVR/NOVR.Patcher.dll").Open()))
            w.Write("new-patcher");
        using (var w = new StreamWriter(archive.CreateEntry("plugins/NOVR/version.txt").Open()))
            w.Write("0.4.7.3");
    }
    RejectSync(() => NovrPackage.Validate(oversizedPayloadZip, "0.4.7.3", maxExpandedBytes: 512),
        "oversized payload rejected by Validate");
    RejectSync(() => NovrPackage.Extract(oversizedPayloadZip, Path.Combine(root, "oversized-extract"), "0.4.7.3", default, maxExpandedBytes: 512),
        "oversized payload rejected by Extract");

    var game = FixtureGame(root, "update");
    var installer = new FileSystemInstaller();
    var messages = new ImmediateProgress();
    await installer.InstallOrUpdateNovrAsync(game, zip, "0.4.7.3", messages, default);
    Check(File.ReadAllText(Path.Combine(game.PluginDir, "NOVR.dll")) == "new-plugin", "new plugin installed");
    Check(File.ReadAllText(Path.Combine(game.PatcherDir, "NOVR.Patcher.dll")) == "new-patcher", "new patcher installed");
    Check(!File.Exists(Path.Combine(game.PluginDir, "obsolete.dll")), "obsolete NOVR binaries removed");
    Check(File.ReadAllText(Path.Combine(game.BepInExDir, "config", "deltawing.novr.cfg")) == "user settings", "user settings preserved");
    Check(File.ReadAllText(Path.Combine(game.BepInExDir, "plugins", "AnotherMod", "Other.dll")) == "other mod", "other mods preserved");
    Check(!File.Exists(Path.Combine(game.BepInExDir, "docs", "guide.txt")), "documentation not copied into game");
    Check(!Directory.Exists(Path.Combine(game.BepInExDir, ".novr-update")), "successful transaction cleaned up");
    Check(File.ReadAllText(game.VersionFile) == "0.4.7.3", "committed version metadata matches package");

    // Direct CopyToGame deployment + duplicate NOVR plugin folder/loose DLL cleanup + VDF/FindGame preference.
    {
        var fullPayloadZip = Path.Combine(root, "full-payload.zip");
        using (var archive = ZipFile.Open(fullPayloadZip, ZipArchiveMode.Create))
        {
            foreach (var (file, content) in new[]
            {
                ("plugins/NOVR/NOVR.dll", "payload-plugin"),
                ("plugins/NOVR/version.txt", "0.4.8.39"),
                ("patchers/NOVR/NOVR.Patcher.dll", "payload-patcher"),
                ("patchers/NOVR/CopyToGame/Data/Managed/Unity.XR.Management.dll", "payload-mgmt"),
                ("patchers/NOVR/CopyToGame/Data/Managed/Unity.XR.OpenXR.dll", "payload-openxr"),
                ("patchers/NOVR/CopyToGame/Plugins/x64/UnityOpenXR.dll", "payload-unity-openxr"),
                ("patchers/NOVR/CopyToGame/Plugins/x64/openxr_loader.dll", "payload-loader"),
                ("patchers/NOVR/CopyToGame/Data/UnitySubsystems/UnityOpenXR/UnitySubsystemsManifest.json", "payload-manifest")
            })
            {
                using var writer = new StreamWriter(archive.CreateEntry(file).Open());
                writer.Write(content);
            }
        }

        var coexisting = FixtureGame(root, "nomm-coexisting");
        var coexistingData = Path.Combine(coexisting.GameDir, "NuclearOption_Data");
        Directory.CreateDirectory(Path.Combine(coexistingData, "Managed"));
        File.WriteAllText(Path.Combine(coexistingData, "Managed", "Unity.XR.OpenXR.dll"), "mismatched-stale-openxr");
        var nommDuplicateDir = Path.Combine(coexisting.BepInExDir, "plugins", "NOVR Interactive", "plugins", "NOVR");
        Directory.CreateDirectory(nommDuplicateDir);
        File.WriteAllText(Path.Combine(nommDuplicateDir, "NOVR.dll"), "stale-nomm-novr");
        File.WriteAllText(Path.Combine(coexisting.BepInExDir, "plugins", "NOVR.dll"), "loose-novr");
        Directory.CreateDirectory(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR"));
        File.WriteAllText(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR", "NOVR.dll"), "disabled-novr");

        Directory.CreateDirectory(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR Interactive"));
        File.WriteAllText(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR Interactive", "NOVR.dll"), "disabled-nomm-novr");
        Directory.CreateDirectory(Path.Combine(coexistingData, "Plugins", "x86_64"));
        File.WriteAllText(Path.Combine(coexistingData, "Plugins", "x86_64", "openvr_api.dll"), "legacy-openvr");

        await installer.InstallOrUpdateNovrAsync(coexisting, fullPayloadZip, "0.4.8.39", messages, default);
        Check(File.ReadAllText(Path.Combine(coexistingData, "Managed", "Unity.XR.OpenXR.dll")) == "payload-openxr" &&
              File.ReadAllText(Path.Combine(coexistingData, "Managed", "Unity.XR.Management.dll")) == "payload-mgmt" &&
              File.ReadAllText(Path.Combine(coexistingData, "Plugins", "openxr_loader.dll")) == "payload-loader" &&
              File.ReadAllText(Path.Combine(coexistingData, "Plugins", "UnityOpenXR.dll")) == "payload-unity-openxr" &&
              File.ReadAllText(Path.Combine(coexistingData, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json")) == "payload-manifest" &&
              !File.Exists(Path.Combine(coexistingData, "Plugins", "x86_64", "openvr_api.dll")),
            "installer deploys CopyToGame payload directly into NuclearOption_Data while game is closed");
        Check(!Directory.Exists(Path.Combine(coexisting.BepInExDir, "plugins", "NOVR Interactive")) &&
              !File.Exists(Path.Combine(coexisting.BepInExDir, "plugins", "NOVR.dll")) &&
              !Directory.Exists(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR")) &&
              !Directory.Exists(Path.Combine(coexisting.BepInExDir, "disabledPlugins", "NOVR Interactive")) &&
              File.ReadAllText(Path.Combine(coexisting.BepInExDir, "plugins", "AnotherMod", "Other.dll")) == "other mod",
            "installer removes duplicate NOMM/loose/disabled NOVR copies while preserving unrelated mods");

        var fakeSteam = Path.Combine(root, "fake-steam");
        Directory.CreateDirectory(Path.Combine(fakeSteam, "steamapps"));
        var secondaryLib = Path.Combine(root, "secondary-steam-lib");
        File.WriteAllText(Path.Combine(fakeSteam, "steamapps", "libraryfolders.vdf"),
            "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + secondaryLib.Replace(@"\", @"\\") + "\"\n\t}\n}\n");
        var parsedLibs = GameLocator.ReadSteamLibraryFolders(fakeSteam);
        Check(parsedLibs.Count == 1 && Path.GetFullPath(parsedLibs[0]) == Path.GetFullPath(secondaryLib),
            "GameLocator parses secondary Steam library paths from libraryfolders.vdf");
    }

    var broken = FixtureGame(root, "failed-second-swap");
    var sabotage = new ImmediateProgress(message =>
    {
        if (message.StartsWith("Installing validated"))
            Directory.Delete(Path.Combine(broken.BepInExDir, ".novr-update", "staged", "patchers", "NOVR"), true);
    });
    await Reject(() => installer.InstallOrUpdateNovrAsync(broken, zip, "0.4.7.3", sabotage, default), "failure after first swap reported");
    Check(IsOld(broken.PluginDir, "NOVR.dll") && IsOld(broken.PatcherDir, "NOVR.Patcher.dll"), "both directories restored after second swap fails");
    Check(File.Exists(Path.Combine(broken.PluginDir, "obsolete.dll")), "rollback retains previous ancillary files");
    Check(!Directory.Exists(Path.Combine(broken.BepInExDir, ".novr-update")), "rolled-back transaction cleaned up");

    var cancelled = FixtureGame(root, "cancelled");
    using var cancellation = new CancellationTokenSource();
    var cancelProgress = new ImmediateProgress(message => { if (message.StartsWith("Installing validated")) cancellation.Cancel(); });
    await Reject(() => installer.InstallOrUpdateNovrAsync(cancelled, zip, "0.4.7.3", cancelProgress, cancellation.Token), "cancellation during swap reported");
    Check(IsOld(cancelled.PluginDir, "NOVR.dll") && IsOld(cancelled.PatcherDir, "NOVR.Patcher.dll"), "cancellation restores previous installation");

    var interrupted = FixtureGame(root, "interrupted");
    var transaction = Path.Combine(interrupted.BepInExDir, ".novr-update");
    Directory.CreateDirectory(transaction);
    File.WriteAllText(Path.Combine(transaction, "journal.json"), "{\"HadPlugin\":true,\"HadPatcher\":true}");
    Directory.Move(interrupted.PluginDir, Path.Combine(transaction, "old-plugins"));
    Directory.CreateDirectory(interrupted.PluginDir);
    File.WriteAllText(Path.Combine(interrupted.PluginDir, "NOVR.dll"), "interrupted new plugin");
    var recovered = false;
    await installer.InstallOrUpdateNovrAsync(interrupted, zip, "0.4.7.3", new ImmediateProgress(message =>
    {
        if (message.StartsWith("Installing validated"))
            recovered = IsOld(interrupted.PluginDir, "NOVR.dll") && IsOld(interrupted.PatcherDir, "NOVR.Patcher.dll");
    }), default);
    Check(recovered, "interrupted previous transaction restored before next update");
    Check(File.ReadAllText(Path.Combine(interrupted.PluginDir, "NOVR.dll")) == "new-plugin", "update proceeds after recovery");

    var partialJournal = FixtureGame(root, "interrupted-journal");
    var partialTransaction = Path.Combine(partialJournal.BepInExDir, ".novr-update");
    Directory.CreateDirectory(partialTransaction);
    File.WriteAllText(Path.Combine(partialTransaction, "journal.json.writing"), "{incomplete");
    await installer.InstallOrUpdateNovrAsync(partialJournal, zip, "0.4.7.3", messages, default);
    Check(File.ReadAllText(Path.Combine(partialJournal.PluginDir, "NOVR.dll")) == "new-plugin", "incomplete journal write can be retried without changing old files first");

    var locked = FixtureGame(root, "concurrent");
    using (var heldLock = new FileStream(Path.Combine(locked.BepInExDir, ".novr-install.lock"), FileMode.Create, FileAccess.Write, FileShare.None))
        await Reject(() => installer.InstallOrUpdateNovrAsync(locked, zip, "0.4.7.3", messages, default), "concurrent update rejected");
    Check(IsOld(locked.PluginDir, "NOVR.dll"), "concurrent update leaves live files untouched");

    var updateDuringRemoval = FixtureGame(root, "uninstall-during-update");
    var attemptedRemoval = false;
    await installer.InstallOrUpdateNovrAsync(updateDuringRemoval, zip, "0.4.7.3", new ImmediateProgress(message =>
    {
        if (!message.StartsWith("Installing validated"))
            return;
        attemptedRemoval = true;
        var secondInstaller = new FileSystemInstaller();
        Reject(() => secondInstaller.UninstallNovrAsync(updateDuringRemoval, messages, default), "second installer cannot remove NOVR during an active update").GetAwaiter().GetResult();
        Reject(() => secondInstaller.UninstallBepInExAsync(updateDuringRemoval, messages, default), "second installer cannot remove BepInEx during an active update").GetAwaiter().GetResult();
    }), default);
    Check(attemptedRemoval && File.ReadAllText(Path.Combine(updateDuringRemoval.PluginDir, "NOVR.dll")) == "new-plugin" &&
          File.ReadAllText(Path.Combine(updateDuringRemoval.PatcherDir, "NOVR.Patcher.dll")) == "new-patcher", "active update completes with its plugin and patcher intact after blocked removals");

    var bootstrapZip = Path.Combine(root, "bepinex-fixture.zip");
    using (var archive = ZipFile.Open(bootstrapZip, ZipArchiveMode.Create))
    {
        using var writer = new StreamWriter(archive.CreateEntry("winhttp.dll").Open());
        writer.Write("new bootstrap");
    }
    foreach (var legacy in new[] { false, true })
    {
        var busy = FixtureGame(root, legacy ? "legacy-lock" : "game-root-lock");
        var bootstrap = Path.Combine(busy.GameDir, "winhttp.dll");
        File.WriteAllText(bootstrap, "old bootstrap");
        var lockDirectory = legacy ? busy.BepInExDir : busy.GameDir;
        using (var held = new FileStream(Path.Combine(lockDirectory, ".novr-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            var label = legacy ? "legacy updater lock" : "game-root operation lock";
            await Reject(() => installer.InstallOrUpdateNovrAsync(busy, zip, "0.4.7.3", messages, default), label + " rejects update");
            await Reject(() => installer.UninstallNovrAsync(busy, messages, default), label + " rejects NOVR removal");
            await Reject(() => installer.UninstallBepInExAsync(busy, messages, default), label + " rejects full BepInEx removal");
            await Reject(() => installer.InstallBepInExAsync(busy, bootstrapZip, messages, default), label + " rejects bootstrap replacement");
        }
        Check(IsOld(busy.PluginDir, "NOVR.dll") && IsOld(busy.PatcherDir, "NOVR.Patcher.dll") &&
              File.ReadAllText(bootstrap) == "old bootstrap" &&
              File.ReadAllText(Path.Combine(busy.BepInExDir, "config", "deltawing.novr.cfg")) == "user settings", "blocked mutations preserve all installed content for " + lockDirectory);
        using var rootLock = new FileStream(Path.Combine(busy.GameDir, ".novr-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        using var oldLock = new FileStream(Path.Combine(busy.BepInExDir, ".novr-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        Check(true, "failed operation releases both locks for a later attempt");
    }

    var removeMod = FixtureGame(root, "remove-novr");
    // #12: Simulate a prior failed update journal (.novr-update) and deployed XR payload in NuclearOption_Data/.
    var staleTransaction = Path.Combine(removeMod.BepInExDir, ".novr-update");
    Directory.CreateDirectory(staleTransaction);
    File.WriteAllText(Path.Combine(staleTransaction, "journal.json"), "{\"HadPlugin\":true,\"HadPatcher\":true}");
    var dataDir = Path.Combine(removeMod.GameDir, "NuclearOption_Data");
    Directory.CreateDirectory(Path.Combine(dataDir, "Managed"));
    Directory.CreateDirectory(Path.Combine(dataDir, "Plugins"));
    Directory.CreateDirectory(Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR"));
    var xrPayloadPaths = new[]
    {
        Path.Combine(dataDir, "Managed", "Unity.XR.Management.dll"),
        Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll"),
        Path.Combine(dataDir, "Plugins", "UnityOpenXR.dll"),
        Path.Combine(dataDir, "Plugins", "openxr_loader.dll"),
        Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json")
    };
    foreach (var payloadPath in xrPayloadPaths)
        File.WriteAllText(payloadPath, "xr-payload");
    var gameAssembly = Path.Combine(dataDir, "Managed", "Assembly-CSharp.dll");
    var otherNative = Path.Combine(dataDir, "Plugins", "OtherNative.dll");
    File.WriteAllText(gameAssembly, "game-managed");
    File.WriteAllText(otherNative, "game-native");
    await installer.UninstallNovrAsync(removeMod, messages, default);
    Check(!Directory.Exists(removeMod.PluginDir) && !Directory.Exists(removeMod.PatcherDir) && !Directory.Exists(staleTransaction),
        "NOVR removal succeeds and removes .novr-update recovery folder");
    Check(xrPayloadPaths.All(p => !File.Exists(p)) && !Directory.Exists(Path.Combine(dataDir, "UnitySubsystems")),
        "NOVR removal cleans up deployed XR payload files and empty UnitySubsystems directory");
    Check(File.ReadAllText(gameAssembly) == "game-managed" && File.ReadAllText(otherNative) == "game-native",
        "NOVR removal preserves unrelated game assemblies and native plugins");
    Check(File.ReadAllText(Path.Combine(removeMod.BepInExDir, "config", "deltawing.novr.cfg")) == "user settings" &&
          File.Exists(Path.Combine(removeMod.BepInExDir, "plugins", "AnotherMod", "Other.dll")), "NOVR removal retains settings and other mods");
    await installer.InstallOrUpdateNovrAsync(removeMod, zip, "0.4.7.3", messages, default);
    Check(File.ReadAllText(Path.Combine(removeMod.PluginDir, "NOVR.dll")) == "new-plugin",
        "reinstall succeeds cleanly after uninstalling over a stale .novr-update journal");
    var removeAll = FixtureGame(root, "remove-bepinex");
    File.WriteAllText(Path.Combine(removeAll.GameDir, "winhttp.dll"), "bootstrap");
    File.WriteAllText(Path.Combine(removeAll.GameDir, "doorstop_config.ini"), "bootstrap config");
    File.WriteAllText(Path.Combine(removeAll.GameDir, "NuclearOption.exe"), "game");
    await installer.UninstallBepInExAsync(removeAll, messages, default);
    Check(!Directory.Exists(removeAll.BepInExDir) && !File.Exists(Path.Combine(removeAll.GameDir, "winhttp.dll")) &&
          !File.Exists(Path.Combine(removeAll.GameDir, "doorstop_config.ini")), "BepInEx removal completes without a pending legacy-lock handle in its tree");
    Check(File.ReadAllText(Path.Combine(removeAll.GameDir, "NuclearOption.exe")) == "game" &&
          File.Exists(Path.Combine(removeAll.GameDir, ".novr-install.lock")), "full removal preserves the game and stable operation-lock path");
    using (var released = new FileStream(Path.Combine(removeAll.GameDir, ".novr-install.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        Check(true, "full removal releases the surviving game-root lock");
    await installer.UninstallNovrAsync(removeAll, messages, default);
    await installer.UninstallBepInExAsync(removeAll, messages, default);
    Check(!Directory.Exists(removeAll.BepInExDir), "repeated removal does not recreate BepInEx for its legacy lock");

    await InstallVersionChecks.Run(root, Check);
    await ReleaseSelectionChecks.Run(root, Check);
    await ViewModelChecks.Run(root, Check);

    var bytes = File.ReadAllBytes(zip);
    var hash = Convert.ToHexString(SHA256.HashData(bytes));
    var releaseName = "NOVR-Interactive-0.4.7.3.zip";
    var urls = new List<string>();
    var client = MockClient(hash, bytes, releaseName, urls: urls);
    var downloaded = await client.DownloadLatestNovrReleaseAsync(Path.Combine(root, "download"), messages, default);
    Check(File.ReadAllBytes(downloaded).SequenceEqual(bytes), "verified release downloaded intact");
    Check(client.FoundNOVRRelease == new ReleaseVersion("0.4.7.3"), "verified release version published after download");
    Check(urls[0] == "https://api.github.com/repos/SilentHeron/novr-interactive/releases?per_page=100&page=1", "only fork channel queried");
    Check(urls.All(u => !u.Contains("InfernoSuperNova")), "no upstream fallback requests");
    var badHashClient = MockClient(new string('0', 64), bytes, releaseName);
    var badDir = Path.Combine(root, "bad-hash");
    await Reject(() => badHashClient.DownloadLatestNovrReleaseAsync(badDir, messages, default), "hash mismatch refused");
    Check(!Directory.EnumerateFiles(badDir).Any(), "failed downloads remove partial files");
    Check(badHashClient.FoundNOVRRelease == new ReleaseVersion("0.0.0"), "failed checksum does not publish found version");
    var noHash = MockClient(null, bytes, releaseName);
    await Reject(() => noHash.DownloadLatestNovrReleaseAsync(Path.Combine(root, "no-hash"), messages, default), "release with no checksum refused");
    var sidecar = MockClient(null, bytes, releaseName, hash + "  " + releaseName + "\n");
    var sidecarPath = await sidecar.DownloadLatestNovrReleaseAsync(Path.Combine(root, "sidecar"), messages, default);
    Check(File.Exists(sidecarPath), "standard SHA-256 sidecar supported");
    var wrongFile = MockClient(null, bytes, releaseName, hash + "  another.zip\n");
    await Reject(() => wrongFile.DownloadLatestNovrReleaseAsync(Path.Combine(root, "wrong-sidecar"), messages, default), "checksum for another filename rejected");
    var wrongZip = MockClient(hash, bytes, "AnotherMod.zip");
    await Reject(() => wrongZip.DownloadLatestNovrReleaseAsync(Path.Combine(root, "wrong-package"), messages, default), "unrelated ZIP asset never selected");
    var requests = new List<string>();
    var missing = new GitHubReleaseClient(new HttpClient(new MockHandler(request => { requests.Add(request.RequestUri!.ToString()); return new HttpResponseMessage(HttpStatusCode.NotFound); })));
    await Reject(() => missing.DownloadLatestNovrReleaseAsync(Path.Combine(root, "missing-release"), messages, default), "unpublished fork release fails safely");
    Check(requests.Count == 1 && requests[0].Contains("SilentHeron/novr-interactive"), "unpublished fork never falls back upstream");

    if (args.Length > 0)
    {
        NovrPackage.Validate(args[0], NovrPackage.ReadVersion(args[0]).ToString());
        Check(true, "provided real package passes archive validation");
    }
    Console.WriteLine($"{checks} installer checks passed; all filesystem writes stayed in {root}.");
}
finally { Directory.Delete(root, true); }

static void ForgeZipEntryLength(string zipPath, string entryName, uint forgedLength)
{
    var data = File.ReadAllBytes(zipPath);
    var nameBytes = Encoding.UTF8.GetBytes(entryName);
    var patched = 0;
    for (var i = 0; i <= data.Length - 30; i++)
    {
        var signature = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i, 4));
        if (signature == 0x04034B50 && i + 30 + nameBytes.Length <= data.Length)
        {
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + 26, 2));
            if (nameLen == nameBytes.Length && data.AsSpan(i + 30, nameLen).SequenceEqual(nameBytes))
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i + 22, 4), forgedLength);
                patched++;
            }
        }
        else if (signature == 0x02014B50 && i + 46 + nameBytes.Length <= data.Length)
        {
            var nameLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + 28, 2));
            if (nameLen == nameBytes.Length && data.AsSpan(i + 46, nameLen).SequenceEqual(nameBytes))
            {
                BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(i + 24, 4), forgedLength);
                patched++;
            }
        }
    }
    if (patched < 2)
        throw new InvalidOperationException("Failed to locate ZIP headers for " + entryName);
    File.WriteAllBytes(zipPath, data);
}
static bool IsOld(string directory, string name) => File.Exists(Path.Combine(directory, name)) && File.ReadAllText(Path.Combine(directory, name)) == "old";
static GameInstallInfo FixtureGame(string root, string name)
{
    var game = new GameInstallInfo(Path.Combine(root, name), true, true, InstallState.FullyInstalled, null);
    Directory.CreateDirectory(game.PluginDir);
    Directory.CreateDirectory(game.PatcherDir);
    File.WriteAllText(Path.Combine(game.PluginDir, "NOVR.dll"), "old");
    File.WriteAllText(Path.Combine(game.PluginDir, "obsolete.dll"), "old");
    File.WriteAllText(Path.Combine(game.PatcherDir, "NOVR.Patcher.dll"), "old");
    Directory.CreateDirectory(Path.Combine(game.BepInExDir, "config"));
    File.WriteAllText(Path.Combine(game.BepInExDir, "config", "deltawing.novr.cfg"), "user settings");
    Directory.CreateDirectory(Path.Combine(game.BepInExDir, "plugins", "AnotherMod"));
    File.WriteAllText(Path.Combine(game.BepInExDir, "plugins", "AnotherMod", "Other.dll"), "other mod");
    return game;
}
static string MakeZip(string root, string name, string extra = "", string omit = "")
{
    var path = Path.Combine(root, name);
    using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
    foreach (var (file, content) in new[] { ("plugins/NOVR/NOVR.dll", "new-plugin"), ("patchers/NOVR/NOVR.Patcher.dll", "new-patcher"), ("plugins/NOVR/version.txt", "0.4.7.3"), ("docs/guide.txt", "guide"), ("config/deltawing.novr.cfg", "package default settings") })
    {
        if (file == omit)
            continue;
        using var writer = new StreamWriter(archive.CreateEntry(file).Open());
        writer.Write(content);
    }
    if (extra.Length > 0)
    {
        using var writer = new StreamWriter(archive.CreateEntry(extra).Open());
        writer.Write("extra");
    }
    return path;
}
static GitHubReleaseClient MockClient(string? hash, byte[] bytes, string name, string? sidecar = null, List<string>? urls = null)
{
    var assets = new List<object> { new { name, browser_download_url = "https://github.com/SilentHeron/novr-interactive/releases/download/v0.4.7.3/" + name, digest = hash is null ? null : "sha256:" + hash } };
    if (sidecar is not null)
        assets.Add(new
        {
            name = name + ".sha256",
            browser_download_url = "https://github.com/SilentHeron/novr-interactive/releases/download/v0.4.7.3/" + name + ".sha256"
        });
    return new GitHubReleaseClient(new HttpClient(new MockHandler(request =>
    {
        var url = request.RequestUri!.ToString();
        urls?.Add(url);
        if (url.StartsWith("https://api.github.com/"))
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new[] { new { tag_name = "v0.4.7.3", assets } })) };
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = url.EndsWith(".sha256") ? new StringContent(sidecar!) : new ByteArrayContent(bytes) };
    })));
}
sealed class ImmediateProgress(Action<string>? callback = null) : IProgress<string>
{
    public void Report(string value) => callback?.Invoke(value);
}
sealed class MockHandler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(send(request));
}
sealed class TestFailure(string message) : Exception(message);
