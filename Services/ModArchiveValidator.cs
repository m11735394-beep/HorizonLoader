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
    IReadOnlyList<string> Entries,
    IReadOnlyList<string> Warnings,
    string Summary)
{
    public bool CanInstallOn(GameEngineKind engine) =>
        !IsCorrupt &&
        !HasPotentiallyDangerousFiles &&
        !(engine == GameEngineKind.Godot4 && UnityOnly);
}

public sealed class ModArchiveValidator
{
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
            await using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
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
                Array.Empty<string>(),
                new[] { $"Archive read failed: {ex.GetBaseException().Message}" },
                "Corrupt archive.");
        }
    }

    public ModArchiveAnalysis AnalyzeBytes(byte[] bytes, string fileName)
    {
        ArgumentNullException.ThrowIfNull(bytes);

        if (Path.GetExtension(fileName).Equals(".pck", StringComparison.OrdinalIgnoreCase))
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Godot4,
                true,
                false,
                bytes.Length == 0,
                false,
                new[] { fileName },
                bytes.Length == 0 ? new[] { "Empty PCK file." } : Array.Empty<string>(),
                bytes.Length == 0 ? "Empty Godot PCK." : "Godot 2026 PCK.");
        }

        if (!Path.GetExtension(fileName).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            return AnalyzeStandaloneBinary(bytes, fileName);

        var entries = new List<string>();
        var warnings = new List<string>();
        var hasPck = false;
        var hasGdExtension = false;
        var unityOnly = false;
        var dangerous = false;
        var corrupt = false;

        try
        {
            using var input = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(input, ZipArchiveMode.Read, leaveOpen: false);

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

                var extension = Path.GetExtension(normalized);
                if (extension.Equals(".pck", StringComparison.OrdinalIgnoreCase))
                    hasPck = true;
                if (extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
                    hasGdExtension = true;
                if (DangerousExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
                {
                    dangerous = true;
                    warnings.Add($"Potentially executable archive entry: {normalized}");
                }

                if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) && entry.Length > 0)
                {
                    try
                    {
                        using var stream = entry.Open();
                        using var dll = new MemoryStream();
                        stream.CopyTo(dll);
                        if (LooksLikeUnityAssembly(dll.ToArray()))
                            unityOnly = true;
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"DLL inspection failed for {normalized}: {ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            corrupt = true;
            warnings.Add($"ZIP integrity check failed: {ex.GetBaseException().Message}");
        }

        var engine = hasPck || hasGdExtension
            ? GameEngineKind.Godot4
            : unityOnly
                ? GameEngineKind.Unity
                : GameEngineKind.Unknown;

        if (unityOnly)
            warnings.Add("The archive contains .NET assemblies referencing BepInEx/UnityEngine.");
        if (hasPck || hasGdExtension)
            warnings.Add("Godot 4 / 2026 signature detected (.pck or .gdextension).");

        var summary = corrupt
            ? "Corrupt ZIP."
            : dangerous
                ? "Archive contains unsafe files or paths."
                : unityOnly && !hasPck && !hasGdExtension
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
            entries,
            warnings,
            summary);
    }

    private static ModArchiveAnalysis AnalyzeStandaloneBinary(byte[] bytes, string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Equals(".gdextension", StringComparison.OrdinalIgnoreCase))
        {
            return new ModArchiveAnalysis(
                fileName,
                GameEngineKind.Godot4,
                true,
                false,
                false,
                false,
                new[] { fileName },
                Array.Empty<string>(),
                "Godot 2026 GDExtension descriptor.");
        }

        if (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase))
        {
            var unity = LooksLikeUnityAssembly(bytes);
            return new ModArchiveAnalysis(
                fileName,
                unity ? GameEngineKind.Unity : GameEngineKind.Unknown,
                false,
                unity,
                false,
                false,
                new[] { fileName },
                unity ? new[] { "BepInEx/UnityEngine assembly references detected." } : Array.Empty<string>(),
                unity ? "Unity-only assembly." : "Native or unknown DLL.");
        }

        return new ModArchiveAnalysis(
            fileName,
            GameEngineKind.Unknown,
            false,
            false,
            bytes.Length == 0,
            false,
            new[] { fileName },
            Array.Empty<string>(),
            bytes.Length == 0 ? "Empty file." : "Unknown mod format.");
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
        catch
        {
        }

        return false;
    }
}
