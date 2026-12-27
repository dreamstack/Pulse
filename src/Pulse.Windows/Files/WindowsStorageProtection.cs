using Pulse.Core;

namespace Pulse.Windows.Files;

internal sealed class WindowsStorageProtection
{
    private readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly string _profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private readonly string _temp = Path.TrimEndingDirectorySeparator(Path.GetTempPath());
    private readonly string[] _systemPaths = Folders(Environment.SpecialFolder.System,
        Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
        Environment.SpecialFolder.CommonApplicationData);
    private readonly string[] _personalPaths = Folders(Environment.SpecialFolder.MyDocuments,
        Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic,
        Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.DesktopDirectory);
    private readonly string _roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private readonly string _local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static readonly HashSet<string> ProtectedDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Downloads", "OneDrive", "Recovery", "AutoSave", "Autosaves",
        "Backup", "Backups", "Renders", "ModelStore", ".ollama", "huggingface", ".git", "WindowsApps", "Windows.old"
    };

    private static readonly HashSet<string> ProtectedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".safetensors", ".gguf", ".ckpt", ".onnx", ".pth", ".pt", ".tflite", ".pb", ".blend", ".blend1", ".blend2",
        ".uasset", ".umap", ".uproject", ".unity", ".unitypackage", ".fbx", ".usd", ".usda", ".usdc", ".obj", ".psd"
    };

    private static readonly HashSet<string> PersonalExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".exr", ".tiff", ".webp", ".avif", ".mp4", ".mov", ".mkv", ".wav", ".flac",
        ".mp3", ".pdf", ".docx", ".xlsx", ".pptx", ".zip", ".rar", ".7z", ".exe", ".msi", ".msp", ".txt", ".md", ".rtf",
        ".cs", ".cpp", ".c", ".h", ".hpp", ".py", ".js", ".ts", ".java", ".rs", ".go", ".swift", ".rb", ".sln", ".csproj",
        ".vcxproj", ".slnx", ".ipynb", ".blend3", ".kdbx", ".key", ".pem", ".pfx", ".csv", ".sqlite", ".db", ".blend@",
        ".json", ".yaml", ".yml", ".xml", ".toml", ".ini", ".config"
    };

    private static readonly HashSet<string> ProjectDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "Assets", "Content", "Library", "Packages", "ProjectSettings", "Source", "Renders", "Outputs", "SaveGames", "Models",
        "Projects", "UnityProjects", "Unreal Projects", "Workspaces", "Repos", "Repositories", "Checkouts"
    };

    private static readonly Dictionary<Source, HashSet<string>> DedicatedRoots = new()
    {
        [Source.Nvidia] = new(StringComparer.OrdinalIgnoreCase) { "DXCache", "GLCache", "VkCache", "NV_Cache", "ComputeCache" },
        [Source.Unreal] = new(StringComparer.OrdinalIgnoreCase) { "DerivedDataCache", "UnrealDerivedDataCache" },
        [Source.Unity] = new(StringComparer.OrdinalIgnoreCase) { "GI Cache", "ShaderCache", "PackageCache", "Unity Cache", "UnityCache" },
        [Source.Blender] = new(StringComparer.OrdinalIgnoreCase) { "blender-temp", "blender-scratch", "BlenderTemp", "BlenderScratch" },
        [Source.AI] = new(StringComparer.OrdinalIgnoreCase) { "ai-temp", "ai-scratch", "comfyui-temp", "comfyui-scratch" }
    };

    internal string? Refusal(Root root, string path)
    {
        if (path.Length < 3) return "The location could not be verified.";
        if (IsProtectedName(path)) return "The location contains protected files or managed assets.";
        if (_personalPaths.Any(personal => Inside(path, personal)) || Inside(path, Path.Combine(_profile, "Downloads")))
            return "Personal folders are protected.";
        if (root.Source is Source.Storage or Source.Model)
        {
            return Inside(path, _windows) || _systemPaths.Any(system => Inside(path, system)) ||
                Inside(path, _roaming) || (Inside(path, _local) && !Inside(path, _temp))
                ? "Windows, installed app and application configuration folders are protected." : null;
        }

        var windowsTemp = string.IsNullOrEmpty(_windows) ? "" : Path.Combine(_windows, "Temp");
        if (root.Source == Source.WindowsTemp)
            return Inside(root.Path, windowsTemp) ? TempRefusal(path) : "Only the Windows Temp directory is allowed for this source.";
        if (root.Source == Source.UserTemp)
            return IsBroad(_temp) || IsBroad(root.Path) || !Inside(root.Path, _temp) || Inside(path, _windows) ||
                _systemPaths.Any(system => Inside(path, system))
                ? "The current user's Temp source must be a dedicated folder outside protected locations." : TempRefusal(path);
        if (root.Source == Source.Installer)
            return OldSetup.Refusal(root.Path,path);
        if (IsBroad(root.Path) || Inside(path, _windows) || _systemPaths.Any(system => Inside(path, system)))
            return "Choose a dedicated scratch directory outside protected locations.";
        bool comfyTemp = root.Source == Source.AI && Equal(Path.GetFileName(root.Path), "temp") &&
            Equal(Path.GetFileName(Path.GetDirectoryName(root.Path)) ?? "", "ComfyUI");
        if (!comfyTemp && (!DedicatedRoots.TryGetValue(root.Source, out var names) || !names.Contains(Path.GetFileName(root.Path))))
            return "The root does not match a dedicated cache or scratch directory for this source.";
        return TempRefusal(path);
    }

    private bool IsBroad(string path) => path.Length <= 3 || Equal(path, _profile) || Equal(path, _local) || Equal(path, _roaming);

    private static string? TempRefusal(string path)
    {
        if (PersonalExtensions.Contains(Path.GetExtension(path)))
            return "Personal documents, source files, media, archives and installers are excluded from temporary cleanup.";
        var segments = path.AsSpan(3);
        foreach (var range in segments.Split('\\'))
            if (ProjectDirectories.Contains(segments[range].ToString()))
                return "Project folders, source assets, outputs and model stores are excluded from temporary cleanup.";
        return null;
    }

    private static bool IsProtectedName(string path)
    {
        if (ProtectedExtensions.Contains(Path.GetExtension(path))) return true;
        var segments = path.AsSpan(3);
        foreach (var range in segments.Split('\\'))
        {
            var segment = segments[range];
            if (segment.StartsWith(".Pulse-review-",StringComparison.OrdinalIgnoreCase) || ProtectedDirectories.Contains(segment.ToString()) ||
                segment.StartsWith("OneDrive - ", StringComparison.OrdinalIgnoreCase) ||
                segment.EndsWith(".autosave", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string[] Folders(params Environment.SpecialFolder[] names) =>
        names.Select(name => Environment.GetFolderPath(name)).Where(path => path.Length > 0).ToArray();

    private static bool Equal(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static bool Inside(string path, string directory) => directory.Length > 0 &&
        (Equal(path, directory) || (path.Length > directory.Length && path.StartsWith(directory, StringComparison.OrdinalIgnoreCase) &&
            (directory.EndsWith('\\') || path[directory.Length] == '\\')));
}


