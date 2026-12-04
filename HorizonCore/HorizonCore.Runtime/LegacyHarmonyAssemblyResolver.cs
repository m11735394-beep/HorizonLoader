using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HorizonCompatibility;

/// <summary>
/// Resolves the separate Harmony generations used by classic Unity mods.
/// Harmony 1.x and HarmonyX/Harmony 2.x share the assembly name 0Harmony but
/// do not expose binary-compatible APIs, so a 2.x DLL is never returned for a
/// request that explicitly targets 1.x.
/// </summary>
internal sealed class LegacyHarmonyAssemblyResolver : IDisposable
{
    private readonly object _sync = new object();
    private readonly List<string> _searchRoots = new List<string>();
    private readonly HashSet<string> _reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _resolving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string>? _log;
    private bool _disposed;

    public LegacyHarmonyAssemblyResolver(Action<string>? logger)
    {
        _log = logger;
    }

    public void AddSearchRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || _disposed)
            return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            lock (_sync)
            {
                if (!_searchRoots.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
                    _searchRoots.Add(fullPath);
            }
        }
        catch
        {
            // Optional legacy mod folders may disappear while the game is running.
        }
    }

    public bool Handles(ResolveEventArgs args)
    {
        try { return IsHarmonyName(new AssemblyName(args.Name).Name); }
        catch { return false; }
    }

    public Assembly? Resolve(ResolveEventArgs args)
    {
        if (_disposed)
            return null;

        AssemblyName requested;
        try { requested = new AssemblyName(args.Name); }
        catch { return null; }

        if (!IsHarmonyName(requested.Name))
            return null;

        var requestKey = requested.FullName ?? requested.Name ?? args.Name;
        string[] roots;
        lock (_sync)
        {
            if (!_resolving.Add(requestKey))
                return null;
            roots = _searchRoots.ToArray();
        }

        try
        {
            var alreadyLoaded = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => IsCompatible(requested, SafeGetAssemblyName(assembly)));
            if (alreadyLoaded is not null)
                return alreadyLoaded;

            var candidates = GetCandidateFileNames(requested);
            var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var sawIncompatibleHarmony = false;

            foreach (var root in roots)
            {
                if (!Directory.Exists(root))
                    continue;

                foreach (var fileName in candidates)
                {
                    var direct = Path.Combine(root, fileName);
                    if (File.Exists(direct) && visited.Add(direct))
                    {
                        var assembly = TryLoadCandidate(requested, direct, ref sawIncompatibleHarmony);
                        if (assembly is not null)
                            return assembly;
                    }

                    try
                    {
                        foreach (var recursive in Directory.EnumerateFiles(root, fileName, SearchOption.AllDirectories))
                        {
                            if (!visited.Add(recursive))
                                continue;

                            var assembly = TryLoadCandidate(requested, recursive, ref sawIncompatibleHarmony);
                            if (assembly is not null)
                                return assembly;
                        }
                    }
                    catch
                    {
                        // A protected or disappearing directory must not break game startup.
                    }
                }
            }

            ReportOnce(
                requestKey,
                sawIncompatibleHarmony
                    ? "Harmony dependency " + requestKey +
                      " could not be resolved to a compatible major version. A Harmony 2.x/HarmonyX binary is not substituted for Harmony 1.x; add 0Harmony-1.2.dll or 0Harmony12.dll to the legacy Mods/References folder."
                    : "Harmony dependency " + requestKey +
                      " was requested by a legacy mod, but no compatible 0Harmony.dll, 0Harmony-1.2.dll, 0Harmony12.dll or HarmonyX.dll was found in BepInEx/core, HorizonCore, Managed or the legacy Mods folders.");
            return null;
        }
        finally
        {
            lock (_sync)
                _resolving.Remove(requestKey);
        }
    }

    private Assembly? TryLoadCandidate(AssemblyName requested, string path, ref bool sawIncompatibleHarmony)
    {
        AssemblyName candidateName;
        try { candidateName = AssemblyName.GetAssemblyName(path); }
        catch { return null; }

        if (!IsCompatible(requested, candidateName))
        {
            if (IsHarmonyName(candidateName.Name))
                sawIncompatibleHarmony = true;
            return null;
        }

        try
        {
            var loaded = Assembly.LoadFrom(path);
            if (IsCompatible(requested, SafeGetAssemblyName(loaded)))
            {
                ReportOnce(
                    "resolved|" + (requested.FullName ?? requested.Name),
                    "Resolved legacy Harmony dependency " + (requested.FullName ?? requested.Name) + " from " + path + ".");
                return loaded;
            }
        }
        catch
        {
            // Mono can unify LoadFrom with an already-loaded assembly of another version.
        }

        // LoadFile can preserve a side-by-side copy when the runtime supports a
        // separate load context for Harmony 1.2 and BepInEx HarmonyX 2.x.
        try
        {
            var loaded = Assembly.LoadFile(Path.GetFullPath(path));
            if (IsCompatible(requested, SafeGetAssemblyName(loaded)))
            {
                ReportOnce(
                    "resolved|" + (requested.FullName ?? requested.Name),
                    "Loaded side-by-side legacy Harmony dependency " + (requested.FullName ?? requested.Name) + " from " + path + ".");
                return loaded;
            }
        }
        catch (Exception ex)
        {
            ReportOnce(
                "load-failed|" + (requested.FullName ?? requested.Name),
                "Failed to load compatible Harmony dependency " + (requested.FullName ?? requested.Name) + " from " + path + ": " + ex);
        }

        sawIncompatibleHarmony = true;
        return null;
    }

    private static string[] GetCandidateFileNames(AssemblyName requested)
    {
        var name = requested.Name ?? "0Harmony";
        var major = GetRequestedMajor(requested);
        if (major == 1)
            return new[] { name + ".dll", "0Harmony-1.2.dll", "0Harmony12.dll", "0Harmony.dll" }
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        if (major >= 2)
            return new[] { name + ".dll", "0Harmony.dll", "HarmonyX.dll" }
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        return new[] { name + ".dll", "0Harmony.dll", "0Harmony-1.2.dll", "0Harmony12.dll", "HarmonyX.dll" }
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static int GetRequestedMajor(AssemblyName requested)
    {
        if (requested.Version is not null)
            return requested.Version.Major;

        var name = requested.Name ?? string.Empty;
        return name.IndexOf("12", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("1.2", StringComparison.OrdinalIgnoreCase) >= 0
            ? 1
            : 0;
    }

    private static bool IsCompatible(AssemblyName requested, AssemblyName? candidate)
    {
        if (candidate is null || !IsHarmonyName(candidate.Name))
            return false;

        // ResolveEventArgs binds by assembly identity, not by the on-disk
        // filename. A file named 0Harmony12.dll must not be returned for a
        // request whose simple name is 0Harmony.
        if (!string.Equals(requested.Name, candidate.Name, StringComparison.OrdinalIgnoreCase))
            return false;

        var requiredMajor = GetRequestedMajor(requested);
        if (requiredMajor > 0 && candidate.Version is not null &&
            candidate.Version.Major != requiredMajor)
            return false;

        return requested.Version is null || candidate.Version is null ||
               requested.Version.Major == candidate.Version.Major;
    }

    private static AssemblyName? SafeGetAssemblyName(Assembly assembly)
    {
        try { return assembly.GetName(); }
        catch { return null; }
    }

    private static bool IsHarmonyName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return false;

        return string.Equals(name, "0Harmony", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "0Harmony12", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "0Harmony-1.2", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "HarmonyX", StringComparison.OrdinalIgnoreCase);
    }

    private void ReportOnce(string key, string message)
    {
        lock (_sync)
        {
            if (!_reported.Add(key))
                return;
        }

        _log?.Invoke(message);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _searchRoots.Clear();
            _resolving.Clear();
        }
    }
}
