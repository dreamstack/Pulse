using Pulse.Core;

namespace Pulse.Storage;

internal sealed class StoragePolicy(IStorageFileSystem filesystem, ScanOptions options)
{
    internal static bool Normalize(string? input, out string path)
    {
        path = "";
        if (string.IsNullOrEmpty(input) || !Path.IsPathFullyQualified(input)) return false;
        try
        {
            var candidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input));
            if (candidate.Length < 3 || !char.IsAsciiLetter(candidate[0]) || candidate[1] != ':' ||
                candidate[2] != '\\' || candidate.AsSpan(2).Contains(':')) return false;
            foreach (var element in candidate[3..].Split('\\', StringSplitOptions.RemoveEmptyEntries))
                if (element.EndsWith('.') || element.EndsWith(' ') ||
                    element.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            path = candidate;
            return true;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool Within(string path, string root) =>
        string.Equals(path, root, StringComparison.OrdinalIgnoreCase) ||
        (path.Length > root.Length && path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
            (root.EndsWith('\\') || path[root.Length] == '\\'));

    private static bool Matches(string path, IEnumerable<string> roots) =>
        roots.Any(value => Normalize(value, out var root) && Within(path, root));

    internal bool Excluded(string path) => !options.Exclusions.IsDefaultOrEmpty && Matches(path, options.Exclusions);

    internal string? PathRefusal(Root root, string path)
    {
        if (Excluded(path)) return "This location is excluded from scans and file actions.";
        if (root.Source == Source.Model || (!options.ManagedRoots.IsDefaultOrEmpty && Matches(path, options.ManagedRoots)))
            return "Managed model files are read-only in Pulse.";
        return filesystem.ProtectionReason(root, path);
    }

    internal static bool InstallerPayload(string path) => Path.GetExtension(path).ToLowerInvariant() is ".dl_" or ".sy_" or ".ex_";

    internal string? Refusal(Root root, string path, StorageFileMetadata metadata, DateTimeOffset now,
        string? workload)
    {
        if (root.Source == Source.Installer && !InstallerPayload(path)) return "Not an approved setup payload.";
        var protection = PathRefusal(root, path);
        if (protection is not null) return protection;
        if ((metadata.Attributes & (FileAttributes.System | FileAttributes.ReadOnly)) != 0)
            return "System or read-only file.";
        if (metadata.Links != 1) return "The file has multiple or unverified hard links.";
        var minimumAge = options.MinimumAge >= TimeSpan.Zero ? options.MinimumAge : TimeSpan.FromHours(24);
        if (metadata.Modified > now || now - metadata.Modified < minimumAge)
            return "The file is newer than the configured minimum age.";
        return workload;
    }

    internal bool IsApproved(FileEntry file, out Root root, out string path)
    {
        root = file.Root;
        if (!Normalize(file.Path, out path) || !Normalize(file.Root.Path, out var scope) ||
            string.Equals(path, scope, StringComparison.OrdinalIgnoreCase) || !Within(path, scope) ||
            options.Roots.IsDefaultOrEmpty) return false;
        foreach (var allowed in options.Roots)
            if (allowed.Source == root.Source && Normalize(allowed.Path, out var configured) &&
                string.Equals(configured, scope, StringComparison.OrdinalIgnoreCase))
            {
                root = new Root(scope, allowed.Source);
                return true;
            }
        return false;
    }

    internal static bool SameFile(FileEntry expected, StorageFileMetadata observed) =>
        !string.IsNullOrWhiteSpace(expected.FileId) && expected.FileId == observed.Id &&
        expected.Length == observed.Length && expected.Modified == observed.Modified && expected.Links == observed.Links;

    internal static string Category(Root root, string path) => root.Source switch
    {
        Source.UserTemp => "App temp",
        Source.WindowsTemp => "Windows temp",
        Source.Nvidia => "NVIDIA shader cache",
        Source.Unreal => "Unreal Derived Data Cache",
        Source.Unity => "Unity cache",
        Source.Blender => "Blender scratch",
        Source.AI => "AI generation scratch",
        Source.Installer => "Old installers",
        Source.Model => "Model files",
        _ => Path.GetExtension(path) is { Length: > 1 } ext ? ext[1..].ToUpperInvariant() : "No extension"
    };
}

