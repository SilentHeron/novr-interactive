using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using NOVR.Installer.Models;

namespace NOVR.Installer.Services;

public sealed class GameLocator
{
    private static readonly Regex VdfLibraryPathPattern = new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.Compiled);

    public IReadOnlyList<string> GetCandidatePaths()
    {
        var candidates = new List<string>();
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var envPath = Environment.GetEnvironmentVariable("NUCLEAR_OPTION_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            candidates.Add(envPath);
        }

        var steamRoots = new List<string>();
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            steamRoots.Add(@"C:\Program Files (x86)\Steam");
            steamRoots.Add(@"C:\Program Files\Steam");
            candidates.Add(@"C:\Program Files (x86)\Steam\steamapps\common\Nuclear Option");
            candidates.Add(@"C:\Program Files\Steam\steamapps\common\Nuclear Option");
            candidates.Add(@"D:\SteamLibrary\steamapps\common\Nuclear Option");
        }
        else
        {
            steamRoots.Add(Path.Combine(home, ".steam", "steam"));
            steamRoots.Add(Path.Combine(home, ".steam", "debian-installation"));
            steamRoots.Add(Path.Combine(home, ".local", "share", "Steam"));
            steamRoots.Add(Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"));
            candidates.Add(Path.Combine(home, "Locations", "NuclearOption", "Install"));
            candidates.Add(Path.Combine(home, ".steam", "steam", "steamapps", "common", "Nuclear Option"));
            candidates.Add(Path.Combine(home, ".steam", "debian-installation", "steamapps", "common", "Nuclear Option"));
            candidates.Add(Path.Combine(home, ".local", "share", "Steam", "steamapps", "common", "Nuclear Option"));
        }

        foreach (var steamRoot in steamRoots)
        {
            foreach (var libraryPath in ReadSteamLibraryFolders(steamRoot))
            {
                candidates.Add(Path.Combine(libraryPath, "steamapps", "common", "Nuclear Option"));
            }
        }

        return candidates
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public GameInstallInfo? FindGame()
    {
        var envPath = Environment.GetEnvironmentVariable("NUCLEAR_OPTION_GAME_DIR");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            var envInfo = Inspect(envPath);
            if (envInfo.IsValid)
                return envInfo;
        }

        var valid = GetCandidatePaths()
            .Select(Inspect)
            .Where(info => info.IsValid)
            .ToArray();

        // Prefer an active installation containing NuclearOption.exe over a leftover
        // Steam directory that only retained modded NuclearOption_Data/Managed files.
        return valid.FirstOrDefault(info => File.Exists(Path.Combine(info.GameDir, "NuclearOption.exe")))
               ?? valid.FirstOrDefault();
    }

    internal static IReadOnlyList<string> ReadSteamLibraryFolders(string steamRoot)
    {
        if (string.IsNullOrWhiteSpace(steamRoot))
            return Array.Empty<string>();

        var vdfCandidates = new[]
        {
            Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf"),
            Path.Combine(steamRoot, "config", "libraryfolders.vdf")
        };

        var vdfPath = vdfCandidates.FirstOrDefault(File.Exists);
        if (vdfPath is null)
            return Array.Empty<string>();

        try
        {
            var content = File.ReadAllText(vdfPath);
            var paths = new List<string>();
            foreach (Match match in VdfLibraryPathPattern.Matches(content))
            {
                var raw = match.Groups[1].Value.Replace(@"\\", @"\");
                if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    raw = raw.Replace('\\', '/');
                if (!string.IsNullOrWhiteSpace(raw))
                    paths.Add(raw);
            }
            return paths;
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    public GameInstallInfo Inspect(string gameDir)
    {
        var normalized = ExpandHome(gameDir.Trim().Trim('"'));
        var managedDir = Path.Combine(normalized, "NuclearOption_Data", "Managed");
        var isValid = Directory.Exists(managedDir);

        if (!isValid)
        {
            return new GameInstallInfo(normalized, false, false, InstallState.Unknown, "Nuclear Option was not found at this path.");
        }

        var bepInExCore = Path.Combine(normalized, "BepInEx", "core");
        var hasBepInEx = Directory.Exists(bepInExCore);
        var pluginDir = Path.Combine(normalized, "BepInEx", "plugins", InstallerConstants.ModFolderName);
        var patcherDir = Path.Combine(normalized, "BepInEx", "patchers", InstallerConstants.ModFolderName);
        var hasPlugin = Directory.Exists(pluginDir) && Directory.EnumerateFileSystemEntries(pluginDir).Any();
        var hasPatcher = Directory.Exists(patcherDir) && Directory.EnumerateFileSystemEntries(patcherDir).Any();

        var state = (hasPlugin, hasPatcher) switch
        {
            (true, true) => InstallState.FullyInstalled,
            (false, false) => InstallState.NotInstalled,
            _ => InstallState.PartiallyInstalled
        };

        return new GameInstallInfo(normalized, true, hasBepInEx, state, null);
    }

    private static string ExpandHome(string path)
    {
        if (path == "~")
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        if (path.StartsWith("~/", StringComparison.Ordinal))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        }

        return path;
    }
}
