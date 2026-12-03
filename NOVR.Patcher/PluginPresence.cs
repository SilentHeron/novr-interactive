using System;
using System.IO;

internal static class PluginPresence
{
    internal static bool IsEnabled(string patcherDirectory)
    {
        if (string.IsNullOrWhiteSpace(patcherDirectory))
            return true;
        var patchersRoot = FindPatchersRoot(patcherDirectory);
        if (patchersRoot == null)
            return true;
        var bepInExRoot = Path.GetDirectoryName(patchersRoot);
        if (string.IsNullOrEmpty(bepInExRoot))
            return true;
        var pluginsDir = Path.Combine(bepInExRoot, "plugins");
        if (!Directory.Exists(pluginsDir))
            return true;
        foreach (var file in Directory.EnumerateFiles(pluginsDir, "*", SearchOption.AllDirectories))
            if (string.Equals(Path.GetFileName(file), "NOVR.dll", StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static string? FindPatchersRoot(string start)
    {
        var current = Path.GetFullPath(start.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        for (var depth = 0; depth < 3 && !string.IsNullOrEmpty(current); depth++)
        {
            if (string.Equals(Path.GetFileName(current), "patchers", StringComparison.OrdinalIgnoreCase))
                return current;
            current = Path.GetDirectoryName(current);
        }
        return null;
    }
}
