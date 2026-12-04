using System.IO.Compression;
using System.Text.Json;
using NOVR.Installer.Models;

namespace NOVR.Installer.Services;

public sealed class FileSystemInstaller
{
    public async Task InstallBepInExAsync(GameInstallInfo game, string bepInExZip, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report("Installing BepInEx...");
        await Task.Run(() =>
        {
            using var gameLock = AcquireGameLock(game);
            using var legacyLock = AcquireLegacyLock(game);
            ZipFile.ExtractToDirectory(bepInExZip, game.GameDir, overwriteFiles: true);
        }, cancellationToken);
    }

    private const string TransactionFolder = ".novr-update";
    private static readonly string[] DeployedXrPayloadFiles =
    [
        Path.Combine("Managed", "Unity.XR.Management.dll"),
        Path.Combine("Managed", "Unity.XR.OpenXR.dll"),
        Path.Combine("Plugins", "UnityOpenXR.dll"),
        Path.Combine("Plugins", "openxr_loader.dll"),
        Path.Combine("UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json")
    ];
    private sealed record InstallJournal(bool HadPlugin, bool HadPatcher);

    public async Task InstallOrUpdateNovrAsync(GameInstallInfo game, string novrZip, string releaseName, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report("Validating NOVR " + releaseName + "...");
        await Task.Run(() => InstallTransaction(game, novrZip, releaseName, progress, cancellationToken), cancellationToken);
    }

    private static void InstallTransaction(GameInstallInfo game, string zip, string release, IProgress<string> progress, CancellationToken cancellationToken)
    {
        // Validate before touching the live installation. Staging beside it keeps directory moves on one volume.
        NovrPackage.Validate(zip, release);
        using var gameLock = AcquireGameLock(game);
        EnsureNormalPath(game.BepInExDir);
        Directory.CreateDirectory(game.BepInExDir);
        using var installLock = AcquireLegacyLock(game);
        var transaction = Path.Combine(game.BepInExDir, TransactionFolder);
        EnsureNormalPath(transaction);
        EnsureNormalPath(Path.GetDirectoryName(game.PluginDir)!);
        EnsureNormalPath(game.PluginDir);
        EnsureNormalPath(Path.GetDirectoryName(game.PatcherDir)!);
        EnsureNormalPath(game.PatcherDir);
        RecoverTransaction(game, transaction, progress);
        // The UI check can become stale during downloads or another install.
        // Inspect the recovered live version while both installer locks are held.
        EnsureNotDowngrade(game, release);
        Directory.CreateDirectory(transaction);
        var staged = Path.Combine(transaction, "staged");
        try
        {
            NovrPackage.Extract(zip, staged, release, cancellationToken);
            File.WriteAllText(Path.Combine(staged, "plugins", "NOVR", InstallerConstants.VersionFileName), release);
            cancellationToken.ThrowIfCancellationRequested();
            var journal = new InstallJournal(Directory.Exists(game.PluginDir), Directory.Exists(game.PatcherDir));
            // Persist the journal before any installed file moves; a subsequent attempt can recover an interrupted update.
            WriteDurableText(Path.Combine(transaction, "journal.json"), JsonSerializer.Serialize(journal));
            progress.Report("Installing validated files; preserving your settings and other mods...");
            SwapDirectory(game.PluginDir, Path.Combine(staged, "plugins", "NOVR"), Path.Combine(transaction, "old-plugins"), journal.HadPlugin);
            cancellationToken.ThrowIfCancellationRequested();
            SwapDirectory(game.PatcherDir, Path.Combine(staged, "patchers", "NOVR"), Path.Combine(transaction, "old-patchers"), journal.HadPatcher);
            // Once committed, cleanup failure must not roll back a successful installation.
            WriteDurableText(Path.Combine(transaction, "committed"), release);
            DeployXrPayloadIfPresent(game, progress);
            RemoveDuplicatePluginCopies(game, progress);
        }
        catch (Exception installError)
        {
            try
            {
                RecoverTransaction(game, transaction, progress);
            }
            catch (Exception recoveryError)
            {
                throw new IOException("The update failed and automatic recovery could not finish. Your previous NOVR files are retained in " + transaction + ". Close the game and retry the installer. " + recoveryError.Message, installError);
            }
            throw;
        }
        try
        {
            TryDeleteDirectory(transaction);
        }
        catch (IOException) { progress.Report("NOVR installed. Previous-file cleanup will finish on the next update."); }
        catch (UnauthorizedAccessException) { progress.Report("NOVR installed. Previous-file cleanup will finish on the next update."); }
    }

    private static void EnsureNotDowngrade(GameInstallInfo game, string release)
    {
        var current = new GameLocator().Inspect(game.GameDir);
        // Keep existing partial-install and missing-metadata repair behavior.
        if (current.ModState != InstallState.FullyInstalled)
            return;
        if (current.Version is not { } installedVersion)
            return;
        var requestedVersion = new ReleaseVersion(release);
        if (installedVersion > requestedVersion)
            throw new InvalidOperationException($"Installed NOVR {installedVersion} is newer than {requestedVersion}. Choose a matching or newer NOVR package; the newer installation has been preserved.");
    }

