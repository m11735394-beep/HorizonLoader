using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using HorizonLoader.Models;
using SharpCompress.Readers;

namespace HorizonLoader.Services;

public sealed record ModArchiveAnalysis(
    string FileName,
    GameEngineKind DetectedEngine,
    bool GodotReady,
    bool UnityOnly,
    bool IsCorrupt,
    bool HasPotentiallyDangerousFiles,
    IReadOnlyList<string> Entries,
    IReadOnlyList<string> Warnings,
    string Summary)
{
    public IReadOnlyList<string> GodotModRoots { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> LoaderEntries { get; init; } = Array.Empty<string>();
    public bool HasTldModLoader { get; init; }

    public bool CanInstallOn(GameEngineKind engine) =>
        !IsCorrupt &&
        !HasPotentiallyDangerousFiles &&
        engine switch
        {
            GameEngineKind.Godot4 => GodotReady && DetectedEngine == GameEngineKind.Godot4,
            GameEngineKind.Unity => !GodotReady && !UnityOnly,
            _ => false
        };
}

public sealed class ModArchiveValidator
{
    private const long MaxArchiveBytes = 512L * 1024L * 1024L;
    private const long MaxExpandedBytes = 1L * 1024L * 1024L * 1024L;
    private const int MaxEntries = 20_000;
    private const int MaxMetadataBytes = 2 * 1024 * 1024;

    private static readonly string[] DangerousExtensions =
    [
        ".msi", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".hta", ".reg", ".lnk"
    ];

    private static readonly string[] UnityReferenceNames =
    [
        "BepInEx",
        "UnityEngine",
        "UnityEngine.CoreModule",
        "UnityEngine.InputLegacyModule"
    ];

    public async Task<ModArchiveAnalysis> AnalyzeAsync(
        Stream input,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (input.CanSeek)
            input.Position = 0;

        if (input.CanSeek && input.Length > MaxArchiveBytes)
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                true,
                false,
                Array.Empty<string>(),
                new[] { "The archive is larger than the 512 MB analysis safety limit." },
                "Archive is too large.");
        }

        try
        {
            await using var temp = new MemoryStream();
            await input.CopyToAsync(temp, cancellationToken).ConfigureAwait(false);
            if (temp.Length > MaxArchiveBytes)
            {
                return new ModArchiveAnalysis(
                    fileName,
                    GameEngineKind.Unknown,
                    false,
                    false,
                    true,
                    false,
                    Array.Empty<string>(),
                    new[] { "The archive exceeded the 512 MB analysis safety limit." },
                    "Archive is too large.");
            }

            return AnalyzeBytes(temp.ToArray(), fileName, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"Godot archive analysis failed for '{fileName}': {ex.GetBaseException().Message}");
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                true,
                false,
                Array.Empty<string>(),
                new[] { $"Archive read failed: {ex.GetBaseException().Message}" },
                "Corrupt or unreadable archive.");
        }
    }

    public ModArchiveAnalysis AnalyzeBytes(
        byte[] bytes,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".pck", StringComparison.OrdinalIgnoreCase))
        {
            var pckValid = bytes.Length >= 16 &&
                           Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 4)) == "GDPC";
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Godot4,
                pckValid,
                false,
                !pckValid,
                false,
                new[] { fileName },
                pckValid ? Array.Empty<string>() : new[] { "The PCK header is missing or invalid." },
                pckValid ? "Godot 4 PCK mod." : "Invalid Godot PCK.");
        }

        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return AnalyzeStandaloneBinary(bytes, fileName);
        }

        if (!IsSupportedArchiveExtension(extension))
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                false,
                extension.Length > 0,
                new[] { fileName },
                new[] { $"Unsupported mod package format: '{extension}'." },
                "Unsupported mod format.");
        }

        if (bytes.LongLength > MaxArchiveBytes)
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                true,
                false,
                Array.Empty<string>(),
                new[] { "The archive is larger than the 512 MB safety limit." },
                "Archive is too large.");
        }

        using var stream = new MemoryStream(bytes, writable: false);
        return AnalyzeArchiveStream(stream, fileName, cancellationToken);
    }

    public static bool IsSupportedArchiveExtension(string extension) =>
        extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".rar", StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(".7z", StringComparison.OrdinalIgnoreCase);

    private static ModArchiveAnalysis AnalyzeArchiveStream(
        Stream stream,
        string fileName,
        CancellationToken cancellationToken)
    {
        var entries = new List<string>();
        var warnings = new List<string>();
        var modRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var loaderEntries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var modJsonDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mainGdDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var hasPck = false;
        var hasGdExtension = false;
        var unityOnly = false;
        var dangerous = false;
        var corrupt = false;
        var hasLoader = false;
        long expandedBytes = 0;
        var entryCount = 0;

        try
        {
            if (stream.CanSeek)
                stream.Position = 0;

            using var reader = ReaderFactory.Open(stream);
            while (reader.MoveToNextEntry())
            {
                cancellationToken.ThrowIfCancellationRequested();
                entryCount++;
                if (entryCount > MaxEntries)
                {
                    dangerous = true;
                    warnings.Add($"Archive contains more than {MaxEntries:N0} entries.");
                    break;
                }

                var entry = reader.Entry;
                var normalized = NormalizeArchivePath(entry.Key);
                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                entries.Add(normalized);

                if (entry.LinkTarget is not null)
                {
                    dangerous = true;
                    warnings.Add($"Archive contains a symbolic link or redirection: {normalized}");
                    continue;
                }

                if (entry.IsDirectory)
                    continue;

                if (entry.Size > 0)
                {
                    expandedBytes += entry.Size;
                    if (expandedBytes > MaxExpandedBytes)
                    {
                        dangerous = true;
                        warnings.Add($"Archive expands beyond the {MaxExpandedBytes / (1024d * 1024d * 1024d):0.#} GB safety limit.");
                        break;
                    }
                }

                if (IsUnsafePath(normalized))
                {
                    dangerous = true;
                    warnings.Add($"Unsafe archive path: {entry.Key}");
                    continue;
                }

                var extension = Path.GetExtension(normalized);
                var baseName = Path.GetFileName(normalized);

                if (extension.Equals(".pck", StringComparison.OrdinalIgnoreCase))
                    hasPck = true;
                if (extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
                    hasGdExtension = true;

                var directory = NormalizeDirectory(Path.GetDirectoryName(normalized));
                if (baseName.Equals("mod.json", StringComparison.OrdinalIgnoreCase))
                    modJsonDirectories.Add(directory);
                if (baseName.Equals("main.gd", StringComparison.OrdinalIgnoreCase))
                    mainGdDirectories.Add(directory);

                if (baseName.Equals("TLDModLoaderSetup.exe", StringComparison.OrdinalIgnoreCase) ||
                    IsKnownTldLoaderDll(baseName))
                {
                    hasLoader = true;
                    loaderEntries.Add(normalized);
                }

                if (DangerousExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase) ||
                    extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    if (!baseName.Equals("TLDModLoaderSetup.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        dangerous = true;
                        warnings.Add($"Potentially executable archive entry: {normalized}");
                        continue;
                    }
                }

                if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) && entry.Size > 0 && entry.Size <= 32L * 1024L * 1024L)
                {
                    try
                    {
                        using var input = reader.OpenEntryStream();
                        using var buffer = new MemoryStream();
                        input.CopyTo(buffer);
                        if (LooksLikeUnityAssembly(buffer.ToArray()))
                            unityOnly = true;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"DLL inspection failed for {normalized}: {ex.GetBaseException().Message}");
                    }
                }
            }

            foreach (var directory in modJsonDirectories.Intersect(mainGdDirectories, StringComparer.OrdinalIgnoreCase))
                modRoots.Add(directory);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            corrupt = true;
            warnings.Add($"Archive integrity check failed: {ex.GetBaseException().Message}");
        }

        var hasScriptMod = modRoots.Count > 0;
        var godotReady = hasPck || hasGdExtension || hasScriptMod || hasLoader;
        var engine = godotReady
            ? GameEngineKind.Godot4
            : unityOnly
                ? GameEngineKind.Unity
                : GameEngineKind.Unknown;

        if (hasScriptMod)
            warnings.Add("TLD Mod Loader structure detected: mod.json + main.gd.");
        if (hasPck)
            warnings.Add("Godot PCK content detected.");
        if (hasGdExtension)
            warnings.Add("Godot GDExtension content detected.");
        if (hasLoader)
            warnings.Add("TLD Mod Loader installer/loader payload detected. The launcher will copy it but never execute it.");
        if (unityOnly)
            warnings.Add("The archive contains .NET assemblies referencing BepInEx/UnityEngine.");

        var summary = corrupt
            ? "Corrupt or unreadable archive."
            : dangerous
                ? "Archive contains unsafe content or paths."
                : hasScriptMod
                    ? "Godot 4.8 TLD Mod Loader script mod."
                    : hasLoader
                        ? "TLD Mod Loader package."
                        : hasPck || hasGdExtension
                            ? "Godot 4 mod package."
                            : unityOnly
                                ? "Unity/BepInEx mod."
                                : "Unknown mod format.";

        return new ModArchiveAnalysis(
            fileName,
            engine,
            godotReady,
            unityOnly,
            corrupt,
            dangerous,
            entries,
            warnings,
            summary)
        {
            GodotModRoots = modRoots.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            LoaderEntries = loaderEntries.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
            HasTldModLoader = hasLoader
        };
    }

    private static ModArchiveAnalysis AnalyzeStandaloneBinary(byte[] bytes, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Godot4,
                bytes.Length > 0,
                false,
                bytes.Length == 0,
                false,
                new[] { fileName },
                bytes.Length > 0 ? Array.Empty<string>() : new[] { "Empty .gdextension descriptor." },
                bytes.Length > 0 ? "Godot GDExtension descriptor." : "Empty GDExtension descriptor.");
        }

        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var unity = LooksLikeUnityAssembly(bytes);
            var godotLoader = IsKnownTldLoaderDll(Path.GetFileName(fileName));
            return new ModArchiveAnalysis(
                fileName,
                godotLoader ? GameEngineKind.Godot4 : unity ? GameEngineKind.Unity : GameEngineKind.Unknown,
                godotLoader,
                unity,
                false,
                false,
                new[] { fileName },
                godotLoader
                    ? new[] { "Known TLD Mod Loader DLL. The launcher copies it to the game root and never executes it." }
                    : unity
                        ? new[] { "BepInEx/UnityEngine assembly references detected." }
                        : Array.Empty<string>(),
                godotLoader
                    ? "TLD Mod Loader DLL."
                    : unity
                        ? "Unity/BepInEx assembly."
                        : "Unknown DLL.");
        }

        if (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            var loader = Path.GetFileName(fileName).Equals("TLDModLoaderSetup.exe", StringComparison.OrdinalIgnoreCase);
            return new ModArchiveAnalysis(
                fileName,
                loader ? GameEngineKind.Godot4 : GameEngineKind.Unknown,
                loader,
                false,
                false,
                !loader,
                new[] { fileName },
                loader
                    ? new[] { "TLD Mod Loader installer detected. The launcher will copy it to the game root but will not execute it." }
                    : new[] { "Executable mod packages are blocked unless they are the known TLDModLoaderSetup.exe." },
                loader ? "TLD Mod Loader setup package." : "Executable package blocked.");
        }

        return new ModArchiveAnalysis(
            fileName,
            GameEngineKind.Unknown,
            false,
            false,
            bytes.Length == 0,
            false,
            new[] { fileName },
            bytes.Length == 0 ? new[] { "Empty file." } : Array.Empty<string>(),
            bytes.Length == 0 ? "Empty file." : "Unknown file.");
    }

    private static string NormalizeArchivePath(string? path)
    {
        var value = (path ?? string.Empty).Replace('\\', '/').TrimStart('/');
        while (value.StartsWith("./", StringComparison.Ordinal))
            value = value[2..];
        return value;
    }

    private static string NormalizeDirectory(string? path)
    {
        var value = NormalizeArchivePath(path);
        return value == "." ? string.Empty : value.TrimEnd('/');
    }

    private static bool IsUnsafePath(string normalized)
    {
        if (string.IsNullOrWhiteSpace(normalized) ||
            normalized.Equals("..", StringComparison.Ordinal) ||
            normalized.Contains("../", StringComparison.Ordinal) ||
            Path.IsPathRooted(normalized) ||
            (normalized.Length >= 2 && normalized[1] == ':'))
            return true;

        return normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment.Equals("..", StringComparison.Ordinal));
    }

    private static bool IsKnownTldLoaderDll(string? fileName)
    {
        var name = Path.GetFileName(fileName ?? string.Empty);
        return name.Equals("TLDModLoader.dll", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("TLDModLoader.Core.dll", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("libwebrtc_native.dll", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeUnityAssembly(byte[] bytes)
    {
        if (bytes.Length == 0)
            return false;

        var ascii = Encoding.ASCII.GetString(bytes);
        if (UnityReferenceNames.Any(name => ascii.Contains(name, StringComparison.OrdinalIgnoreCase)))
            return true;

        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var pe = new PEReader(input);
            if (!pe.HasMetadata)
                return false;

            var metadata = pe.GetMetadataReader();
            foreach (var handle in metadata.AssemblyReferences)
            {
                var reference = metadata.GetAssemblyReference(handle);
                var name = metadata.GetString(reference.Name);
                if (UnityReferenceNames.Any(candidate =>
                    name.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith(candidate + ".", StringComparison.OrdinalIgnoreCase)))
                    return true;
            }
        }
        catch (Exception ex)
        {
            LauncherLogger.Warning($"PE inspection failed for a candidate DLL: {ex.GetBaseException().Message}");
        }

        return false;
    }
}
