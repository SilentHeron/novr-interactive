using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using NOVR.Installer.Models;
using NOVR.Installer.Services;

namespace NOVR.Installer.ViewModels;

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private readonly GameLocator _gameLocator = new();
    private readonly GitHubReleaseClient _releaseClient = new();
    private readonly FileSystemInstaller _installer = new();
    private readonly ProtonPrefixService _protonPrefixService = new();

    private GameInstallInfo? _gameInfo;
    private string _gamePath = string.Empty;
    private string _status = "Ready.";
    private string _details = string.Empty;
    private string _primaryActionText = "Install";
    private bool _isBusy;
    private bool _isInstalledMode;
    private bool _removeBepInExOnFinish;
    private bool _showUninstallFinish;
    private string? _uninstalledGameDir;
    private Func<Task<string?>>? _browseForFolderAsync;
    private Func<Task<string?>>? _browseForPackageAsync;

    public MainWindowViewModel()
    {
        PrimaryActionCommand = new AsyncCommand(PrimaryActionAsync, () => !IsBusy, OnCommandError);
        RepairUpdateCommand = new AsyncCommand(RepairUpdateAsync, () => !IsBusy && GameInfo?.IsValid == true, OnCommandError);
        UninstallCommand = new AsyncCommand(UninstallAsync, () => !IsBusy && GameInfo?.IsValid == true, OnCommandError);
        FinishUninstallCommand = new AsyncCommand(FinishUninstallAsync, () => !IsBusy && ShowUninstallFinish && GameInfo?.IsValid == true, OnCommandError);
        RescanCommand = new AsyncCommand(ScanAsync, () => !IsBusy, OnCommandError);
        BrowseCommand = new AsyncCommand(BrowseAsync, () => !IsBusy, OnCommandError);
        InstallPackageCommand = new AsyncCommand(InstallPackageAsync, () => !IsBusy && GameInfo?.IsValid == true, OnCommandError);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string GamePath
    {
        get => _gamePath;
        set
        {
            if (SetField(ref _gamePath, value))
            {
                _uninstalledGameDir = null;
                RemoveBepInExOnFinish = false;
                SetField(ref _showUninstallFinish, false, nameof(ShowUninstallFinish));
                _gameInfo = string.IsNullOrWhiteSpace(value) ? null : InspectSafe(value);
                OnPropertyChanged(nameof(GameInfo));
                RefreshMode();
            }
        }
    }

    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    public string Details
    {
        get => _details;
        private set => SetField(ref _details, value);
    }

    public string PrimaryActionText
    {
        get => _primaryActionText;
        private set => SetField(ref _primaryActionText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetField(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanEditGamePath));
                RaiseCommandStates();
            }
        }
    }

    public bool CanEditGamePath => !IsBusy;

    public bool IsInstalledMode
    {
        get => _isInstalledMode;
        private set
        {
            if (SetField(ref _isInstalledMode, value))
            {
                OnPropertyChanged(nameof(IsInstallMode));
            }
        }
    }

    public bool IsInstallMode => !IsInstalledMode && !ShowUninstallFinish;

    public bool ShowUninstallFinish
    {
        get => _showUninstallFinish;
        private set
        {
            if (SetField(ref _showUninstallFinish, value))
            {
                if (!value)
                {
                    _uninstalledGameDir = null;
                    RemoveBepInExOnFinish = false;
                }
                RefreshMode();
            }
        }
    }

    public bool RemoveBepInExOnFinish
    {
        get => _removeBepInExOnFinish;
        set => SetField(ref _removeBepInExOnFinish, value);
    }

    public GameInstallInfo? GameInfo
    {
        get => _gameInfo;
        private set
        {
            var changed = SetField(ref _gameInfo, value);
            if (value is not null && SetField(ref _gamePath, value.GameDir, nameof(GamePath)))
            {
                changed = true;
            }
            if (changed)
            {
                RefreshMode();
            }
        }
    }

    public ICommand PrimaryActionCommand
    {
        get;
    }
    public ICommand RepairUpdateCommand
    {
        get;
    }
    public ICommand UninstallCommand
    {
        get;
    }
    public ICommand FinishUninstallCommand
    {
        get;
    }
    public ICommand RescanCommand
    {
        get;
    }
    public ICommand BrowseCommand
    {
        get;
    }
    public ICommand InstallPackageCommand
    {
        get;
    }
    public void SetPackageBrowser(Func<Task<string?>> browse) => _browseForPackageAsync = browse;

    public void SetFolderBrowser(Func<Task<string?>> browseForFolderAsync)
    {
        _browseForFolderAsync = browseForFolderAsync;
    }

    // Opening the installer must work offline and leave the local-package button immediately available.
    public Task InitializeAsync() => ScanAsync();

    internal void ReportError(Exception ex) => OnCommandError(ex);

    private Task ScanAsync()
    {
        return RunBusyAsync(() =>
        {
            ClearUninstallFinishState();
            Status = "Searching for Nuclear Option...";
            var found = _gameLocator.FindGame();
            if (found is null)
            {
                GameInfo = null;
                GamePath = string.Empty;
                Status = "Nuclear Option was not found automatically.";
                Details = "Choose the game folder manually. It must contain NuclearOption_Data/Managed.";
                PrimaryActionText = "Install";
            }
            else
            {
                GameInfo = found;
                Status = found.ModState == InstallState.FullyInstalled
                    ? (found.Version is { } installedVersion
                        ? $"NOVR installed version: {installedVersion}"
                        : "NOVR installed (unknown version).")
                    : "Nuclear Option found.";
                Details = BuildDetails(found);
            }

            RefreshMode();
            return Task.CompletedTask;
        });
    }

    private Task BrowseAsync()
    {
        return RunBusyAsync(async () =>
        {
            if (_browseForFolderAsync is null)
            {
                Status = "Folder picker is unavailable. Paste the Nuclear Option path into the box.";
                return;
            }

            var path = await _browseForFolderAsync();
            if (!string.IsNullOrWhiteSpace(path))
            {
                ClearUninstallFinishState();
                GamePath = path;
                Status = "Selected game folder.";
                Details = BuildDetails(GameInfo);
            }
        });
    }

    private Task PrimaryActionAsync()
    {
        return InstallOrUpdateAsync(InstallType.Install);
    }

    private Task RepairUpdateAsync()
    {
        return InstallOrUpdateAsync(InstallType.Repair);
    }

    private Task InstallPackageAsync()
    {
        return RunBusyAsync(async () =>
        {
            if (_browseForPackageAsync is null)
                return;
            // Keep the chosen destination throughout the picker and installation.
            // A delayed dialog result must not install into a later selection.
            var info = ValidateSelectedGame();
            if (info is null)
                return;
            var path = await _browseForPackageAsync();
            if (!string.IsNullOrEmpty(path))
            {
                // The folder identity stays fixed, but another installer may
                // have changed its contents while the system picker was open.
                var current = ValidateGame(info.GameDir);
                if (current is not null)
                    await InstallOrUpdateCoreAsync(current, InstallType.Install, path);
            }
        });
    }

    private Task InstallOrUpdateAsync(InstallType installType)
    {
        return RunBusyAsync(async () =>
        {
            var info = ValidateSelectedGame();
            if (info is not null)
                await InstallOrUpdateCoreAsync(info, installType);
        });
    }

    // The caller owns RunBusyAsync for the complete picker/download/install flow.
    private async Task InstallOrUpdateCoreAsync(GameInstallInfo info, InstallType installType, string? localPackage = null)
    {
        ClearUninstallFinishState();
        var tempDir = Path.Combine(Path.GetTempPath(), "novr-installer-" + Guid.NewGuid().ToString("N"));

        try
        {
            string protonMessage;
            using (var progress = CreateProgress())
            {
                // One operation owns all downloaded files. Opening the installer
                // stays offline; a retry checks the release channel again.
                var package = localPackage ?? await _releaseClient.DownloadLatestNovrReleaseAsync(tempDir, progress, CancellationToken.None);
                var version = localPackage is null ? _releaseClient.FoundNOVRRelease : NovrPackage.ReadVersion(package);
                NovrPackage.Validate(package, version.ToString());
                if (info.ModState == InstallState.FullyInstalled && info.Version is { } installedVersion && installedVersion > version)
                    throw new InvalidOperationException($"Installed NOVR {installedVersion} is newer than {version}. Choose a matching or newer NOVR package; your installed files have not been changed.");

                if (!info.HasBepInEx)
                {
                    var bepInExZip = await _releaseClient.DownloadLatestBepInEx5Async(tempDir, progress, CancellationToken.None);
                    await _installer.InstallBepInExAsync(info, bepInExZip, progress, CancellationToken.None);
                    info = _gameLocator.Inspect(info.GameDir);
                }

                await _installer.InstallOrUpdateNovrAsync(
                    info,
                    package,
                    version.ToString(),
                    progress,
                    CancellationToken.None);

                protonMessage = await _protonPrefixService.TryConfigureWinHttpOverrideAsync(info, progress, CancellationToken.None);
            }

            GameInfo = _gameLocator.Inspect(info.GameDir);
            RefreshMode();
            Status = $"{installType} complete.";
            Details = BuildDetails(GameInfo) + Environment.NewLine + protonMessage;
        }
        finally
        {
            TryDeleteDirectory(tempDir);
        }
    }

    private Task UninstallAsync()
    {
        return RunBusyAsync(async () =>
        {
            var info = ValidateSelectedGame();
            if (info is null)
            {
                return;
            }

            using (var progress = CreateProgress())
            {
                await _installer.UninstallNovrAsync(info, progress, CancellationToken.None);
            }

            GameInfo = _gameLocator.Inspect(info.GameDir);
            _uninstalledGameDir = info.GameDir;
            RemoveBepInExOnFinish = false;
            ShowUninstallFinish = true;
            RefreshMode();
            Status = "NOVR was uninstalled.";
            Details = "Optionally remove BepInEx, then click Finish to return to the install screen.";
        });
    }

    private Task FinishUninstallAsync()
    {
        return RunBusyAsync(async () =>
        {
            var info = ValidateSelectedGame();
            if (info is null)
            {
                return;
            }

            if (!ShowUninstallFinish ||
                _uninstalledGameDir is null ||
                !string.Equals(info.GameDir, _uninstalledGameDir, StringComparison.OrdinalIgnoreCase))
            {
                ClearUninstallFinishState();
                RefreshMode();
                return;
            }

            if (RemoveBepInExOnFinish)
            {
                using var progress = CreateProgress();
                await _installer.UninstallBepInExAsync(info, progress, CancellationToken.None);
            }

            ClearUninstallFinishState();
            GameInfo = _gameLocator.Inspect(info.GameDir);
            RefreshMode();
            Status = "Ready to install.";
            Details = BuildDetails(GameInfo);
        });
    }

    private GameInstallInfo? ValidateSelectedGame() => ValidateGame(GamePath);

    private GameInstallInfo? ValidateGame(string gamePath)
    {
        if (string.IsNullOrWhiteSpace(gamePath))
        {
            Status = "Select your Nuclear Option folder first.";
            Details = "The selected path must contain NuclearOption_Data/Managed.";
            return null;
        }

        var info = _gameLocator.Inspect(gamePath);
        if (!info.IsValid)
        {
            Status = "Invalid Nuclear Option folder.";
            Details = info.Message ?? "The selected path must contain NuclearOption_Data/Managed.";
            GameInfo = info;
            return null;
        }

        GameInfo = info;
        return info;
    }

    private void RefreshMode()
    {
        if (ShowUninstallFinish)
        {
            IsInstalledMode = false;
            OnPropertyChanged(nameof(IsInstallMode));
            RaiseCommandStates();
            return;
        }

        IsInstalledMode = GameInfo?.ModState == InstallState.FullyInstalled;
        PrimaryActionText = GameInfo?.ModState == InstallState.PartiallyInstalled ? "Repair Install" : "Install";
        OnPropertyChanged(nameof(IsInstallMode));
        RaiseCommandStates();
    }

    private void ClearUninstallFinishState()
    {
        _uninstalledGameDir = null;
        RemoveBepInExOnFinish = false;
        ShowUninstallFinish = false;
    }

    private GameInstallInfo InspectSafe(string path)
    {
        try
        {
            return _gameLocator.Inspect(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new GameInstallInfo(path, false, false, InstallState.Unknown, ex.Message);
        }
    }

    private void OnCommandError(Exception ex)
    {
        Status = "Operation failed.";
        Details = ex.Message;
    }

    private ScopedProgress CreateProgress() => new(message => Status = message);

    private static string BuildDetails(GameInstallInfo? info)
    {
        if (info is null)
        {
            return "No game folder selected.";
        }

        return $"Channel: {InstallerConstants.ReleaseChannel}{Environment.NewLine}" +
               $"Game: {info.GameDir}{Environment.NewLine}" +
               $"BepInEx: {(info.HasBepInEx ? "installed" : "not installed")}{Environment.NewLine}" +
               $"NOVR: {info.ModState}";
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        try
        {
            IsBusy = true;
            await action();
        }
        catch (Exception ex)
        {
            Status = "Operation failed.";
            Details = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void RaiseCommandStates()
    {
        (PrimaryActionCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (RepairUpdateCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (UninstallCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (FinishUninstallCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (RescanCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (BrowseCommand as AsyncCommand)?.RaiseCanExecuteChanged();
        (InstallPackageCommand as AsyncCommand)?.RaiseCanExecuteChanged();
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class ScopedProgress : IProgress<string>, IDisposable
    {
        private readonly Action<string> _onReport;
        private readonly SynchronizationContext? _syncContext;
        private readonly int _ownerThreadId;
        private int _closed;

        public ScopedProgress(Action<string> onReport)
        {
            _onReport = onReport;
            _syncContext = SynchronizationContext.Current;
            _ownerThreadId = Environment.CurrentManagedThreadId;
        }

        public void Report(string value)
        {
            if (Volatile.Read(ref _closed) != 0)
            {
                return;
            }

            if (_syncContext is null || Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                _onReport(value);
                return;
            }

            _syncContext.Post(static state =>
            {
                var (self, message) = ((ScopedProgress, string))state!;
                if (Volatile.Read(ref self._closed) == 0)
                {
                    self._onReport(message);
                }
            }, (this, value));
        }

        public void Dispose()
        {
            Volatile.Write(ref _closed, 1);
        }
    }
}
