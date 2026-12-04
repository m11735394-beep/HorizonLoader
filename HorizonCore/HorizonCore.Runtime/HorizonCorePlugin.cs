using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorizonCore;

[BepInPlugin("m11735394-beep.horizonloader.core", "HorizonCore Runtime", EngineVersion)]
public sealed class HorizonCorePlugin : BaseUnityPlugin
{
    private const string EngineVersion = "1.1.0";
    private readonly List<LegacyModRuntime> _legacyMods = new List<LegacyModRuntime>();
    private readonly HashSet<string> _loadedHorizonPluginGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private GameObject? _host;
    private Type? _legacyLoaderType;
    private object? _legacyLoaderInstance;
    private bool _legacyStarted;

    private string GameRoot =>
        Directory.GetParent(Application.dataPath)?.FullName ?? AppDomain.CurrentDomain.BaseDirectory;

    private string HorizonRoot => Path.Combine(GameRoot, "HorizonCore");
    private string HorizonPluginsRoot => Path.Combine(GameRoot, "HorizonMods", "plugins");
    private string LegacyModsRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        "TheLongDrive",
        "Mods");

    private void Awake()
    {
        _host = new GameObject("HorizonCoreHost")
        {
            hideFlags = HideFlags.None
        };
        DontDestroyOnLoad(_host);

        Directory.CreateDirectory(HorizonRoot);
        Directory.CreateDirectory(HorizonPluginsRoot);
        Directory.CreateDirectory(Path.Combine(GameRoot, "HorizonMods", "assets"));

        InstallAssemblyResolver();
        WriteEngineStatus("HorizonCore", true, "Runtime host created; DontDestroyOnLoad host is visible.");

        StartCoroutine(BootstrapAfterBepInEx());
    }

    private IEnumerator BootstrapAfterBepInEx()
    {
        yield return null;
        LoadHorizonPlugins();
        LoadLegacyTldLoader();
        WriteEngineStatus(
            "HorizonCore",
            true,
            "HorizonCore Runtime finished plugin and legacy bootstrap.");
    }

    private void Update()
    {
        for (var i = 0; i < _legacyMods.Count; i++)
            InvokeLegacyAction(_legacyMods[i], _legacyMods[i].UpdateAction, "Update");
    }

    private void FixedUpdate()
    {
        for (var i = 0; i < _legacyMods.Count; i++)
            InvokeLegacyAction(_legacyMods[i], _legacyMods[i].FixedUpdateAction, "FixedUpdate");
    }

    private void OnGUI()
    {
        for (var i = 0; i < _legacyMods.Count; i++)
            InvokeLegacyAction(_legacyMods[i], _legacyMods[i].OnGUIAction, "OnGUI");
    }

    private void InstallAssemblyResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
    }

    private Assembly? ResolveAssembly(object? sender, ResolveEventArgs args)
    {
        try
        {
            var simpleName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(simpleName))
                return null;

            var searchRoots = new[]
            {
                Path.Combine(GameRoot, "HorizonMods", "plugins"),
                Path.Combine(GameRoot, "BepInEx", "plugins"),
                Path.Combine(GameRoot, "BepInEx", "core"),
                Path.Combine(Application.dataPath, "Managed")
            };

            foreach (var root in searchRoots)
            {
                if (!Directory.Exists(root))
                    continue;

                var direct = Path.Combine(root, simpleName + ".dll");
                if (File.Exists(direct))
                    return Assembly.LoadFrom(direct);

                var recursive = Directory.EnumerateFiles(
                    root,
                    simpleName + ".dll",
                    SearchOption.AllDirectories).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(recursive))
                    return Assembly.LoadFrom(recursive);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore AssemblyResolve failed: " + ex.Message);
        }

        return null;
    }

    private void LoadHorizonPlugins()
    {
        Directory.CreateDirectory(HorizonPluginsRoot);

        var candidates = new List<PluginCandidate>();
        foreach (var dll in Directory.EnumerateFiles(
            HorizonPluginsRoot,
            "*.dll",
            SearchOption.AllDirectories).OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var assembly = LoadAssembly(dll);
                foreach (var type in GetLoadableTypes(assembly))
                {
                    if (!typeof(BaseUnityPlugin).IsAssignableFrom(type) ||
                        type.IsAbstract)
                        continue;

                    var guid = GetPluginGuid(type);
                    if (string.IsNullOrWhiteSpace(guid))
                        continue;

                    candidates.Add(new PluginCandidate(
                        guid,
                        GetPluginDisplayName(type, guid),
                        type,
                        assembly,
                        GetDependencyGuids(type),
                        dll));
                }
            }
            catch (Exception ex)
            {
                Logger.LogError("HorizonCore could not inspect " + Path.GetFileName(dll) + ": " + ex);
                WriteEngineStatus(Path.GetFileNameWithoutExtension(dll), false, ex.Message);
            }
        }

        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var info in Chainloader.PluginInfos)
                loaded.Add(info.Key);
        }
        catch
        {
        }

        foreach (var candidate in candidates)
        {
            if (loaded.Contains(candidate.Guid))
            {
                _loadedHorizonPluginGuids.Add(candidate.Guid);
                continue;
            }
        }

        var pending = candidates
            .Where(candidate => !loaded.Contains(candidate.Guid))
            .GroupBy(candidate => candidate.Guid, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        var guard = pending.Count * 2 + 1;
        while (pending.Count > 0 && guard-- > 0)
        {
            var progress = false;
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var candidate = pending[i];
                var dependenciesReady = candidate.Dependencies.All(dependency =>
                    loaded.Contains(dependency) ||
                    pending.Any(other => other.Guid.Equals(dependency, StringComparison.OrdinalIgnoreCase)));

                if (!dependenciesReady)
                    continue;

                if (TryLoadHorizonPlugin(candidate))
                {
                    loaded.Add(candidate.Guid);
                    _loadedHorizonPluginGuids.Add(candidate.Guid);
                }

                pending.RemoveAt(i);
                progress = true;
            }

            if (!progress)
                break;
        }

        // Soft/unresolved dependencies should not deadlock the entire catalog.
        foreach (var candidate in pending)
        {
            if (TryLoadHorizonPlugin(candidate))
                loaded.Add(candidate.Guid);
        }
    }

    private bool TryLoadHorizonPlugin(PluginCandidate candidate)
    {
        try
        {
            if (_host is null)
                return false;

            var host = new GameObject("HorizonCorePlugin-" + SanitizeName(candidate.Name))
            {
                hideFlags = HideFlags.None
            };
            DontDestroyOnLoad(host);
            host.transform.SetParent(_host.transform, false);
            host.AddComponent(candidate.Type);

            WriteEngineStatus(
                candidate.Guid,
                true,
                candidate.Name + " loaded from HorizonMods/plugins.");
            Logger.LogInfo("HorizonCore: loaded " + candidate.Name + " [" + candidate.Guid + "].");
            return true;
        }
        catch (Exception ex)
        {
            WriteEngineStatus(candidate.Guid, false, candidate.Name + ": " + ex);
            Logger.LogError("HorizonCore: failed to start " + candidate.Name + ": " + ex);
            return false;
        }
    }

    private Assembly LoadAssembly(string path)
    {
        var existing = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
        {
            try
            {
                return string.Equals(
                    assembly.Location,
                    path,
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });

        return existing ?? Assembly.LoadFrom(path);
    }

    private void LoadLegacyTldLoader()
    {
        if (_legacyStarted)
            return;

        _legacyStarted = true;

        try
        {
            var loaderPath = Path.Combine(Application.dataPath, "Managed", "TLDLoader.dll");
            if (!File.Exists(loaderPath))
            {
                WriteEngineStatus("TLDLoader", true, "No TLDLoader.dll found; legacy bridge is inactive.");
                return;
            }

            var loaderAssembly = LoadAssembly(loaderPath);
            var modType = loaderAssembly.GetType("TLDLoader.Mod", false);
            _legacyLoaderType = loaderAssembly.GetType("TLDLoader.ModLoader", false);

            if (modType is null || _legacyLoaderType is null)
            {
                WriteEngineStatus("TLDLoader", false, "TLDLoader.Mod or TLDLoader.ModLoader is missing.");
                return;
            }

            Directory.CreateDirectory(LegacyModsRoot);
            PrepareLegacyLoader(_legacyLoaderType, LegacyModsRoot);
            LoadLegacyAssetBundles();
            _legacyLoaderInstance = CreateLegacyLoaderHost(_legacyLoaderType, LegacyModsRoot);

            var legacyScanRoots = new[]
            {
                LegacyModsRoot,
                Path.Combine(GameRoot, "BepInEx", "plugins"),
                HorizonPluginsRoot
            };

            var dlls = legacyScanRoots
                .Where(Directory.Exists)
                .SelectMany(root => Directory.EnumerateFiles(root, "*.dll", SearchOption.AllDirectories))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => !Path.GetFileName(path).Equals("TLDLoader.dll", StringComparison.OrdinalIgnoreCase))
                .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            foreach (var dll in dlls)
                StartLegacyAssembly(dll, modType);

            WriteEngineStatus(
                "TLDLoader",
                true,
                "HorizonCore started " + _legacyMods.Count + " legacy TLDLoader.Mod instance(s).");
        }
        catch (Exception ex)
        {
            WriteEngineStatus("TLDLoader", false, ex.ToString());
            Logger.LogError("HorizonCore legacy bootstrap failed: " + ex);
        }
    }

    private void PrepareLegacyLoader(Type loaderType, string modsRoot)
    {
        TrySetMember(loaderType, null, "ModsFolder", modsRoot);
        EnsureCollection(loaderType, null, "Mods");
        EnsureMember(loaderType, null, "Settings", modsRoot);
        EnsureMember(loaderType, null, "Config", modsRoot);
    }

    private object? CreateLegacyLoaderHost(Type loaderType, string modsRoot)
    {
        if (typeof(MonoBehaviour).IsAssignableFrom(loaderType))
        {
            var existing = UnityEngine.Object.FindObjectOfType(loaderType);
            var component = existing;
            if (component is null)
            {
                var host = new GameObject("HorizonCore-TLDLoaderHost")
                {
                    hideFlags = HideFlags.None
                };
                DontDestroyOnLoad(host);
                component = host.AddComponent(loaderType);
            }

            TrySetMember(loaderType, component, "ModsFolder", modsRoot);
            EnsureCollection(loaderType, component, "Mods");
            TrySetMember(loaderType, null, "Instance", component);
            return component;
        }

        var instance = Activator.CreateInstance(loaderType);
        TrySetMember(loaderType, instance, "ModsFolder", modsRoot);
        EnsureCollection(loaderType, instance, "Mods");
        TrySetMember(loaderType, null, "Instance", instance);
        InvokeIfPresent(loaderType, instance, "Init");
        InvokeIfPresent(loaderType, instance, "Initialize");
        return instance;
    }

    private void LoadLegacyAssetBundles()
    {
        foreach (var path in new[]
        {
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Core", "core.unity3d"),
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Settings", "settingsui.unity3d")
        })
        {
            if (!File.Exists(path))
                continue;

            try
            {
                var bundle = AssetBundle.LoadFromFile(path);
                if (bundle is null)
                    Logger.LogWarning("HorizonCore: could not load legacy asset bundle " + path);
                else
                    Logger.LogInfo("HorizonCore: loaded legacy asset bundle " + path);
            }
            catch (Exception ex)
            {
                Logger.LogWarning("HorizonCore: legacy asset bundle failed " + path + ": " + ex.Message);
            }
        }
    }

    private void StartLegacyAssembly(string dllPath, Type modType)
    {
        try
        {
            var bytes = File.ReadAllBytes(dllPath);
            var gameVersion = string.IsNullOrWhiteSpace(Application.version)
                ? "unknown"
                : Application.version;
            var rewritten = 0;
            var cacheHit = false;

            var translated = HorizonCorePatchCache.GetOrCreate(
                GameRoot,
                bytes,
                gameVersion,
                dllPath,
                () => LegacyEmulator.RewriteAssembly(
                    bytes,
                    dllPath,
                    out rewritten,
                    message => Logger.LogInfo(message)),
                out cacheHit);
            var assembly = Assembly.Load(translated);

            foreach (var type in GetLoadableTypes(assembly)
                .Where(type => !type.IsAbstract && modType.IsAssignableFrom(type)))
            {
                var instance = Activator.CreateInstance(type);
                if (instance is null)
                    continue;

                PrepareLegacyMod(type, instance, dllPath);
                AddLegacyModToLoader(instance);

                FindLegacyMethod(type, "OnLoad")?.Invoke(instance, null);

                var updateAction = CreateLegacyAction(FindLegacyMethod(type, "Update"), instance);
                var fixedUpdateAction = CreateLegacyAction(FindLegacyMethod(type, "FixedUpdate"), instance);
                var onGuiAction = CreateLegacyAction(FindLegacyMethod(type, "OnGUI"), instance);

                _legacyMods.Add(new LegacyModRuntime(
                    Path.GetFileNameWithoutExtension(dllPath),
                    type.FullName ?? type.Name,
                    instance,
                    updateAction,
                    fixedUpdateAction,
                    onGuiAction));

                WriteEngineStatus(
                    Path.GetFileNameWithoutExtension(dllPath),
                    true,
                    "Legacy TLDLoader.Mod started. " +
                    (cacheHit
                        ? "Cecil patch cache hit."
                        : "Cecil translation completed with rewrites=" +
                          rewritten.ToString(System.Globalization.CultureInfo.InvariantCulture) + "."));
            }
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            WriteEngineStatus(
                Path.GetFileNameWithoutExtension(dllPath),
                false,
                real.ToString());
            Logger.LogError(
                "HorizonCore: classic mod " +
                Path.GetFileName(dllPath) +
                " failed: " +
                real);
        }
    }

    private static Action? CreateLegacyAction(MethodInfo? method, object instance)
    {
        if (method is null ||
            method.GetParameters().Length != 0 ||
            method.ReturnType != typeof(void))
            return null;

        try
        {
            return method.CreateDelegate(typeof(Action), instance) as Action;
        }
        catch
        {
            return null;
        }
    }

    private void PrepareLegacyMod(Type type, object instance, string dllPath)
    {
        var modFolder = Path.GetDirectoryName(dllPath) ?? LegacyModsRoot;
        var assets = Path.Combine(modFolder, "Assets");

        foreach (var member in new[]
        {
            "ModFolder", "ModPath", "ModDirectory", "Folder", "Path",
            "modFolder", "modPath", "modfolder", "modpath", "folder", "path"
        })
            TrySetString(type, instance, member, modFolder);

        foreach (var member in new[]
        {
            "AssetsPath", "AssetsFolder", "AssetsDirectory",
            "assetsPath", "assetsFolder", "assets"
        })
            TrySetString(type, instance, member, assets);

        EnsureMember(type, instance, "Settings", modFolder);
        EnsureMember(type, instance, "Config", modFolder);
    }

    private void AddLegacyModToLoader(object instance)
    {
        if (_legacyLoaderType is null)
            return;

        var collection = GetMemberValue(_legacyLoaderType, _legacyLoaderInstance, "Mods");
        if (collection is IList list)
        {
            if (!list.Contains(instance))
                list.Add(instance);
            return;
        }

        var add = collection?.GetType().GetMethods(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .FirstOrDefault(method =>
                method.Name == "Add" &&
                method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType.IsInstanceOfType(instance));
        add?.Invoke(collection, new[] { instance });
    }

    private static MethodInfo? FindLegacyMethod(Type type, string name) =>
        type.GetMethod(
            name,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            null,
            Type.EmptyTypes,
            null);

    private void InvokeLegacyAction(LegacyModRuntime mod, Action? action, string name)
    {
        if (action is null)
            return;

        try
        {
            action();
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            WriteEngineStatus(mod.AssemblyName, false, name + ": " + real);
            Logger.LogError(
                "HorizonCore: " +
                mod.TypeName +
                " threw from " +
                name +
                ": " +
                real);
        }
    }

    private static Type[] GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }
    }

    private static string GetPluginGuid(Type type)
    {
        var attribute = type.GetCustomAttributes(false).FirstOrDefault(
            item => item.GetType().FullName == "BepInEx.BepInPlugin");
        return attribute?.GetType().GetProperty("GUID")?.GetValue(attribute)?.ToString() ?? string.Empty;
    }

    private static string GetPluginDisplayName(Type type, string guid)
    {
        var attribute = type.GetCustomAttributes(false).FirstOrDefault(
            item => item.GetType().FullName == "BepInEx.BepInPlugin");
        return attribute?.GetType().GetProperty("Name")?.GetValue(attribute)?.ToString() ?? guid;
    }

    private static string[] GetDependencyGuids(Type type)
    {
        return type.GetCustomAttributes(false)
            .Where(item => item.GetType().FullName == "BepInEx.BepInDependency")
            .Select(item => item.GetType().GetProperty("DependencyGUID")?.GetValue(item)?.ToString())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Cast<string>()
            .ToArray();
    }

    private static string SanitizeName(string value)
    {
        var builder = new StringBuilder(value);
        foreach (var character in Path.GetInvalidFileNameChars())
            builder.Replace(character, '_');
        return builder.ToString();
    }

    private static Exception Unwrap(Exception exception) =>
        exception is TargetInvocationException invocation && invocation.InnerException is not null
            ? Unwrap(invocation.InnerException)
            : exception;

    private static MemberInfo? FindMember(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var field = current.GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);
            if (field is not null)
                return field;

            var property = current.GetProperty(
                name,
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);
            if (property is not null)
                return property;
        }

        return null;
    }

    private static object? GetMemberValue(Type ownerType, object? owner, string name)
    {
        var member = FindMember(ownerType, name);
        return member switch
        {
            FieldInfo field => field.GetValue(field.IsStatic ? null : owner),
            PropertyInfo property => property.GetValue(property.GetGetMethod(true)?.IsStatic == true ? null : owner, null),
            _ => null
        };
    }

    private static bool TrySetMember(Type ownerType, object? owner, string name, object? value)
    {
        var member = FindMember(ownerType, name);
        try
        {
            if (member is FieldInfo field && !field.IsInitOnly)
            {
                field.SetValue(field.IsStatic ? null : owner, value);
                return true;
            }

            if (member is PropertyInfo property)
            {
                var setter = property.GetSetMethod(true);
                if (setter is null)
                    return false;

                setter.Invoke(setter.IsStatic ? null : owner, new[] { value });
                return true;
            }
        }
        catch
        {
        }

        return false;
    }

    private static void TrySetString(Type ownerType, object owner, string name, string value)
    {
        var member = FindMember(ownerType, name);
        var memberType = member switch
        {
            FieldInfo field => field.FieldType,
            PropertyInfo property => property.PropertyType,
            _ => null
        };

        if (memberType == typeof(string))
            TrySetMember(ownerType, owner, name, value);
    }

    private static void EnsureCollection(Type ownerType, object? owner, string name)
    {
        var member = FindMember(ownerType, name);
        var memberType = member switch
        {
            FieldInfo field => field.FieldType,
            PropertyInfo property => property.PropertyType,
            _ => null
        };
        if (memberType is null)
            return;

        var current = GetMemberValue(ownerType, owner, name);
        if (current is not null)
            return;

        object? value = null;
        if (memberType.IsGenericType &&
            memberType.GetGenericTypeDefinition() == typeof(List<>))
        {
            value = Activator.CreateInstance(memberType);
        }
        else if (!memberType.IsInterface && !memberType.IsAbstract)
        {
            try { value = Activator.CreateInstance(memberType); } catch { }
        }

        if (value is not null)
            TrySetMember(ownerType, owner, name, value);
    }

    private static void EnsureMember(Type ownerType, object? owner, string name, string fallbackPath)
    {
        var member = FindMember(ownerType, name);
        if (member is null)
            return;

        var memberType = member switch
        {
            FieldInfo field => field.FieldType,
            PropertyInfo property => property.PropertyType,
            _ => null
        };

        object? value = null;
        if (memberType == typeof(string))
        {
            value = fallbackPath;
        }
        else if (memberType is not null && memberType.IsValueType)
        {
            value = Activator.CreateInstance(memberType);
        }
        else if (memberType is not null && !memberType.IsAbstract && !memberType.IsInterface)
        {
            try { value = Activator.CreateInstance(memberType); } catch { }
        }

        if (value is not null)
            TrySetMember(ownerType, owner, name, value);
    }

    private static void InvokeIfPresent(Type ownerType, object instance, string name)
    {
        FindLegacyMethod(ownerType, name)?.Invoke(instance, null);
    }

    private void WriteEngineStatus(string id, bool success, string message)
    {
        try
        {
            Directory.CreateDirectory(HorizonRoot);
            var entries = new List<EngineStatusEntry>();
            var statusPath = Path.Combine(HorizonRoot, "status.json");

            if (File.Exists(statusPath))
            {
                using var input = File.OpenRead(statusPath);
                var serializer = new DataContractJsonSerializer(typeof(List<EngineStatusEntry>));
                entries = serializer.ReadObject(input) as List<EngineStatusEntry> ?? entries;
            }

            entries.RemoveAll(entry => entry.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            entries.Add(new EngineStatusEntry
            {
                Id = id,
                Success = success,
                Message = message,
                TimestampUtc = DateTimeOffset.UtcNow
            });

            if (entries.Count > 100)
                entries = entries.Skip(entries.Count - 100).ToList();

            using var output = File.Create(statusPath);
            var writer = new DataContractJsonSerializer(typeof(List<EngineStatusEntry>));
            writer.WriteObject(output, entries);
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: status file write failed: " + ex.Message);
        }
    }

    [DataContract]
    private sealed class EngineStatusEntry
    {
        [DataMember(Name = "id")]
        public string Id { get; set; } = string.Empty;

        [DataMember(Name = "success")]
        public bool Success { get; set; }

        [DataMember(Name = "message")]
        public string Message { get; set; } = string.Empty;

        [DataMember(Name = "timestampUtc")]
        public DateTimeOffset TimestampUtc { get; set; }
    }

    private sealed class PluginCandidate
    {
        public string Guid { get; }
        public string Name { get; }
        public Type Type { get; }
        public Assembly Assembly { get; }
        public string[] Dependencies { get; }
        public string Path { get; }

        public PluginCandidate(
            string guid,
            string name,
            Type type,
            Assembly assembly,
            string[] dependencies,
            string path)
        {
            Guid = guid;
            Name = name;
            Type = type;
            Assembly = assembly;
            Dependencies = dependencies;
            Path = path;
        }
    }

    private sealed class LegacyModRuntime
    {
        public string AssemblyName { get; }
        public string TypeName { get; }
        public object Instance { get; }
        public Action? UpdateAction { get; }
        public Action? FixedUpdateAction { get; }
        public Action? OnGUIAction { get; }

        public LegacyModRuntime(
            string assemblyName,
            string typeName,
            object instance,
            Action? updateAction,
            Action? fixedUpdateAction,
            Action? onGuiAction)
        {
            AssemblyName = assemblyName;
            TypeName = typeName;
            Instance = instance;
            UpdateAction = updateAction;
            FixedUpdateAction = fixedUpdateAction;
            OnGUIAction = onGuiAction;
        }

    }
}