    private static void WriteDurableText(string path, string content)
    {
        // Never leave a partially written journal or commit marker looking complete after a process interruption.
        var pending = path + ".writing";
        using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            using var writer = new StreamWriter(stream, leaveOpen: true);
            writer.Write(content);
            writer.Flush();
            stream.Flush(flushToDisk: true);
        }
        File.Move(pending, path);
    }

    private static void SwapDirectory(string target, string staged, string backup, bool existed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (existed)
            Directory.Move(target, backup);
        Directory.Move(staged, target);
    }

    private static void RecoverTransaction(GameInstallInfo game, string transaction, IProgress<string> progress)
    {
        if (!Directory.Exists(transaction))
            return;
        if (File.Exists(Path.Combine(transaction, "committed")))
        {
            TryDeleteDirectory(transaction);
            return;
        }
        var journalPath = Path.Combine(transaction, "journal.json");
        if (File.Exists(journalPath))
        {
            var journal = JsonSerializer.Deserialize<InstallJournal>(File.ReadAllText(journalPath))
                          ?? throw new IOException("Cannot read the previous update's recovery journal.");
            progress.Report("Restoring the previous NOVR installation...");
            RestoreDirectory(game.PluginDir, Path.Combine(transaction, "old-plugins"), journal.HadPlugin);
            RestoreDirectory(game.PatcherDir, Path.Combine(transaction, "old-patchers"), journal.HadPatcher);
        }
        TryDeleteDirectory(transaction);
    }

    private static void RestoreDirectory(string target, string backup, bool existed)
    {
        EnsureNormalPath(backup);
        if (Directory.Exists(backup))
        {
            TryDeleteDirectory(target);
            Directory.Move(backup, target);
        }
        else if (!existed)
            TryDeleteDirectory(target);
        else if (!Directory.Exists(target))
            throw new IOException("A previous NOVR directory is missing: " + target);
    }

    private static void EnsureNormalPath(string path)
    {
        // Game-library aliases are legitimate; only refuse links in the directories this installer owns or replaces.
        if (new DirectoryInfo(path).LinkTarget is not null)
            throw new IOException("NOVR cannot update a linked mod directory: " + path);
    }

    private static FileStream AcquireGameLock(GameInstallInfo game) =>
        new(Path.Combine(game.GameDir, ".novr-install.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    private static FileStream? AcquireLegacyLock(GameInstallInfo game)
    {
        EnsureNormalPath(game.BepInExDir);
        if (!Directory.Exists(game.BepInExDir))
            return null;
        // Also coordinate with older installers that only lock inside BepInEx.
        return new FileStream(Path.Combine(game.BepInExDir, ".novr-install.lock"),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    public async Task UninstallNovrAsync(GameInstallInfo game, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report("Removing NOVR files...");
        await Task.Run(() =>
        {
            using var gameLock = AcquireGameLock(game);
            using var legacyLock = AcquireLegacyLock(game);
            TryDeleteDirectory(game.PluginDir);
            TryDeleteDirectory(game.PatcherDir);
            TryDeleteDirectory(Path.Combine(game.BepInExDir, TransactionFolder));
            RemoveDeployedXrPayload(game);
        }, cancellationToken);
    }

    public async Task UninstallBepInExAsync(GameInstallInfo game, IProgress<string> progress, CancellationToken cancellationToken)
    {
        progress.Report("Removing BepInEx...");
        await Task.Run(() =>
        {
            using var gameLock = AcquireGameLock(game);
            // Reject an active legacy updater, then close this handle before
            // deleting its tree. Windows can keep deleted files pending while
            // handles remain open, preventing removal of the parent directory.
            // The stable game-root lock protects all current installer versions.
            AcquireLegacyLock(game)?.Dispose();
            TryDeleteDirectory(game.BepInExDir);
            TryDeleteFile(Path.Combine(game.GameDir, "winhttp.dll"));
            TryDeleteFile(Path.Combine(game.GameDir, "doorstop_config.ini"));
            RemoveDeployedXrPayload(game);
        }, cancellationToken);
    }

    private static void RemoveDeployedXrPayload(GameInstallInfo game)
    {
        var dataDir = Path.Combine(game.GameDir, "NuclearOption_Data");
        if (!Directory.Exists(dataDir))
        {
            return;
        }

        foreach (var relativePath in DeployedXrPayloadFiles)
        {
            TryDeleteFile(Path.Combine(dataDir, relativePath));
        }

        var openXrSubsystemDir = Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR");
        TryDeleteEmptyDirectory(openXrSubsystemDir);
        TryDeleteEmptyDirectory(Path.Combine(dataDir, "UnitySubsystems"));
    }

    private static void DeployXrPayloadIfPresent(GameInstallInfo game, IProgress<string> progress)
    {
        var copyToGameDir = Path.Combine(game.PatcherDir, "CopyToGame");
        var dataDir = Path.Combine(game.GameDir, "NuclearOption_Data");
        if (!Directory.Exists(copyToGameDir) || !Directory.Exists(dataDir))
            return;

        var mappings = new (string Source, string Target)[]
        {
            (Path.Combine(copyToGameDir, "Data", "Managed", "Unity.XR.Management.dll"), Path.Combine(dataDir, "Managed", "Unity.XR.Management.dll")),
            (Path.Combine(copyToGameDir, "Data", "Managed", "Unity.XR.OpenXR.dll"), Path.Combine(dataDir, "Managed", "Unity.XR.OpenXR.dll")),
            (Path.Combine(copyToGameDir, "Plugins", "x64", "UnityOpenXR.dll"), Path.Combine(dataDir, "Plugins", "UnityOpenXR.dll")),
            (Path.Combine(copyToGameDir, "Plugins", "x64", "openxr_loader.dll"), Path.Combine(dataDir, "Plugins", "openxr_loader.dll")),
            (Path.Combine(copyToGameDir, "Data", "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json"),
                Path.Combine(dataDir, "UnitySubsystems", "UnityOpenXR", "UnitySubsystemsManifest.json"))
        };

        if (mappings.Any(pair => !File.Exists(pair.Source)))
            return;

        try
        {
            var gamePluginsDir = Path.Combine(dataDir, "Plugins");
            if (Directory.Exists(gamePluginsDir))
            {
                RemoveLegacyNativePlugins(gamePluginsDir);
            }

            foreach (var (source, target) in mappings)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            progress.Report("NOVR installed; OpenXR runtime files will finish updating on next game launch (" + ex.Message + ").");
        }
    }

    private static void RemoveDuplicatePluginCopies(GameInstallInfo game, IProgress<string> progress)
    {
        var pluginsRoot = Path.Combine(game.BepInExDir, "plugins");
        if (!Directory.Exists(pluginsRoot))
            return;

        var canonicalPluginDir = Path.GetFullPath(game.PluginDir);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        try
        {
            var looseNovrDll = Path.Combine(pluginsRoot, "NOVR.dll");
            if (File.Exists(looseNovrDll))
            {
                File.Delete(looseNovrDll);
                progress.Report("Removed duplicate loose BepInEx/plugins/NOVR.dll.");
            }

            foreach (var subDir in Directory.GetDirectories(pluginsRoot))
            {
                var fullSubDir = Path.GetFullPath(subDir);
                if (string.Equals(fullSubDir, canonicalPluginDir, comparison))
                    continue;
                if (new DirectoryInfo(fullSubDir).LinkTarget is not null)
                    continue;

                var hasDuplicateNovr = Directory
                    .EnumerateFiles(fullSubDir, "*", SearchOption.AllDirectories)
                    .Any(file => string.Equals(Path.GetFileName(file), "NOVR.dll", StringComparison.OrdinalIgnoreCase));
                if (!hasDuplicateNovr)
                    continue;

                TryDeleteDirectory(fullSubDir);
                progress.Report("Removed duplicate NOVR plugin folder: " + Path.GetFileName(fullSubDir));
            }

            var disabledPluginsRoot = Path.Combine(game.BepInExDir, "disabledPlugins");
            if (Directory.Exists(disabledPluginsRoot))
            {
                var looseDisabledNovr = Path.Combine(disabledPluginsRoot, "NOVR.dll");
                if (File.Exists(looseDisabledNovr))
                    File.Delete(looseDisabledNovr);

                foreach (var disabledDir in Directory.GetDirectories(disabledPluginsRoot))
                {
                    if (new DirectoryInfo(disabledDir).LinkTarget is not null)
                        continue;
                    var hasNovr = Directory
                        .EnumerateFiles(disabledDir, "*", SearchOption.AllDirectories)
                        .Any(file => string.Equals(Path.GetFileName(file), "NOVR.dll", StringComparison.OrdinalIgnoreCase));
                    if (hasNovr)
                        TryDeleteDirectory(disabledDir);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            progress.Report("Could not remove a duplicate NOVR copy in BepInEx/plugins: " + ex.Message);
        }
    }

    private static void RemoveLegacyNativePlugins(string gamePluginsDir)
    {
        var rootFull = Path.GetFullPath(gamePluginsDir);
        foreach (var pluginPath in Directory.GetFiles(gamePluginsDir, "*.dll", SearchOption.AllDirectories))
        {
            var fileName = Path.GetFileName(pluginPath);
            if (!fileName.Equals("openvr_api.dll", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("XRSDKOpenVR.dll", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("openxr_loader.dll", StringComparison.OrdinalIgnoreCase) &&
                !fileName.Equals("UnityOpenXR.dll", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dirFull = Path.GetFullPath(Path.GetDirectoryName(pluginPath)!);
            var isOwnedRootPlugin = string.Equals(dirFull, rootFull, StringComparison.OrdinalIgnoreCase) &&
                                    (fileName.Equals("openxr_loader.dll", StringComparison.OrdinalIgnoreCase) ||
                                     fileName.Equals("UnityOpenXR.dll", StringComparison.OrdinalIgnoreCase));
            if (isOwnedRootPlugin)
                continue;

            TryDeleteFile(pluginPath);
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
        {
            Directory.Delete(path);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        Directory.Delete(path, recursive: true);
    }

    private static void TryDeleteFile(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
