using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HorizonCompatibility;

/// <summary>
/// Orders classic TLDLoader DLLs using their CLR AssemblyRef metadata, so a
/// referenced library is initialized before the mod that consumes it.
/// </summary>
internal static class LegacyAssemblyDependencyOrder
{
    private sealed class AssemblyNode
    {
        public string Path { get; }
        public string Name { get; }
        public AssemblyName[] References { get; }
        public int PendingDependencies { get; set; }
        public HashSet<AssemblyNode> Dependencies { get; } = new HashSet<AssemblyNode>();
        public List<AssemblyNode> Dependants { get; } = new List<AssemblyNode>();
        public bool Emitted { get; set; }

        public AssemblyNode(string path, string name, AssemblyName[] references)
        {
            Path = path;
            Name = name;
            References = references;
        }

        public int Priority => Name.Equals("__AMT", StringComparison.OrdinalIgnoreCase)
            ? 0
            : Name.Equals("RUNDEN_AI", StringComparison.OrdinalIgnoreCase)
                ? 1
                : 2;
    }

    public static string[] Sort(IEnumerable<string> assemblyPaths, Action<string>? log = null)
    {
        var paths = (assemblyPaths ?? Array.Empty<string>())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(SafeFullPath)
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var nodes = new List<AssemblyNode>(paths.Length);
        var nodesByName = new Dictionary<string, AssemblyNode>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths)
        {
            string name;
            AssemblyName[] references;
            try
            {
                var identity = AssemblyName.GetAssemblyName(path);
                name = identity.Name ?? Path.GetFileNameWithoutExtension(path);
                references = ReadReferences(path);
            }
            catch (Exception ex)
            {
                // Keep non-managed or damaged DLLs in the queue. The real loader
                // will report the load failure, but one bad file must not block
                // every other independent mod from starting.
                name = Path.GetFileNameWithoutExtension(path);
                references = Array.Empty<AssemblyName>();
                log?.Invoke("Legacy dependency scan could not read " +
                    Path.GetFileName(path) + ": " + ex.GetType().Name);
            }

            var node = new AssemblyNode(path, name, references);
            if (nodesByName.TryGetValue(name, out var existing))
            {
                log?.Invoke("Duplicate classic assembly identity '" + name +
                    "' found at " + Path.GetFileName(path) +
                    "; using " + Path.GetFileName(existing.Path) + ".");
                continue;
            }

            nodesByName.Add(name, node);
            nodes.Add(node);
        }

        foreach (var node in nodes)
        {
            foreach (var reference in node.References)
            {
                if (string.IsNullOrWhiteSpace(reference.Name) ||
                    !nodesByName.TryGetValue(reference.Name, out var dependency))
                    continue;

                AddDependency(node, dependency);
            }
        }

        // __AMT historically ships as a separate runtime library for BackpackMod.
        // Some archived builds omit the AssemblyRef, so keep this known ordering
        // constraint in addition to the metadata-derived graph.
        if (nodesByName.TryGetValue("__AMT", out var amt) &&
            nodesByName.TryGetValue("BackpackMod", out var backpack))
        {
            AddDependency(backpack, amt);
        }

