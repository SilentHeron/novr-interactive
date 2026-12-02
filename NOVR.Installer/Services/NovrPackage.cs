using System.IO.Compression;

namespace NOVR.Installer.Services;

/// <summary>Validates the whole archive before extracting the two owned install directories.</summary>
public static class NovrPackage
{
    private const long MaxExpandedBytes = 1024L * 1024 * 1024;
    private const int MaxVersionMetadataBytes = 4096;
    private const int MaxFiles = 10000;
    private static readonly string[] RequiredFiles = ["plugins/NOVR/NOVR.dll", "patchers/NOVR/NOVR.Patcher.dll"];

    public static ReleaseVersion ReadVersion(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var metadata = archive.GetEntry("plugins/NOVR/version.txt");
        if (metadata is null || metadata.Length < 0 || metadata.Length > MaxVersionMetadataBytes)
            throw new InvalidDataException("The selected package needs plugins/NOVR/version.txt identifying its release.");
        var text = ReadBoundedText(metadata, MaxVersionMetadataBytes,
            "The selected package needs plugins/NOVR/version.txt identifying its release.");
        var version = new ReleaseVersion(text);
        Inspect(archive, version.ToString(), MaxExpandedBytes, verifyOwnedStreams: false);
        return version;
    }

    public static void Validate(string path, string releaseName) => Validate(path, releaseName, MaxExpandedBytes);

    internal static void Validate(string path, string releaseName, long maxExpandedBytes)
    {
        using var archive = ZipFile.OpenRead(path);
        Inspect(archive, releaseName, maxExpandedBytes, verifyOwnedStreams: true);
    }

    internal static void Extract(string path, string destination, string releaseName, CancellationToken cancellationToken, long maxExpandedBytes = MaxExpandedBytes)
    {
        using var archive = ZipFile.OpenRead(path);
        Inspect(archive, releaseName, maxExpandedBytes, verifyOwnedStreams: false);
        long totalExtracted = 0;
        var buffer = new byte[81920];
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.FullName.EndsWith('/') || !IsOwnedFile(entry.FullName))
                continue;
            var target = Path.Combine(destination, entry.FullName.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            var entryBytes = CopyBounded(input, output, buffer, ref totalExtracted, maxExpandedBytes, cancellationToken);
            if (entryBytes != entry.Length)
                throw new InvalidDataException("NOVR package entry size does not match its archive header: " + entry.FullName + ".");
            if (entryBytes == 0 && RequiredFiles.Contains(entry.FullName, StringComparer.Ordinal))
                throw new InvalidDataException("NOVR package is missing " + entry.FullName + ".");
        }
    }

    private static void Inspect(ZipArchive archive, string releaseName, long maxExpandedBytes, bool verifyOwnedStreams)
    {
        var release = new ReleaseVersion(releaseName);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        if (archive.Entries.Count > MaxFiles)
            throw new InvalidDataException("NOVR package contains too many files.");
        foreach (var entry in archive.Entries)
        {
            var path = entry.FullName;
            // ZIP paths must work identically on Windows and Linux; refuse links and aliases.
            var parts = path.TrimEnd('/').Split('/');
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith('/') || path.Contains('\\') ||
                parts.Any(p => p.Length == 0 || p is "." or ".." || p.EndsWith(' ') || p.EndsWith('.') ||
                               p.Any(c => c < 32 || ":*?\"<>|".Contains(c))) ||
                ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                throw new InvalidDataException("NOVR package contains an unsafe path: " + path);
            if (!paths.Add(path.TrimEnd('/')))
                throw new InvalidDataException("NOVR package contains duplicate paths: " + path);
            if (entry.Length < 0 || entry.Length > maxExpandedBytes - expanded)
                throw new InvalidDataException("NOVR package expands beyond the supported size.");
            expanded += entry.Length;
            // Documentation may accompany a release. Only the two NOVR directories are installed.
            if ((path.StartsWith("plugins/", StringComparison.OrdinalIgnoreCase) || path.StartsWith("patchers/", StringComparison.OrdinalIgnoreCase)) &&
                path is not ("plugins/" or "patchers/" or "plugins/NOVR/" or "patchers/NOVR/") && !IsOwnedFile(path))
                throw new InvalidDataException("NOVR package contains another mod or an unexpected install path: " + path);
        }
        foreach (var required in RequiredFiles)
        {
            var entry = archive.GetEntry(required);
            if (entry is null || entry.Length == 0)
                throw new InvalidDataException("NOVR package is missing " + required + ".");
        }
        var metadata = archive.GetEntry("plugins/NOVR/version.txt");
        if (metadata is not null)
        {
            if (metadata.Length < 0 || metadata.Length > MaxVersionMetadataBytes)
                throw new InvalidDataException("NOVR version metadata is too large.");
            var text = ReadBoundedText(metadata, MaxVersionMetadataBytes, "NOVR version metadata is too large.");
            if (new ReleaseVersion(text) != release)
                throw new InvalidDataException("NOVR package version does not match the selected release.");
        }
        if (verifyOwnedStreams)
        {
            long totalActual = 0;
            var buffer = new byte[81920];
            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith('/') || !IsOwnedFile(entry.FullName))
                    continue;
                using var input = entry.Open();
                var entryBytes = CopyBounded(input, Stream.Null, buffer, ref totalActual, maxExpandedBytes, CancellationToken.None);
                if (entryBytes != entry.Length)
                    throw new InvalidDataException("NOVR package entry size does not match its archive header: " + entry.FullName + ".");
                if (entryBytes == 0 && RequiredFiles.Contains(entry.FullName, StringComparer.Ordinal))
                    throw new InvalidDataException("NOVR package is missing " + entry.FullName + ".");
            }
        }
    }

    private static string ReadBoundedText(ZipArchiveEntry entry, int maxBytes, string tooLargeMessage)
    {
        using var stream = entry.Open();
        var buffer = new byte[maxBytes + 1];
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
            if (read == 0)
                break;
            totalRead += read;
        }
        if (totalRead > maxBytes)
            throw new InvalidDataException(tooLargeMessage);
        if (totalRead != entry.Length)
            throw new InvalidDataException(tooLargeMessage);
        using var memory = new MemoryStream(buffer, 0, totalRead, writable: false);
        using var reader = new StreamReader(memory);
        return reader.ReadToEnd();
    }

    private static long CopyBounded(Stream input, Stream output, byte[] buffer, ref long totalExtracted, long maxExpandedBytes, CancellationToken cancellationToken)
    {
        long entryBytes = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var remaining = maxExpandedBytes - totalExtracted;
            var toRead = remaining >= buffer.Length ? buffer.Length : (int)(remaining + 1);
            var read = input.Read(buffer, 0, toRead);
            if (read == 0)
                return entryBytes;
            totalExtracted = checked(totalExtracted + read);
            if (totalExtracted > maxExpandedBytes)
                throw new InvalidDataException("NOVR package expands beyond the supported size.");
            if (!ReferenceEquals(output, Stream.Null))
                output.Write(buffer, 0, read);
            entryBytes += read;
        }
    }

    private static bool IsOwnedFile(string path) => path.StartsWith("plugins/NOVR/", StringComparison.Ordinal) ||
                                                   path.StartsWith("patchers/NOVR/", StringComparison.Ordinal);
}
