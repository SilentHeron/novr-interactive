using System.Collections.Concurrent;
using System.IO.Compression;
using NOVR.Installer.ViewModels;

internal static class ViewModelChecks
{
    internal static async Task Run(string root, Action<bool, string> check)
    {
        // #18(c): AsyncCommand catches exceptions via onError instead of crashing async void.
        Exception? capturedError = null;
        var failingCommand = new AsyncCommand(
            () => Task.FromException(new InvalidOperationException("command exploded")),
            onError: ex => capturedError = ex);
        failingCommand.Execute(null);
        await WaitUntilAsync(() => capturedError is not null && failingCommand.CanExecute(null));
        check(capturedError is InvalidOperationException && capturedError.Message == "command exploded",
            "AsyncCommand catches async failures via onError and restores CanExecute");

        // Prepare two real temp game directories and a valid local NOVR package.
        var gameA = CreateGameDir(root, "vm-game-a", installed: true, versionText: "0.4.8.10");
        var gameB = CreateGameDir(root, "vm-game-b", installed: true, versionText: "0.4.8.10");
        var packagePath = CreatePackage(root, "vm-package.zip", "0.4.8.11");

        // #18(a): Under a SynchronizationContext, synchronous ProtonPrefixService progress and
        // late background progress callbacks must never overwrite "{installType} complete.".
        var previousContext = SynchronizationContext.Current;
        using var syncContext = new QueuedSyncContext();
        SynchronizationContext.SetSynchronizationContext(syncContext);
        try
        {
            var vm = new MainWindowViewModel { GamePath = gameA };
            vm.SetPackageBrowser(() => Task.FromResult<string?>(packagePath));
            vm.InstallPackageCommand.Execute(null);
            DrainWhile(syncContext, () => vm.IsBusy);
            syncContext.DrainAll();
            check(vm.Status == "Install complete.",
                $"local install keeps final status under SynchronizationContext (observed: {vm.Status})");
            check(vm.IsInstalledMode && !vm.ShowUninstallFinish && !vm.IsInstallMode,
                "local install leaves ViewModel synchronized in Installed mode");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        // #18(b): Changing GamePath while ShowUninstallFinish is active must clear ShowUninstallFinish,
        // reset RemoveBepInExOnFinish, resync IsInstalledMode, and never delete BepInEx from the new folder.
        var switchVm = new MainWindowViewModel { GamePath = gameA };
        switchVm.UninstallCommand.Execute(null);
        await WaitUntilAsync(() => !switchVm.IsBusy);
        check(switchVm.ShowUninstallFinish && !switchVm.IsInstalledMode && !switchVm.RemoveBepInExOnFinish,
            "uninstall enters Finish mode with RemoveBepInExOnFinish unchecked");
        switchVm.RemoveBepInExOnFinish = true;
        switchVm.GamePath = gameB;
        check(!switchVm.ShowUninstallFinish && !switchVm.RemoveBepInExOnFinish && switchVm.IsInstalledMode,
            "changing GamePath clears ShowUninstallFinish, resets RemoveBepInExOnFinish, and resyncs IsInstalledMode");
        check(!switchVm.FinishUninstallCommand.CanExecute(null),
            "FinishUninstallCommand is disabled after GamePath changes");
        switchVm.FinishUninstallCommand.Execute(null);
        await WaitUntilAsync(() => !switchVm.IsBusy);
        check(Directory.Exists(Path.Combine(gameB, "BepInEx", "core")),
            "Finish cannot delete BepInEx from a newly selected game folder");

        // #18(b): Installing a local package while ShowUninstallFinish is active clears ShowUninstallFinish
        // and syncs IsInstalledMode to true.
        var reinstallVm = new MainWindowViewModel { GamePath = gameB };
        reinstallVm.UninstallCommand.Execute(null);
        await WaitUntilAsync(() => !reinstallVm.IsBusy);
        reinstallVm.RemoveBepInExOnFinish = true;
        reinstallVm.SetPackageBrowser(() => Task.FromResult<string?>(packagePath));
        reinstallVm.InstallPackageCommand.Execute(null);
        await WaitUntilAsync(() => !reinstallVm.IsBusy);
        check(!reinstallVm.ShowUninstallFinish && !reinstallVm.RemoveBepInExOnFinish && reinstallVm.IsInstalledMode,
            "installing a local package clears ShowUninstallFinish, resets RemoveBepInExOnFinish, and restores IsInstalledMode");

        // #13: Startup scan recovers cleanly when version.txt is corrupt or empty.
        var corruptGame = CreateGameDir(root, "vm-corrupt-version", installed: true, versionText: "corrupt-version");
        var previousEnv = Environment.GetEnvironmentVariable("NUCLEAR_OPTION_GAME_DIR");
        try
        {
            Environment.SetEnvironmentVariable("NUCLEAR_OPTION_GAME_DIR", corruptGame);
            var scanVm = new MainWindowViewModel();
            await scanVm.InitializeAsync();
            check(scanVm.Status == "NOVR installed (unknown version)." && scanVm.IsInstalledMode,
                $"startup scan handles corrupt version.txt gracefully (observed: {scanVm.Status})");
        }
        finally
        {
            Environment.SetEnvironmentVariable("NUCLEAR_OPTION_GAME_DIR", previousEnv);
        }
    }

    private static string CreateGameDir(string root, string name, bool installed, string versionText)
    {
        var dir = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(dir, "NuclearOption_Data", "Managed"));
        Directory.CreateDirectory(Path.Combine(dir, "BepInEx", "core"));
        if (installed)
        {
            var pluginDir = Path.Combine(dir, "BepInEx", "plugins", "NOVR");
            var patcherDir = Path.Combine(dir, "BepInEx", "patchers", "NOVR");
            Directory.CreateDirectory(pluginDir);
            Directory.CreateDirectory(patcherDir);
            File.WriteAllText(Path.Combine(pluginDir, "NOVR.dll"), "plugin");
            File.WriteAllText(Path.Combine(pluginDir, "version.txt"), versionText);
            File.WriteAllText(Path.Combine(patcherDir, "NOVR.Patcher.dll"), "patcher");
        }
        return dir;
    }

    private static string CreatePackage(string root, string name, string version)
    {
        var path = Path.Combine(root, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryName, content) in new[]
        {
            ("plugins/NOVR/NOVR.dll", "plugin " + version),
            ("patchers/NOVR/NOVR.Patcher.dll", "patcher " + version),
            ("plugins/NOVR/version.txt", version)
        })
        {
            using var writer = new StreamWriter(zip.CreateEntry(entryName).Open());
            writer.Write(content);
        }
        return path;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Timed out waiting for installer ViewModel condition.");
            await Task.Delay(10);
        }
    }

    private static void DrainWhile(QueuedSyncContext context, Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Timed out pumping SynchronizationContext.");
            context.DrainOnce(25);
        }
    }

    private sealed class QueuedSyncContext : SynchronizationContext, IDisposable
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();
        private readonly AutoResetEvent _signal = new(false);

        public override void Post(SendOrPostCallback d, object? state)
        {
            _queue.Enqueue((d, state));
            _signal.Set();
        }

        public void DrainOnce(int timeoutMs)
        {
            if (!_queue.TryDequeue(out var item))
            {
                if (!_signal.WaitOne(timeoutMs) || !_queue.TryDequeue(out item))
                    return;
            }
            item.Callback(item.State);
        }

        public void DrainAll()
        {
            while (_queue.TryDequeue(out var item))
                item.Callback(item.State);
        }

        public void Dispose() => _signal.Dispose();
    }
}
