using System.IO;
using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed record ModArchiveAnalysis(
    string FileName,
    GameEngineKind DetectedEngine,
    bool GodotReady,
    bool UnityOnly,
    bool IsCorrupt,
    bool HasPotentiallyDangerousFiles,
    bool IsAmbiguousEngine,
    IReadOnlyList<string> Entries,
    IReadOnlyList<string> Warnings,
    string Summary)
{
    public bool RequiresUserConfirmation =>
        !IsCorrupt &&
        !HasPotentiallyDangerousFiles &&
        !IsAmbiguousEngine &&
        DetectedEngine == GameEngineKind.Unknown;

    public bool CanInstallOn(GameEngineKind engine)
    {
        if (IsCorrupt || HasPotentiallyDangerousFiles || IsAmbiguousEngine)
            return false;

        if (DetectedEngine == GameEngineKind.Unknown ||
            engine == GameEngineKind.Unknown)
        {
            return true;
        }

        return DetectedEngine == engine;
    }
}

public sealed class ModArchiveValidator
{
    private const long MaxArchiveBytes = 256L * 1024L * 1024L;
    private const long MaxUncompressedBytes = 768L * 1024L * 1024L;
    private const int MaxEntryCount = 4096;
    private const int MaxBinaryInspectionBytes = 64 * 1024 * 1024;

    private static readonly byte[] GodotPckMagic = "GDPC"u8.ToArray();