        var ordered = new List<string>(nodes.Count);
        while (ordered.Count < nodes.Count)
        {
            var next = nodes
                .Where(node => !node.Emitted && node.PendingDependencies == 0)
                .OrderBy(node => node.Priority)
                .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(node => node.Path, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (next is null)
            {
                // A cycle in legacy AssemblyRefs must not deadlock the entire
                // TLDLoader boot. Break it deterministically and report it.
                next = nodes
                    .Where(node => !node.Emitted)
                    .OrderBy(node => node.Priority)
                    .ThenBy(node => node.Name, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(node => node.Path, StringComparer.OrdinalIgnoreCase)
                    .First();

                log?.Invoke("Legacy assembly dependency cycle detected near '" +
                    next.Name + "'; continuing with a deterministic fallback order.");
                next.PendingDependencies = 0;
            }

            next.Emitted = true;
            ordered.Add(next.Path);

            foreach (var dependant in next.Dependants)
            {
                if (!dependant.Emitted && dependant.PendingDependencies > 0)
                    dependant.PendingDependencies--;
            }
        }

        if (ordered.Count > 0)
        {
            log?.Invoke("Classic mod load order: " +
                string.Join(" -> ", ordered.Select(Path.GetFileNameWithoutExtension)));
        }

        return ordered.ToArray();
    }

    private static void AddDependency(AssemblyNode dependant, AssemblyNode dependency)
    {
        if (ReferenceEquals(dependant, dependency) ||
            !dependant.Dependencies.Add(dependency))
            return;

        dependant.PendingDependencies++;
        dependency.Dependants.Add(dependant);
    }

    private static AssemblyName[] ReadReferences(string path)
    {
        try
        {
            return Assembly.ReflectionOnlyLoadFrom(path).GetReferencedAssemblies();
        }
        catch
        {
            // ReflectionOnlyLoadFrom is not available on every Unity runtime.
            // AssemblyName.GetAssemblyName only reads the identity, so use the
            // PE metadata reader below when available and fall back to no refs.
            return ReadReferencesFromMetadata(path);
        }
    }

    private static AssemblyName[] ReadReferencesFromMetadata(string path)
    {
        try
        {
            // Loading an assembly into the active AppDomain here would run the
            // resolver before topological order has been established. Only read
            // AssemblyName metadata from disk.
            var identity = AssemblyName.GetAssemblyName(path);
            return identity.GetReferencedAssemblies();
        }
        catch
        {
            return Array.Empty<AssemblyName>();
        }
    }

    private static string SafeFullPath(string path)
    {
        try { return Path.GetFullPath(path); }
        catch { return path; }
    }
}

/// <summary>
/// Deterministic fallback for legacy mods that call Type.GetMethod(name) while
/// the target game exposes overloaded members. The CLR's default name-only
/// lookup throws AmbiguousMatchException in that case.
/// </summary>
public static class LegacyReflectionShim
{
    public static MethodInfo? GetMethodSafe(Type? type, string name) =>
        GetMethodSafe(
            type,
            name,
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);

    public static MethodInfo? GetMethodSafe(Type? type, string name, BindingFlags flags)
    {
        if (type is null || string.IsNullOrWhiteSpace(name))
            return null;

        try
        {
            return type.GetMethod(name, flags);
        }
        catch (AmbiguousMatchException)
        {
            // Prefer a single non-generic parameterless method, which is the
            // common reflection pattern used by classic OnLoad helpers.
        }
        catch
        {
            return null;
        }

        MethodInfo[] candidates;
        try
        {
            candidates = type.GetMethods(flags | BindingFlags.FlattenHierarchy)
                .Where(method =>
                    string.Equals(method.Name, name, StringComparison.Ordinal) &&
                    !method.ContainsGenericParameters)
                .ToArray();
        }
        catch
        {
            return null;
        }

        if (candidates.Length == 0)
            return null;

        var parameterless = candidates
            .Where(method => method.GetParameters().Length == 0)
            .ToArray();
        if (parameterless.Length == 1)
            return parameterless[0];

        var pool = parameterless.Length > 1 ? parameterless : candidates;
        return pool
            .OrderBy(method => method.GetParameters().Length)
            .ThenBy(method => method.GetParameters().Count(parameter => !parameter.IsOptional))
            .ThenBy(method => method.IsPublic ? 0 : 1)
            .ThenBy(method => GetDeclaringTypeDistance(type, method.DeclaringType))
            .ThenBy(method => SafeSignature(method), StringComparer.Ordinal)
            .FirstOrDefault();
    }

    private static int GetDeclaringTypeDistance(Type target, Type? declaringType)
    {
        var distance = 0;
        for (var current = target; current is not null; current = current.BaseType, distance++)
        {
            if (current == declaringType)
                return distance;
        }

        return int.MaxValue;
    }

    private static string SafeSignature(MethodInfo method)
    {
        try { return method.ToString() ?? method.Name; }
        catch { return method.Name; }
    }
}