    private static readonly string[] DangerousExtensions =
    [
        ".exe", ".msi", ".com", ".scr", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse",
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

        try
        {
            if (input.CanSeek && input.Length > MaxArchiveBytes)
            {
                return new ModArchiveAnalysis(
                    fileName,
                    GameEngineKind.Unknown,
                    false,
                    false,
                    true,
                    false,
                    false,
                    Array.Empty<string>(),
                    new[] { $"Archive is larger than the {MaxArchiveBytes / 1024 / 1024} MB validation limit." },
                    "Archive is too large.");
            }

            await using var buffer = new MemoryStream();
            await CopyWithLimitAsync(
                input,
                buffer,
                MaxArchiveBytes,
                cancellationToken).ConfigureAwait(false);

            return AnalyzeBytes(buffer.ToArray(), fileName);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                true,
                false,
                false,
                Array.Empty<string>(),
                new[] { $"Archive read failed: {ex.GetBaseException().Message}" },
                "Corrupt archive.");
        }
    }

    public ModArchiveAnalysis AnalyzeBytes(byte[] bytes, string fileName)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (bytes.LongLength > MaxArchiveBytes)
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Unknown,
                false,
                false,
                true,
                false,
                false,
                Array.Empty<string>(),
                new[] { $"Archive is larger than the {MaxArchiveBytes / 1024 / 1024} MB validation limit." },
                "Archive is too large.");
        }

        var extension = Path.GetExtension(fileName);

        if (extension.Equals(".pck", StringComparison.OrdinalIgnoreCase))
            return AnalyzePck(bytes, fileName);

        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return AnalyzeStandaloneBinary(bytes, fileName);

        var entries = new List<string>();
        var warnings = new List<string>();
        var hasPck = false;
        var hasGdExtension = false;
        var unityOnly = false;
        var dangerous = false;
        var corrupt = false;
        var uncompressedBytes = 0L;

        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(
                input,
                ZipArchiveMode.Read,
                leaveOpen: false);

            if (archive.Entries.Count > MaxEntryCount)
            {
                return new ModArchiveAnalysis(
                    fileName,
                    GameEngineKind.Unknown,
                    false,
                    false,
                    true,
                    false,
                    false,
                    Array.Empty<string>(),
                    new[] { $"ZIP contains more than {MaxEntryCount} entries." },
                    "Archive contains too many files.");
            }

            foreach (var entry in archive.Entries)
            {
                var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                entries.Add(normalized);

                if (string.IsNullOrWhiteSpace(normalized))
                    continue;

                if (normalized.Contains("../", StringComparison.Ordinal) ||
                    normalized.Equals("..", StringComparison.Ordinal) ||
                    Path.IsPathRooted(normalized) ||
                    (normalized.Length >= 2 && normalized[1] == ':'))
                {
                    dangerous = true;
                    warnings.Add($"Unsafe archive path: {entry.FullName}");
                }

                var extensionName = Path.GetExtension(normalized);

                if (extensionName.Equals(".pck", StringComparison.OrdinalIgnoreCase))
                    hasPck = true;

                if (extensionName.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
                    hasGdExtension = true;

                if (DangerousExtensions.Contains(
                        extensionName,
                        StringComparer.OrdinalIgnoreCase))
                {
                    dangerous = true;
                    warnings.Add($"Potentially executable archive entry: {normalized}");
                }

                if (entry.Length >= 0)
                {
                    try
                    {
                        uncompressedBytes = checked(uncompressedBytes + entry.Length);
                    }
                    catch (OverflowException)
                    {
                        corrupt = true;
                        warnings.Add("ZIP uncompressed size overflow detected.");
                        break;
                    }

                    if (uncompressedBytes > MaxUncompressedBytes)
                    {
                        corrupt = true;
                        warnings.Add(
                            $"ZIP uncompressed content exceeds the {MaxUncompressedBytes / 1024 / 1024} MB safety limit.");
                        break;
                    }
                }

                if (extensionName.Equals(
                        ".dll",
                        StringComparison.OrdinalIgnoreCase) &&
                    entry.Length > 0)
                {
                    try
                    {
                        using var stream = entry.Open();
                        var inspected = ReadAtMost(
                            stream,
                            MaxBinaryInspectionBytes);

                        if (LooksLikeUnityAssembly(inspected))
                            unityOnly = true;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add(
                            $"DLL inspection failed for {normalized}: {ex.GetBaseException().Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            corrupt = true;
            warnings.Add(
                $"ZIP integrity check failed: {ex.GetBaseException().Message}");
        }

        var isAmbiguous = hasPck && unityOnly;

        var engine = isAmbiguous
            ? GameEngineKind.Unknown
            : hasPck || hasGdExtension
                ? GameEngineKind.Godot4
                : unityOnly
                    ? GameEngineKind.Unity
                    : GameEngineKind.Unknown;

        if (unityOnly)
        {
            warnings.Add(
                "The archive contains .NET assemblies referencing BepInEx/UnityEngine.");
        }

        if (hasPck || hasGdExtension)
        {
            warnings.Add(
                "Godot 4 / 2026 signature detected (.pck or .gdextension).");
        }

        if (isAmbiguous)
        {
            warnings.Add(
                "The archive contains both Godot and Unity signatures. Installation is blocked until the package is made unambiguous.");
        }

        var summary = corrupt
            ? "Corrupt or oversized ZIP."
            : dangerous
                ? "Archive contains unsafe files or paths."
                : isAmbiguous
                    ? "Mixed Godot/Unity archive."
                    : unityOnly
                        ? "Unity-only mod."
                        : hasPck || hasGdExtension
                            ? "Godot 2026 Ready."
                            : "Unknown mod format.";

        return new ModArchiveAnalysis(
            fileName,
            engine,
            hasPck || hasGdExtension,
            unityOnly,
            corrupt,
            dangerous,
            isAmbiguous,
            entries,
            warnings,
            summary);
    }

    private static ModArchiveAnalysis AnalyzePck(
        byte[] bytes,
        string fileName)
    {
        var valid = bytes.Length >= GodotPckMagic.Length &&
                    bytes.AsSpan(
                        0,
                        GodotPckMagic.Length).SequenceEqual(GodotPckMagic);

        return new ModArchiveAnalysis(
            fileName,
            GameEngineKind.Godot4,
            valid,
            false,
            !valid,
            false,
            false,
            new[] { fileName },
            valid
                ? Array.Empty<string>()
                : new[] { "The PCK header is not a valid Godot GDPC signature." },
            valid
                ? "Godot 2026 PCK."
                : "Invalid Godot PCK.");
    }

    private static ModArchiveAnalysis AnalyzeStandaloneBinary(
        byte[] bytes,
        string fileName)
    {
        var extension = Path.GetExtension(fileName);

        if (extension.Equals(
                ".gdextension",
                StringComparison.OrdinalIgnoreCase))
        {
            var empty = bytes.Length == 0;

            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Godot4,
                !empty,
                false,
                empty,
                false,
                false,
                new[] { fileName },
                empty ? new[] { "Empty .gdextension file." } : Array.Empty<string>(),
                empty
                    ? "Empty GDExtension descriptor."
                    : "Godot 2026 GDExtension descriptor.");
        }

        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var unity = LooksLikeUnityAssembly(bytes);

            return new ModArchiveAnalysis(
                fileName,
                unity ? GameEngineKind.Unity : GameEngineKind.Unknown,
                false,
                unity,
                bytes.Length == 0,
                false,
                false,
                new[] { fileName },
                bytes.Length == 0
                    ? new[] { "Empty DLL." }
                    : unity
                        ? new[] { "BepInEx/UnityEngine assembly references detected." }
                        : Array.Empty<string>(),
                bytes.Length == 0
                    ? "Empty file."
                    : unity
                        ? "Unity-only assembly."
                        : "Native or unknown DLL.");
        }

        return new ModArchiveAnalysis(
            fileName,
            GameEngineKind.Unknown,
            false,
            false,
            bytes.Length == 0,
            false,
            false,
            new[] { fileName },
            bytes.Length == 0
                ? new[] { "Empty file." }
                : Array.Empty<string>(),
            bytes.Length == 0
                ? "Empty file."
                : "Unknown mod format.");
    }

    private static bool LooksLikeUnityAssembly(byte[] bytes)
    {
        if (bytes.Length == 0)
            return false;

        var scanLength = Math.Min(bytes.Length, MaxBinaryInspectionBytes);
        var ascii = Encoding.ASCII.GetString(bytes, 0, scanLength);

        if (UnityReferenceNames.Any(
                name => ascii.Contains(
                    name,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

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
                        name.Equals(
                            candidate,
                            StringComparison.OrdinalIgnoreCase) ||
                        name.StartsWith(
                            candidate + ".",
                            StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static async Task CopyWithLimitAsync(
        Stream source,
        Stream destination,
        long limit,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        var total = 0L;

        while (true)
        {
            var read = await source.ReadAsync(
                buffer.AsMemory(),
                cancellationToken).ConfigureAwait(false);

            if (read == 0)
                break;

            total += read;

            if (total > limit)
            {
                throw new InvalidDataException(
                    $"Input exceeds the {limit / 1024 / 1024} MB validation limit.");
            }

            await destination.WriteAsync(
                buffer.AsMemory(0, read),
                cancellationToken).ConfigureAwait(false);
        }
    }

    private static byte[] ReadAtMost(
        Stream stream,
        int maxBytes)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];

        while (buffer.Length < maxBytes)
        {
            var read = stream.Read(
                chunk,
                0,
                Math.Min(chunk.Length, maxBytes - (int)buffer.Length));

            if (read <= 0)
                break;

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
