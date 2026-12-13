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
using HorizonPerformance;
using HorizonCompatibility;

namespace HorizonCore;

[BepInPlugin("m11735394-beep.horizonloader.core", "HorizonCore Runtime", EngineVersion)]
public sealed class HorizonCorePlugin : BaseUnityPlugin
{
    private const string EngineVersion = "1.2.6";
    private readonly List<LegacyModRuntime> _legacyMods = new List<LegacyModRuntime>();
    private readonly HashSet<string> _legacyConfigPreparationKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _legacyConfigPreparationPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loadedHorizonPluginGuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private GameObject? _host;
    private Type? _legacyLoaderType;
    private object? _legacyLoaderInstance;
    private GameObject? _legacyLoaderHost;
    private AssetBundle? _legacyCoreAssetBundle;
    private AssetBundle? _legacySettingsAssetBundle;
    private GUISkin? _legacyGuiSkin;
    private GameObject? _legacySubsystemHost;
    private object? _legacyHarmony;
    private bool _legacyStarted;
    private bool _legacyWorldStarted;
    private string _legacyRuntimeStatus = "NotStarted";
    private int _lastLegacySaveFrame = -1;
    private readonly HashSet<string> _legacyGuiErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _legacyModErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _multiToolHarmonyErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<MethodBase> _legacyLifecyclePatchMethods = new HashSet<MethodBase>();
    private bool _legacyCallbackHostsDiagnosticLogged;
    private int _legacyCallbackHostFailureStreak;
    private bool _legacyCallbackHostFailureLogged;
    private bool _legacyCallbackHostMaintenancePaused;
    private int _legacyOptimizerFailureStreak;
    private bool _legacyOptimizerFailureLogged;
    private bool _legacyOptimizerPaused;
    private int _legacyExplicitCallbackDepth;
    private readonly Dictionary<string, string> _legacyBundlePathCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _legacySceneHandlesDispatched = new HashSet<int>();
    private readonly object _legacyBundleCacheLock = new object();
    private static HorizonCorePlugin? _activeRuntime;

    /// <summary>
    /// Explicit legacy bootstrap state consumed by the in-game overlay.
    /// Loading the assembly alone is not considered a successful startup.
    /// </summary>
    public static string LegacyRuntimeStatus =>
        _activeRuntime?._legacyRuntimeStatus ?? "Unavailable";

    public static bool IsLegacyRuntimeReady =>
        string.Equals(LegacyRuntimeStatus, "Succeeded", StringComparison.OrdinalIgnoreCase);

    private HorizonOptimizer? _optimizer;
    private HorizonOnlineModule? _horizonOnlineModule;
    private LegacyHarmonyAssemblyResolver? _legacyHarmonyResolver;
    private float _legacyGuiReadyAt;
    private float _nextLegacyGuiSkinRetryAt;
    private float _nextStartupReadyLogAt;
    private float _nextLegacyDatabaseWaitLogAt;
    private bool _legacyMenuHarmonyInstalled;
    private bool _multiToolUiHarmonyInstalled;
    private bool _multiToolBootstrapped;
    private bool _legacyMenuInitialized;
    private bool _legacyLoaderInitializerInvoked;
    private Type? _legacyPlayerControllerType;
    private bool _legacyPlayerControllerTypeResolved;
    private float _nextLegacyPlayerControllerProbeAt;
    private bool _cachedLegacyPlayerControllerPresent;
    private float _nextLegacyMenuBootstrapRetryAt;
    private int _legacyPauseUiFrame = -1;
    private Assembly? _legacyModUiAssembly;
    private Action[] _legacyModUiActions = Array.Empty<Action>();
    private float _nextLegacyModUiResolveAt;
    private int _legacyModUiFailureStreak;
    private bool _legacyModUiFailureLogged;
    private bool _legacyModUiPaused;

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
        _activeRuntime = this;
        _optimizer = new HorizonOptimizer(
            message => Logger.LogInfo("HorizonCore optimizer: " + message),
            applySettings: true);
        HorizonRenderScaler.Ensure();
        _horizonOnlineModule = HorizonOnlineModule.Ensure(message => Logger.LogInfo("HorizonOnline: " + message));
        HorizonLegacyBugfixes.Ensure(message => Logger.LogInfo("2023 Legacy Bugfixes: " + message));
        _host = new GameObject("HorizonCoreHost")
        {
            hideFlags = HideFlags.None
        };
        DontDestroyOnLoad(_host);

        Directory.CreateDirectory(HorizonRoot);
        Directory.CreateDirectory(HorizonPluginsRoot);
        Directory.CreateDirectory(Path.Combine(GameRoot, "HorizonMods", "assets"));

        _legacyHarmonyResolver = new LegacyHarmonyAssemblyResolver(
            message => Logger.LogDebug("HorizonCore: " + message));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(GameRoot, "BepInEx", "core"));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(GameRoot, "BepInEx", "plugins"));
        _legacyHarmonyResolver.AddSearchRoot(HorizonRoot);
        _legacyHarmonyResolver.AddSearchRoot(HorizonPluginsRoot);
        _legacyHarmonyResolver.AddSearchRoot(LegacyModsRoot);
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(Application.dataPath, "Managed"));

        InstallAssemblyResolver();
        SceneManager.sceneLoaded += OnLegacySceneLoaded;
        _legacyGuiReadyAt = Time.unscaledTime + 2f;
        WriteEngineStatus("HorizonCore", true, "Runtime host created; DontDestroyOnLoad host is visible.");

        StartCoroutine(BootstrapAfterBepInEx());
    }

    private IEnumerator BootstrapAfterBepInEx()
    {
        yield return null;
        LoadHorizonPlugins();

        var legacyModeRequested = IsLegacyModeConfiguredFromLauncher();
        if (legacyModeRequested)
            EnsureBundledLegacyLoaderPayload();

        var legacyLoaderPath = Path.Combine(Application.dataPath, "Managed", "TLDLoader.dll");
        if (File.Exists(legacyLoaderPath))
        {
            if (!IsLegacyStartupContextReady())
            {
                Logger.LogInfo(
                    "HorizonCore: legacy startup context is not ready yet; starting the classic loader without blocking DLL discovery.");
            }
        }
        else if (legacyModeRequested)
        {
            Logger.LogWarning(
                "HorizonCore: config.json requests 2023 Legacy, but the bundled TLDLoader payload is missing.");
        }

        yield return StartCoroutine(LoadLegacyTldLoaderRoutine());
        WriteEngineStatus(
            "HorizonCore",
            true,
            "HorizonCore Runtime finished plugin and legacy bootstrap.");
    }

    private bool IsLegacyModeConfiguredFromLauncher()
    {
        foreach (var path in GetLauncherConfigCandidates())
        {
            try
            {
                if (!File.Exists(path))
                    continue;

                var json = File.ReadAllText(path);
                var serializer = new DataContractJsonSerializer(typeof(LauncherRuntimeConfig));
                using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
                if (serializer.ReadObject(stream) is not LauncherRuntimeConfig config)
                    continue;

                var value = config.TargetGameVersionPascal ??
                            config.TargetGameVersionCamel ??
                            config.TargetGameVersionSnake ??
                            string.Empty;

                if (value.IndexOf("2023", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    value.IndexOf("legacy", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: config.json legacy-mode read failed: " + ex.Message);
            }
        }

        return false;
    }

    private IEnumerable<string> GetLauncherConfigCandidates()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        return new[]
        {
            Path.Combine(localAppData, "HorizonLoader", "config.json"),
            Path.Combine(roamingAppData, "HorizonLoader", "config.json"),
            Path.Combine(GameRoot, "config.json"),
            Path.Combine(AppContext.BaseDirectory, "config.json")
        }.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private void EnsureBundledLegacyLoaderPayload()
    {
        var sourceRoot = Path.Combine(GameRoot, "HorizonCore", "TLDLoader");
        var managedRoot = Path.Combine(Application.dataPath, "Managed");
        Directory.CreateDirectory(managedRoot);

        foreach (var relativePath in new[]
        {
            "TLDLoader.dll",
            Path.Combine("TLDLoader_Core", "core.unity3d"),
            Path.Combine("TLDLoader_Settings", "settingsui.unity3d")
        })
        {
            var source = Path.Combine(sourceRoot, relativePath);
            var destination = Path.Combine(managedRoot, relativePath);

            try
            {
                if (!File.Exists(source))
                    continue;

                var destinationDirectory = Path.GetDirectoryName(destination);
                if (!string.IsNullOrWhiteSpace(destinationDirectory))
                    Directory.CreateDirectory(destinationDirectory);

                if (!File.Exists(destination) ||
                    new FileInfo(destination).Length != new FileInfo(source).Length)
                {
                    File.Copy(source, destination, true);
                    Logger.LogInfo("HorizonCore: restored legacy loader payload " + relativePath);
                }
            }
            catch (Exception ex)
            {
                Logger.LogWarning(
                    "HorizonCore: could not restore legacy payload " +
                    relativePath + ": " + ex.Message);
            }
        }
    }

    [DataContract]
    private sealed class LauncherRuntimeConfig
    {
        [DataMember(Name = "TargetGameVersion")]
        public string? TargetGameVersionPascal { get; set; }

        [DataMember(Name = "targetGameVersion")]
        public string? TargetGameVersionCamel { get; set; }

        [DataMember(Name = "target_game_version")]
        public string? TargetGameVersionSnake { get; set; }
    }

    private bool IsLegacyStartupContextReady()
    {
        try
        {
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                string.Equals(assembly.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase));
            var mainType = gameAssembly?.GetType("mainscript", false);
            if (mainType is null)
                return false;

            var mainInstance = GetMemberValue(mainType, null, "M");
            if (mainInstance is null ||
                (mainInstance is UnityEngine.Object unityMain && unityMain == null))
                return false;

            var menu = GetMemberValue(mainInstance.GetType(), mainInstance, "menu");
            if (menu is null ||
                (menu is UnityEngine.Object unityMenu && unityMenu == null))
                return false;

            var language = GetMemberValue(menu.GetType(), menu, "language");
            if (language is null ||
                (language is UnityEngine.Object unityLanguage && unityLanguage == null))
                return false;

            var distanceMethod = mainType.GetMethod(
                "DistanceRead",
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);
            if (distanceMethod is not null)
                distanceMethod.Invoke(distanceMethod.IsStatic ? null : mainInstance, null);

            return true;
        }
        catch (Exception ex)
        {
            if (Time.unscaledTime >= _nextStartupReadyLogAt)
            {
                Logger.LogDebug("HorizonCore: legacy startup readiness probe is not ready: " + Unwrap(ex).Message);
                _nextStartupReadyLogAt = Time.unscaledTime + 10f;
            }
            return false;
        }
    }

    private void EnsureLegacyTldLoaderCallbackHostsActive()
    {
        if (_legacyCallbackHostMaintenancePaused)
            return;

        try
        {
            if (_legacyLoaderHost is not null && !_legacyLoaderHost.activeSelf)
            {
                _legacyLoaderHost.SetActive(true);
                Logger.LogInfo("HorizonCore: reactivated TLDLoader host for legacy callback servicing.");
            }

            if (_legacyLoaderInstance is Behaviour loaderBehaviour &&
                !loaderBehaviour.enabled)
            {
                loaderBehaviour.enabled = true;
                Logger.LogInfo("HorizonCore: re-enabled TLDLoader ModLoader component.");
            }

            if (_legacySubsystemHost is not null && !_legacySubsystemHost.activeSelf)
            {
                _legacySubsystemHost.SetActive(true);
                Logger.LogInfo(
                    "HorizonCore: reactivated TLDLoader Keybind/ModSettings/ModUI subsystem host.");
            }

            if (!_legacyCallbackHostsDiagnosticLogged)
            {
                _legacyCallbackHostsDiagnosticLogged = true;
                LogLegacyLoaderLifecycleDiagnostics();
            }
            _legacyCallbackHostFailureStreak = 0;
            _legacyCallbackHostFailureLogged = false;
        }
        catch (Exception ex)
        {
            _legacyCallbackHostFailureStreak++;
            if (!_legacyCallbackHostFailureLogged)
            {
                _legacyCallbackHostFailureLogged = true;
                Logger.LogWarning("HorizonCore: legacy TLDLoader callback host maintenance failed: " + Unwrap(ex));
            }
            if (_legacyCallbackHostFailureStreak > 10)
            {
                _legacyCallbackHostMaintenancePaused = true;
                Logger.LogWarning("HorizonCore: TLDLoader host maintenance paused after more than 10 consecutive failures.");
            }
        }
    }

    private void PatchLegacyModLifecycleMethods(Type modType)
    {
        if (_legacyHarmony is null)
            return;

        var harmonyType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.Harmony", false))
            .FirstOrDefault(type => type is not null);
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);
        var prefix = GetType().GetMethod(
            nameof(LegacyModLifecyclePrefix),
            BindingFlags.Static | BindingFlags.NonPublic);

        if (harmonyType is null || harmonyMethodType is null || prefix is null)
            return;

        var patched = 0;
        foreach (var methodName in new[]
        {
            "Update", "OnUpdate", "FixedUpdate", "LateUpdate", "OnGUI"
        })
        {
            foreach (var method in FindLegacyMethods(
                modType,
                methodName,
                Type.EmptyTypes))
            {
                if (!_legacyLifecyclePatchMethods.Add(method))
                    continue;

                ApplyLegacyHarmonyPatch(
                    harmonyType,
                    harmonyMethodType,
                    method,
                    prefix,
                    null);
                patched++;
            }
        }

        if (patched > 0)
        {
            Logger.LogInfo(
                "HorizonCore: lifecycle ownership patch installed for " +
                modType.FullName + ": " +
                patched.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " recurring method(s). Native TLDLoader callbacks are suppressed; HorizonCore is the single owner.");
        }
    }

    private static bool LegacyModLifecyclePrefix(
        object __instance,
        MethodBase __originalMethod)
    {
        var runtime = _activeRuntime;
        if (runtime is null)
            return true;

        return runtime._legacyExplicitCallbackDepth > 0;
    }

    private void LogLegacyLoaderLifecycleDiagnostics()
    {
        try
        {
            if (_legacyLoaderType is not null)
            {
                var loaderComponent = _legacyLoaderInstance as Behaviour;
                Logger.LogInfo(
                    "HorizonCore: TLDLoader ModLoader lifecycle state: " +
                    "type=" + _legacyLoaderType.FullName +
                    "; hostActive=" + (_legacyLoaderHost?.activeSelf.ToString() ?? "null") +
                    "; enabled=" + (loaderComponent?.enabled.ToString() ?? "n/a") + ".");

                foreach (var methodName in new[] { "Update", "FixedUpdate", "LateUpdate", "OnGUI" })
                {
                    var method = _legacyLoaderType.GetMethods(
                            BindingFlags.Instance | BindingFlags.Static |
                            BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(candidate =>
                            candidate.Name == methodName &&
                            candidate.GetParameters().Length == 0);

                    Logger.LogInfo(
                        "HorizonCore: TLDLoader.ModLoader." + methodName +
                        " declaration=" + (method?.DeclaringType?.FullName ?? "none") +
                        "; virtual=" + (method?.IsVirtual.ToString() ?? "n/a") + ".");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: TLDLoader lifecycle reflection diagnostics failed: " +
                Unwrap(ex));
        }
    }

    private void Update()
    {
        if (_optimizer is not null && !_legacyOptimizerPaused)
        {
            try
            {
                _optimizer.Tick();
                _legacyOptimizerFailureStreak = 0;
                _legacyOptimizerFailureLogged = false;
            }
            catch (Exception ex)
            {
                _legacyOptimizerFailureStreak++;
                if (!_legacyOptimizerFailureLogged)
                {
                    _legacyOptimizerFailureLogged = true;
                    Logger.LogWarning("HorizonCore: optimizer Update failed: " + Unwrap(ex));
                }
                if (_legacyOptimizerFailureStreak > 10)
                {
                    _legacyOptimizerPaused = true;
                    _optimizer.Dispose();
                    _optimizer = null;
                    Logger.LogWarning("HorizonCore: optimizer disabled after more than 10 consecutive failures.");
                }
            }
        }
        EnsureLegacyTldLoaderCallbackHostsActive();

        // Classic DLL discovery must never depend on the game's menu object graph.
        // Retry only the optional native menu/keybind bridge after the game creates it.
        if (_legacyStarted &&
            !_legacyMenuInitialized &&
            Time.unscaledTime >= _nextLegacyMenuBootstrapRetryAt)
        {
            _nextLegacyMenuBootstrapRetryAt = Time.unscaledTime + 1.5f;
            EnsureLegacyMenuIntegration("update-retry");
        }

        DispatchLegacyDatabaseLoadCallbacks();
        EnsureLegacyWorldOnLoadCallbacks();

        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (!IsLegacyModReadyForRuntimeCallbacks(mod))
                continue;

            InvokeLegacyActions(mod.UpdateActions, mod, "Update");
            InvokeLegacyActions(mod.OnUpdateActions, mod, "OnUpdate");
        }
    }

    private bool HasLegacyPlayerController()
    {
        if (Time.unscaledTime < _nextLegacyPlayerControllerProbeAt)
            return _cachedLegacyPlayerControllerPresent;

        _nextLegacyPlayerControllerProbeAt = Time.unscaledTime + 0.75f;
        if (!_legacyPlayerControllerTypeResolved)
        {
            _legacyPlayerControllerTypeResolved = true;
            try
            {
                var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(assembly =>
                        string.Equals(
                            assembly.GetName().Name,
                            "Assembly-CSharp",
                            StringComparison.OrdinalIgnoreCase));

                if (gameAssembly is not null)
                {
                    _legacyPlayerControllerType = gameAssembly.GetType("fpscontroller", false) ??
                        gameAssembly.GetTypes().FirstOrDefault(type =>
                            string.Equals(
                                type.Name,
                                "fpscontroller",
                                StringComparison.OrdinalIgnoreCase));
                }
            }
            catch (ReflectionTypeLoadException ex)
            {
                _legacyPlayerControllerType = ex.Types
                    .Where(type => type is not null)
                    .FirstOrDefault(type =>
                        string.Equals(
                            type!.Name,
                            "fpscontroller",
                            StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: player-controller type lookup failed: " + Unwrap(ex).Message);
            }
        }

        if (_legacyPlayerControllerType is null)
        {
            _cachedLegacyPlayerControllerPresent = false;
            return false;
        }

        try
        {
            var controller = UnityEngine.Object.FindObjectOfType(_legacyPlayerControllerType);
            _cachedLegacyPlayerControllerPresent = controller is UnityEngine.Object unityController && unityController != null;
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: player-controller probe failed: " + Unwrap(ex).Message);
            _cachedLegacyPlayerControllerPresent = false;
        }

        return _cachedLegacyPlayerControllerPresent;
    }

    private bool IsLegacyWorldActive(Scene activeScene)
    {
        if (!activeScene.IsValid() || !activeScene.isLoaded)
            return false;

        // The Long Drive can leave the menu scene loaded while "Continue"
        // creates the actual player. The controller is the reliable signal.
        if (HasLegacyPlayerController())
            return true;

        var sceneName = activeScene.name ?? string.Empty;
        var looksLikeMenu = activeScene.buildIndex == 0 ||
                            sceneName.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0;
        return !looksLikeMenu;
    }

    private bool EnsureMultiToolBootstrapped(Assembly assembly, object? modInstance)
    {
        if (_multiToolBootstrapped)
            return true;

        _multiToolBootstrapped = true;
        try
        {
            SeedMultiToolConfigPath(assembly, modInstance);
            EnsureMultiToolOnLoadPrerequisites(assembly, modInstance);
            return true;
        }
        catch (Exception ex)
        {
            Logger.LogDebug(
                "HorizonCore: M-ultiTool one-time bootstrap failed: " + Unwrap(ex).Message);
            return false;
        }
    }

    private void SeedMultiToolConfigPath(Assembly assembly, object? modInstance)
    {
        try
        {
            var configType = assembly.GetType("MultiTool.Modules.Config", false);
            if (configType is null)
                return;

            var configDirectory = Path.Combine(
                LegacyModsRoot,
                "Config",
                "Mod Settings",
                "M-ultiTool");
            Directory.CreateDirectory(configDirectory);

            var field = configType.GetField(
                "configPath",
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);

            if (field is null || field.FieldType != typeof(string))
                return;

            object? target = field.IsStatic
                ? null
                : (modInstance is not null && configType.IsInstanceOfType(modInstance) ? modInstance : null);

            if (!field.IsStatic && target is null)
                return;

            var current = field.GetValue(target) as string;
            if (!string.Equals(current, configDirectory, StringComparison.OrdinalIgnoreCase))
            {
                field.SetValue(target, configDirectory);
                Logger.LogInfo("HorizonCore: M-ultiTool configPath seeded once: " + configDirectory);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: M-ultiTool configPath seed skipped: " + Unwrap(ex).Message);
        }
    }

    private bool EnsureMultiToolOnLoadPrerequisites(Assembly assembly, object? modInstance)
    {
        try
        {
            var multiToolType = assembly.GetType("MultiTool.MultiTool", false);
            if (multiToolType is null)
                return false;

            if (GetMemberValue(multiToolType, null, "mod") is null &&
                modInstance is not null &&
                GetMemberType(multiToolType, "mod") is Type modMemberType &&
                modMemberType.IsInstanceOfType(modInstance))
            {
                TrySetMember(multiToolType, null, "mod", modInstance);
            }

            EnsureMultiToolReferenceMember(multiToolType, modInstance, "Renderer");
            EnsureMultiToolReferenceMember(multiToolType, modInstance, "Configuration");
            EnsureMultiToolReferenceMember(multiToolType, modInstance, "Binds");

            var renderer = GetMemberValue(multiToolType, null, "Renderer") ??
                           GetMemberValue(multiToolType, modInstance, "Renderer");
            var rendererType = assembly.GetType("MultiTool.Modules.GUIRenderer", false) ??
                               renderer?.GetType();

            if (renderer is null && rendererType is not null &&
                typeof(UnityEngine.Object).IsAssignableFrom(rendererType))
            {
                try
                {
                    renderer = UnityEngine.Object.FindObjectOfType(rendererType);
                    if (renderer is not null)
                    {
                        TrySetMember(multiToolType, null, "Renderer", renderer);
                        TrySetMember(multiToolType, modInstance, "Renderer", renderer);
                    }
                }
                catch { }
            }

            if (rendererType is not null)
                EnsureMultiToolReferenceMember(rendererType, renderer, "Tabs");

            var loadingReady = EnsureMultiToolLoadingObject();
            var stylingReady = BootstrapMultiToolStyling(assembly);

            var checks = new[]
            {
                ("MultiTool.MultiTool.Renderer", GetMemberValue(multiToolType, null, "Renderer") ?? GetMemberValue(multiToolType, modInstance, "Renderer")),
                ("MultiTool.MultiTool.Configuration", GetMemberValue(multiToolType, null, "Configuration") ?? GetMemberValue(multiToolType, modInstance, "Configuration")),
                ("MultiTool.MultiTool.Binds", GetMemberValue(multiToolType, null, "Binds") ?? GetMemberValue(multiToolType, modInstance, "Binds")),
                ("MultiTool.MultiTool.mod", GetMemberValue(multiToolType, null, "mod")),
                ("TLDLoader.ModLoader.loading", loadingReady ? GetMultiToolLoadingObject() : null),
                ("MultiTool.Modules.GUIRenderer.Tabs", rendererType is null ? null : GetMemberValue(rendererType, renderer, "Tabs")),
                ("MultiTool.Utilities.UI.Styling._hasInitialised", stylingReady ? true : null)
            };

            var allReady = true;
            foreach (var check in checks)
            {
                var ready = check.Item2 is not null;
                if (!ready)
                    allReady = false;
                Logger.LogInfo(
                    "HorizonCore: M-ultiTool prerequisite " + check.Item1 +
                    "=" + (ready ? "ready" : "NULL") + ".");
            }

            return allReady;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: M-ultiTool OnLoad prerequisite reflection failed: " + Unwrap(ex));
            return false;
        }
    }

    private UnityEngine.GameObject? GetMultiToolLoadingObject()
    {
        try
        {
            var modLoaderType = FindLoadedLegacyType("TLDLoader.ModLoader");
            if (modLoaderType is null)
                return null;

            var field = modLoaderType.GetField(
                "loading",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field is null)
                return null;

            return field.GetValue(null) as UnityEngine.GameObject;
        }
        catch
        {
            return null;
        }
    }

    private bool EnsureMultiToolLoadingObject()
    {
        try
        {
            var modLoaderType = FindLoadedLegacyType("TLDLoader.ModLoader");
            if (modLoaderType is null)
                return false;

            var field = modLoaderType.GetField(
                "loading",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field is null || field.FieldType != typeof(UnityEngine.GameObject))
                return false;

            var current = field.GetValue(null) as UnityEngine.GameObject;
            if (current != null)
                return true;

            var guard = new UnityEngine.GameObject("HorizonLoader.MultiToolLoadingGuard")
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            guard.SetActive(false);
            field.SetValue(null, guard);
            Logger.LogWarning(
                "HorizonCore: created fallback TLDLoader.ModLoader.loading GameObject for M-ultiTool.");
            return field.GetValue(null) is UnityEngine.GameObject assigned && assigned != null;
        }
        catch (Exception ex)
        {
            Logger.LogDebug(
                "HorizonCore: M-ultiTool loading GameObject initialization skipped: " +
                Unwrap(ex).Message);
            return false;
        }
    }

    private bool BootstrapMultiToolStyling(Assembly assembly)
    {
        try
        {
            var stylingType = assembly.GetType("MultiTool.Utilities.UI.Styling", false);
            if (stylingType is null)
                return false;

            var flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            var initializedField = stylingType.GetField("_hasInitialised", flags);
            if (initializedField is not null &&
                initializedField.FieldType == typeof(bool) &&
                initializedField.GetValue(null) is bool initialized &&
                initialized)
                return true;

            var bootstrap = stylingType.GetMethod(
                "Bootstrap",
                flags,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            if (bootstrap is null)
                return false;

            bootstrap.Invoke(null, null);

            var ready = initializedField is not null &&
                        initializedField.FieldType == typeof(bool) &&
                        initializedField.GetValue(null) is bool value &&
                        value;
            Logger.LogInfo(
                "HorizonCore: M-ultiTool Utilities.UI.Styling.Bootstrap() " +
                (ready ? "completed." : "returned without _hasInitialised=true."));
            return ready;
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: M-ultiTool Styling.Bootstrap() failed: " +
                Unwrap(ex));
            return false;
        }
    }

    private static Type? FindLoadedLegacyType(string fullName)
    {
        return AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(fullName, false))
            .FirstOrDefault(type => type is not null);
    }

    private static bool EnsureMultiToolReferenceMember(Type ownerType, object? owner, string memberName)
    {
        try
        {
            if (GetMemberValue(ownerType, owner, memberName) is not null)
                return true;

            var memberType = GetMemberType(ownerType, memberName);
            if (memberType is null)
                return false;

            if (memberName.Equals("mod", StringComparison.OrdinalIgnoreCase) &&
                owner is not null &&
                memberType.IsInstanceOfType(owner))
            {
                if (TrySetMember(ownerType, null, memberName, owner))
                    return true;
            }

            if (typeof(UnityEngine.Object).IsAssignableFrom(memberType))
            {
                try
                {
                    var existing = UnityEngine.Object.FindObjectOfType(memberType);
                    if (existing is not null && TrySetMember(ownerType, owner, memberName, existing))
                        return true;
                }
                catch { }
            }

            object? value = CreateLegacyDefaultValue(memberType, string.Empty);
            return value is not null && TrySetMember(ownerType, owner, memberName, value);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsMultiToolAssemblyIdentity(params string?[] values)
    {
        foreach (var value in values)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;

            var normalized = (value ?? string.Empty).Replace("-", string.Empty).Replace("_", string.Empty);
            if (normalized.IndexOf("MultiTool", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    private void EnsureLegacyMultiToolRuntimeState(LegacyModRuntime mod)
    {
        try
        {
            if (mod is null ||
                ((mod.AssemblyName ?? string.Empty).IndexOf("MultiTool", StringComparison.OrdinalIgnoreCase) < 0 &&
                 (mod.TypeName ?? string.Empty).IndexOf("MultiTool", StringComparison.OrdinalIgnoreCase) < 0))
                return;

            var multiToolType = mod.Instance.GetType().Assembly.GetType("MultiTool.MultiTool", false);
            if (multiToolType is null)
                return;

            TrySetMember(multiToolType, mod.Instance, "isOnMainMenu", false);
            TrySetMember(multiToolType, mod.Instance, "loaded", true);

            var renderer = GetMemberValue(multiToolType, mod.Instance, "Renderer") ??
                           GetMemberValue(multiToolType, null, "Renderer");
            var rendererEnabled = false;
            if (renderer is Behaviour behaviour)
            {
                behaviour.enabled = true;
                rendererEnabled = true;
            }
            else if (renderer is not null)
            {
                rendererEnabled = TrySetMember(renderer.GetType(), renderer, "enabled", true);
            }

            var rendererTypes = GetLoadableTypes(mod.Instance.GetType().Assembly)
                .Where(type =>
                    string.Equals(type.FullName, "MultiTool.Modules.GUIRenderer", StringComparison.Ordinal) ||
                    string.Equals(type.Name, "GUIRenderer", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            foreach (var rendererType in rendererTypes)
            {
                var enabledField = rendererType.GetField(
                    "enabled",
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (enabledField is not null && enabledField.FieldType == typeof(bool))
                {
                    if (enabledField.IsStatic)
                    {
                        enabledField.SetValue(null, true);
                        rendererEnabled = true;
                    }
                    else
                    {
                        foreach (var candidate in UnityEngine.Object.FindObjectsOfType(rendererType))
                        {
                            if (candidate is UnityEngine.Object unityCandidate && unityCandidate != null)
                            {
                                enabledField.SetValue(candidate, true);
                                rendererEnabled = true;
                            }
                        }
                    }
                }

                var enabledProperty = rendererType.GetProperty(
                    "enabled",
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (enabledProperty?.PropertyType == typeof(bool) &&
                    enabledProperty.GetSetMethod(true) is not null)
                {
                    var setter = enabledProperty.GetSetMethod(true)!;
                    if (setter.IsStatic)
                    {
                        enabledProperty.SetValue(null, true, null);
                        rendererEnabled = true;
                    }
                    else
                    {
                        foreach (var candidate in UnityEngine.Object.FindObjectsOfType(rendererType))
                        {
                            if (candidate is UnityEngine.Object unityCandidate && unityCandidate != null)
                            {
                                enabledProperty.SetValue(candidate, true, null);
                                rendererEnabled = true;
                            }
                        }
                    }
                }
            }

            Logger.LogInfo(
                "HorizonCore: M-ultiTool world state enforced after OnLoad(): " +
                "isOnMainMenu=false; loaded=true; Renderer.enabled=" +
                rendererEnabled.ToString().ToLowerInvariant() + ".");
        }
        catch (Exception ex)
        {
            Logger.LogWarning("HorizonCore: M-ultiTool state enforcement failed: " + Unwrap(ex));
        }
    }

    private void EnsureLegacyWorldOnLoadCallbacks()
    {
        if (_legacyMods.Count == 0)
            return;

        var activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
            return;

        var sceneName = activeScene.name ?? string.Empty;
        var looksLikeMenu = activeScene.buildIndex == 0 ||
                            sceneName.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0;
        var hasPlayerController = HasLegacyPlayerController();
        var isMenu = looksLikeMenu && !hasPlayerController;

        if (isMenu)
        {
            for (var i = 0; i < _legacyMods.Count; i++)
                _legacyMods[i].OnLoadInvoked = false;
            return;
        }

        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (!IsLegacyModReadyForRuntimeCallbacks(mod) ||
                mod.OnLoadInvoked || mod.OnLoadActions.Length == 0)
                continue;

            EnsureLegacyMenuLoadBeforeWorldLoad(mod);
            mod.OnLoadInvoked = true;
            EnsureLegacyModConfigReady(mod);
            if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                EnsureMultiToolBootstrapped(mod.Instance.GetType().Assembly, mod.Instance);
            Logger.LogInfo(
                "HorizonCore: invoking TLDLoader.Mod OnLoad() for " +
                mod.TypeName + " from " + mod.AssemblyName +
                " (world Update() guarantee).");
            InvokeLegacyActions(mod.OnLoadActions, mod, "OnLoad");
            EnsureLegacyMultiToolRuntimeState(mod);
        }
    }

    private bool EnsureLegacyMenuLoadBeforeWorldLoad(LegacyModRuntime mod)
    {
        if (mod.OnMenuLoadInvoked || mod.OnMenuLoadActions.Length == 0)
        {
            mod.OnMenuLoadInvoked = true;
            return true;
        }

        mod.OnMenuLoadInvoked = true;
        EnsureLegacyModConfigReady(mod);
        Logger.LogInfo(
            "HorizonCore: invoking TLDLoader.Mod OnMenuLoad() before OnLoad() for " +
            mod.TypeName + " from " + mod.AssemblyName + ".");
        return InvokeLegacyActions(mod.OnMenuLoadActions, mod, "OnMenuLoad");
    }

    private void DispatchLegacyDatabaseLoadCallbacks()
    {
        var hasPending = false;
        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var candidate = _legacyMods[i];
            if (!candidate.DatabaseLoadInvoked && candidate.DbLoadActions.Length > 0)
            {
                hasPending = true;
                break;
            }
        }
        if (!hasPending)
            return;

        if (!LegacyTldDatabaseBridge.IsDatabaseReady(out var waitReason))
        {
            if (Time.unscaledTime >= _nextLegacyDatabaseWaitLogAt)
            {
                Logger.LogDebug("HorizonCore: waiting to dispatch TLDLoader dbLoad() callbacks: " + waitReason);
                _nextLegacyDatabaseWaitLogAt = Time.unscaledTime + 10f;
            }
            return;
        }

        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (mod.DatabaseLoadInvoked || mod.DbLoadActions.Length == 0)
                continue;
            EnsureLegacyModConfigReady(mod);

            // Mark before invocation: a failing mod must not execute a partial database
            // augmentation repeatedly on every Unity frame.
            mod.DatabaseLoadInvoked = true;
            if (!LegacyTldDatabaseBridge.ShouldLoadInDatabase(
                mod.Instance.GetType(),
                mod.Instance,
                out var reason))
            {
                // An explicit LoadInDB=false is a successful opt-out. A failed
                // getter is not: keep this mod out of Update/scene callbacks.
                mod.DatabaseLoadSucceeded = !reason.StartsWith(
                    "LoadInDB getter failed",
                    StringComparison.OrdinalIgnoreCase);
                Logger.LogDebug(
                    "HorizonCore: skipped " + mod.TypeName +
                    " database callback because LoadInDB is disabled or unavailable: " + reason);
                continue;
            }

            Logger.LogInfo(
                "HorizonCore: invoking TLDLoader dbLoad() for " +
                mod.TypeName + " from " + mod.AssemblyName + ".");
            mod.DatabaseLoadSucceeded = InvokeLegacyActions(mod.DbLoadActions, mod, "dbLoad");
            if (!mod.DatabaseLoadSucceeded)
                continue;

            var compatibilityReport = LegacyTldDatabaseBridge.EnsureKuriAttachEverythingComponents(
                mod.Instance.GetType());
            if (!string.IsNullOrWhiteSpace(compatibilityReport))
                Logger.LogInfo("HorizonCore: " + compatibilityReport);
        }
    }

    private void FixedUpdate()
    {
        EnsureLegacyTldLoaderCallbackHostsActive();
        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (IsLegacyModReadyForRuntimeCallbacks(mod))
                InvokeLegacyActions(mod.FixedUpdateActions, mod, "FixedUpdate");
        }
    }

    private void LateUpdate()
    {
        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (IsLegacyModReadyForRuntimeCallbacks(mod))
                InvokeLegacyActions(mod.LateUpdateActions, mod, "LateUpdate");
        }
    }

    private static bool IsLegacyModReadyForRuntimeCallbacks(LegacyModRuntime mod) =>
        !mod.RuntimePaused &&
        (mod.DbLoadActions.Length == 0 ||
         (mod.DatabaseLoadInvoked && mod.DatabaseLoadSucceeded));

    private bool HasPendingLegacyDatabaseCallbacks() =>
        _legacyMods.Any(mod => mod.DbLoadActions.Length > 0 && !mod.DatabaseLoadInvoked);

    private void OnGUI()
    {
        EnsureLegacyTldLoaderCallbackHostsActive();
        var activeScene = SceneManager.GetActiveScene();
        if (Time.unscaledTime < _legacyGuiReadyAt ||
            !activeScene.IsValid() ||
            !activeScene.isLoaded ||
            Event.current is null)
            return;

        if (_legacyGuiSkin is null)
        {
            try { _legacyGuiSkin = GUI.skin; }
            catch { }
        }
        if (_legacyLoaderType is not null)
            EnsureLegacyLoaderGuiSkin();

        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (!IsLegacyModReadyForRuntimeCallbacks(mod))
                continue;

            var previousDepth = GUI.depth;
            var previousMatrix = GUI.matrix;
            var previousColor = GUI.color;
            var previousBackground = GUI.backgroundColor;
            var previousContent = GUI.contentColor;
            var previousSkin = GUI.skin;

            try
            {
                GUI.depth = 0;
                GUI.matrix = Matrix4x4.identity;

                if (HasUsableLegacyGuiSkin(_legacyGuiSkin))
                    GUI.skin = _legacyGuiSkin!;

                InvokeLegacyActions(mod.OnGUIActions, mod, "OnGUI");
                mod.RecordCallbackSuccess("OnGUIState");
            }
            catch (Exception ex)
            {
                // State restoration can fail independently of the mod callback itself.
                var streak = mod.RecordCallbackFailure("OnGUIState");
                var key = mod.AssemblyName + "|" + mod.TypeName + "|OnGUIState";
                if (_legacyModErrorKeys.Add(key))
                {
                    Logger.LogWarning(
                        "HorizonCore: isolated legacy OnGUI state handling failed for " +
                        mod.TypeName + ": " + Unwrap(ex).Message);
                }

                if (streak > 10)
                {
                    mod.RuntimePaused = true;
                    Logger.LogWarning(
                        "HorizonCore: paused TLDLoader.Mod " + mod.TypeName +
                        " after more than 10 consecutive OnGUI state failures.");
                }
            }
            finally
            {
                try { GUI.skin = previousSkin; } catch { }
                GUI.depth = previousDepth;
                GUI.matrix = previousMatrix;
                GUI.color = previousColor;
                GUI.backgroundColor = previousBackground;
                GUI.contentColor = previousContent;
            }
        }
    }

    private void OnLegacySceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!scene.IsValid() || !scene.isLoaded || _legacyMods.Count == 0 ||
            !_legacySceneHandlesDispatched.Add(scene.handle))
            return;

        var sceneName = scene.name ?? string.Empty;
        var isMenu = scene.buildIndex == 0 ||
                     sceneName.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0;
        var enteringGameWorld = !isMenu && !_legacyWorldStarted;
        if (isMenu)
        {
            _legacyWorldStarted = false;
            for (var i = 0; i < _legacyMods.Count; i++)
                _legacyMods[i].OnLoadInvoked = false;
        }
        else
        {
            _legacyWorldStarted = true;
        }

        StartCoroutine(DispatchLegacySceneCallbacks(scene, isMenu, enteringGameWorld));
    }

    private IEnumerator DispatchLegacySceneCallbacks(
        Scene scene,
        bool isMenu,
        bool enteringGameWorld)
    {
        // Scene callbacks must not race the itemdatabase readiness gate. This
        // guarantees every dependency's dbLoad() is attempted before any
        // dependent mod sees OnMenuLoad(), OnLoad() or OnNewGame().
        while (HasPendingLegacyDatabaseCallbacks())
        {
            DispatchLegacyDatabaseLoadCallbacks();
            if (HasPendingLegacyDatabaseCallbacks())
                yield return null;
        }

        if (!scene.IsValid() || !scene.isLoaded)
            yield break;

        var readyMods = _legacyMods
            .Where(IsLegacyModReadyForRuntimeCallbacks)
            .ToArray();
        var total = readyMods.Length;
        var phase = isMenu
            ? "Ініціалізація модів у меню"
            : "Ініціалізація модів у світі";
        var successful = 0;
        if (total > 0)
            WriteEngineProgress(phase, 0, total, "Підготовка callback-ів...", 0, 0, false);

        for (var i = 0; i < total; i++)
        {
            var mod = readyMods[i];
            EnsureLegacyModConfigReady(mod);
            if (isMenu)
                EnsureLegacyMenuLoadBeforeWorldLoad(mod);
            else if (enteringGameWorld && !mod.OnLoadInvoked)
            {
                EnsureLegacyMenuLoadBeforeWorldLoad(mod);
                mod.OnLoadInvoked = true;
                if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                    EnsureMultiToolBootstrapped(mod.Instance.GetType().Assembly, mod.Instance);
                InvokeLegacyActions(mod.OnLoadActions, mod, "OnLoad");
                EnsureLegacyMultiToolRuntimeState(mod);
            }

            InvokeLegacyIntActions(mod.OnLevelWasLoadedActions, mod, scene.buildIndex, "OnLevelWasLoaded");
            InvokeLegacyActions(mod.OnSceneLoadedActions, mod, "OnSceneLoaded");
            if (enteringGameWorld)
                InvokeLegacyActions(mod.OnNewGameActions, mod, "OnNewGame");

            var errorPrefix = mod.AssemblyName + "|" + mod.TypeName + "|";
            var modFailed = _legacyModErrorKeys.Any(key =>
                key.StartsWith(errorPrefix, StringComparison.OrdinalIgnoreCase));
            if (!modFailed)
                successful++;

            WriteEngineProgress(
                phase,
                i + 1,
                total,
                mod.AssemblyName,
                successful,
                (i + 1) - successful,
                false);

            // Yield after each mod so the in-game overlay can redraw its
            // shared lifecycle progress toast between legacy callbacks.
            yield return null;
        }

        if (total > 0)
        {
            WriteEngineProgress(
                phase,
                total,
                total,
                "Готово",
                successful,
                total - successful,
                true);
        }
    }

    private void OnDestroy()
    {
        _optimizer?.Dispose();
        if (_horizonOnlineModule != null)
        {
            UnityEngine.Object.Destroy(_horizonOnlineModule.gameObject);
            _horizonOnlineModule = null;
        }
        SceneManager.sceneLoaded -= OnLegacySceneLoaded;
        AppDomain.CurrentDomain.AssemblyResolve -= ResolveAssembly;
        _legacyHarmonyResolver?.Dispose();
        if (ReferenceEquals(_activeRuntime, this))
            _activeRuntime = null;
    }

    private void InstallAssemblyResolver()
    {
        AppDomain.CurrentDomain.AssemblyResolve += ResolveAssembly;
    }

    private Assembly? ResolveAssembly(object? sender, ResolveEventArgs args)
    {
        try
        {
            if (_legacyHarmonyResolver?.Handles(args) == true)
                return _legacyHarmonyResolver.Resolve(args);

            var simpleName = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(simpleName))
                return null;

            var searchRoots = new[]
            {
                Path.Combine(GameRoot, "HorizonMods", "plugins"),
                Path.Combine(GameRoot, "BepInEx", "plugins"),
                Path.Combine(GameRoot, "BepInEx", "core"),
                LegacyModsRoot,
                Path.Combine(LegacyModsRoot, "References"),
                Path.Combine(LegacyModsRoot, "Libs"),
                Path.Combine(LegacyModsRoot, "Assets"),
                Path.Combine(Application.dataPath, "Managed")
            }
            .Where(Directory.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

            var candidateNames = simpleName.Equals("#!AMT", StringComparison.OrdinalIgnoreCase) ||
                                 simpleName.Equals("AMT", StringComparison.OrdinalIgnoreCase)
                ? new[] { "#!AMT.dll", "AMT.dll", "__AMT.dll" }
                : simpleName.Equals("RUNDEN_AI", StringComparison.OrdinalIgnoreCase)
                    ? new[] { "RUNDEN_AI.dll" }
                    : new[] { simpleName + ".dll" };

            foreach (var root in searchRoots)
            {
                foreach (var candidateName in candidateNames)
                {
                    var direct = Path.Combine(root, candidateName);
                    if (File.Exists(direct))
                        return Assembly.LoadFrom(direct);

                    var recursive = Directory.EnumerateFiles(
                        root,
                        candidateName,
                        SearchOption.AllDirectories).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(recursive))
                        return Assembly.LoadFrom(recursive);
                }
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

    private IEnumerator LoadLegacyTldLoaderRoutine()
    {
        if (_legacyStarted)
            yield break;

        if (IsEmbeddedLegacyRuntimeClaimedByOverlay())
        {
            _legacyRuntimeStatus = "DelegatedToOverlay";
            Logger.LogInfo(
                "HorizonCore: HorizonInGameMenu already owns the embedded 2023 Legacy runtime; HorizonCore will not start a duplicate TLDLoader instance.");
            yield break;
        }

        _legacyStarted = true;
        _legacyRuntimeStatus = "Starting";
        Type? modType = null;
        string[] dlls = Array.Empty<string>();

        try
        {
            var loaderPath = Path.Combine(Application.dataPath, "Managed", "TLDLoader.dll");
            if (!File.Exists(loaderPath))
            {
                _legacyRuntimeStatus = "Failed";
                WriteEngineStatus("TLDLoader", true, "No TLDLoader.dll found; legacy bridge is inactive.");
                Logger.LogWarning(
                    "HorizonCore: TLDLoader.dll is missing at " + loaderPath + "; embedded 2023 Legacy startup cannot continue.");
                yield break;
            }

            var loaderAssembly = LoadAssembly(loaderPath);
            modType = loaderAssembly.GetType("TLDLoader.Mod", false);
            _legacyLoaderType = loaderAssembly.GetType("TLDLoader.ModLoader", false);

            if (modType is null || _legacyLoaderType is null)
            {
                _legacyRuntimeStatus = "Failed";
                WriteEngineStatus("TLDLoader", false, "TLDLoader.Mod or TLDLoader.ModLoader is missing.");
                Logger.LogError("HorizonCore: TLDLoader.Mod or TLDLoader.ModLoader is missing from " + loaderPath);
                yield break;
            }

            Directory.CreateDirectory(LegacyModsRoot);
            LoadLegacyAssetBundles();

            // Static dependencies must be populated before AddComponent can
            // run TLDLoader.ModLoader.Awake().
            PrepareLegacyLoader(_legacyLoaderType, LegacyModsRoot);
            _legacyLoaderInstance = CreateLegacyLoaderHost(_legacyLoaderType, LegacyModsRoot);
            if (_legacyLoaderInstance is not null)
                PrepareLegacyLoader(_legacyLoaderType, LegacyModsRoot, _legacyLoaderInstance);

            InitializeLegacySubsystems(loaderAssembly);
            PatchLegacyLoaderMethods(loaderAssembly);
            if (!IsLegacyStartupContextReady())
            {
                Logger.LogInfo(
                    "HorizonCore: native menu context is not ready; classic DLL startup continues and menu integration will retry asynchronously.");
            }
            if (_legacyLoaderInstance is not null)
                InvokeExplicitLegacyLoaderInitializer(_legacyLoaderType, _legacyLoaderInstance);
            if (_legacyLoaderHost is not null && !_legacyLoaderHost.activeSelf)
                _legacyLoaderHost.SetActive(true);

            // mainscript.Start may already have fired before this bootstrap coroutine
            // installed the Harmony patch, so perform one idempotent catch-up call.
            EnsureLegacyMenuIntegration("post-bootstrap");

            Logger.LogInfo("HorizonCore: classic Mods folder: " + LegacyModsRoot);

            var activeClassicDlls = Directory.Exists(LegacyModsRoot)
                ? Directory.EnumerateFiles(LegacyModsRoot, "*.dll", SearchOption.AllDirectories)
                    .Where(path => !Path.GetFileName(path).Equals("TLDLoader.dll", StringComparison.OrdinalIgnoreCase))
                    .ToArray()
                : Array.Empty<string>();

            var disabledClassicDlls = Directory.Exists(LegacyModsRoot)
                ? Directory.EnumerateFiles(LegacyModsRoot, "*.dll.disabled", SearchOption.AllDirectories).Count()
                : 0;

            Logger.LogInfo(
                "HorizonCore: classic Mods folder scan found " +
                activeClassicDlls.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " active DLL(s); disabled=" +
                disabledClassicDlls.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

            var legacyScanRoots = new[]
            {
                LegacyModsRoot,
                Path.Combine(GameRoot, "BepInEx", "plugins"),
                HorizonPluginsRoot
            };

            var discoveredDlls = legacyScanRoots
                .Where(Directory.Exists)
                .SelectMany(root => Directory.EnumerateFiles(root, "*.dll", SearchOption.AllDirectories))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(path => !Path.GetFileName(path).Equals("TLDLoader.dll", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            dlls = LegacyAssemblyDependencyOrder.Sort(
                discoveredDlls,
                message => Logger.LogInfo("HorizonCore: " + message));
        }
        catch (Exception ex)
        {
            _legacyRuntimeStatus = "Failed";
            WriteEngineStatus("TLDLoader", false, ex.ToString());
            Logger.LogError("HorizonCore legacy bootstrap failed: " + ex);
            yield break;
        }

        if (modType is null)
            yield break;

        var initialLegacyModCount = _legacyMods.Count;
        var initialLegacyErrorCount = _legacyModErrorKeys.Count;
        if (dlls.Length > 0)
            WriteEngineProgress("Завантаження модів", 0, dlls.Length, "Підготовка DLL...", 0, 0, false);

        for (var i = 0; i < dlls.Length; i++)
        {
            var dll = dlls[i];
            var currentName = Path.GetFileNameWithoutExtension(dll);
            WriteEngineProgress(
                "Завантаження модів",
                i,
                dlls.Length,
                currentName,
                _legacyMods.Count - initialLegacyModCount,
                _legacyModErrorKeys.Count - initialLegacyErrorCount,
                false);

            try
            {
                StartLegacyAssembly(dll, modType);
            }
            catch (Exception ex)
            {
                var real = Unwrap(ex);
                _legacyModErrorKeys.Add(currentName + "|AssemblyLoad");
                WriteEngineStatus(currentName, false, real.ToString());
                Logger.LogError("HorizonCore: classic mod " + Path.GetFileName(dll) + " failed: " + real);
            }

            WriteEngineProgress(
                "Завантаження модів",
                i + 1,
                dlls.Length,
                currentName,
                _legacyMods.Count - initialLegacyModCount,
                _legacyModErrorKeys.Count - initialLegacyErrorCount,
                false);

            // Return control to Unity so the overlay can repaint the same toast
            // before the next classic DLL begins initialization.
            yield return null;
        }

        if (dlls.Length > 0)
        {
            WriteEngineProgress(
                "Завантаження модів",
                dlls.Length,
                dlls.Length,
                "Завантаження завершено; ініціалізація сцени...",
                _legacyMods.Count - initialLegacyModCount,
                _legacyModErrorKeys.Count - initialLegacyErrorCount,
                false);
        }

        try
        {
            // The current scene may have loaded before the BepInEx post-chain
            // bootstrap finished. Dispatch its callbacks once to newly loaded mods.
            var currentScene = SceneManager.GetActiveScene();
            if (currentScene.IsValid() && currentScene.isLoaded)
                OnLegacySceneLoaded(currentScene, LoadSceneMode.Single);

            var classicRootCount = dlls.Count(path =>
                path.StartsWith(LegacyModsRoot, StringComparison.OrdinalIgnoreCase));
            Logger.LogInfo(
                "HorizonCore: classic Mods folder scan discovered " +
                classicRootCount.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " active DLL(s); successfully started " +
                _legacyMods.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " TLDLoader.Mod instance(s).");
            Logger.LogInfo(
                "HorizonCore: embedded TLDLoader runtime started " +
                _legacyMods.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                " classic mod instance(s).");

            _legacyRuntimeStatus = "Succeeded";
            WriteEngineStatus(
                "TLDLoader",
                true,
                "HorizonCore started " + _legacyMods.Count + " legacy TLDLoader.Mod instance(s).");
        }
        catch (Exception ex)
        {
            _legacyRuntimeStatus = "Failed";
            WriteEngineStatus("TLDLoader", false, ex.ToString());
            Logger.LogError("HorizonCore legacy finalization failed: " + ex);
        }
    }

    private static bool IsEmbeddedLegacyRuntimeClaimedByOverlay()
    {
        try
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(candidate =>
                {
                    try
                    {
                        return string.Equals(
                            candidate.GetName().Name,
                            "HorizonInGameMenu",
                            StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });

            var type = assembly?.GetType("HorizonInGameMenu.Plugin", false);
            var property = type?.GetProperty(
                "IsEmbeddedLegacyRuntimeClaimed",
                BindingFlags.Public | BindingFlags.Static);

            return property?.GetValue(null) is bool claimed && claimed;
        }
        catch
        {
            return false;
        }
    }

    private void PrepareLegacyLoader(Type loaderType, string modsRoot, object? loaderInstance = null)
    {
        var assetsRoot = Path.Combine(modsRoot, "Assets");
        var configRoot = Path.Combine(modsRoot, "Config");
        Directory.CreateDirectory(modsRoot);
        Directory.CreateDirectory(assetsRoot);
        Directory.CreateDirectory(configRoot);

        foreach (var memberName in new[]
        {
            "ModsFolder", "ModsDirectory", "ModFolder", "modsFolder", "modsDirectory"
        })
        {
            TrySetString(loaderType, null, memberName, modsRoot);
            if (loaderInstance is not null)
                TrySetString(loaderType, loaderInstance, memberName, modsRoot);
        }

        foreach (var memberName in new[] { "AssetsFolder", "AssetsDirectory", "assetsFolder", "assetsDirectory" })
        {
            TrySetString(loaderType, null, memberName, assetsRoot);
            if (loaderInstance is not null)
                TrySetString(loaderType, loaderInstance, memberName, assetsRoot);
        }

        foreach (var memberName in new[] { "ConfigFolder", "ConfigDirectory", "configFolder", "configDirectory" })
        {
            TrySetString(loaderType, null, memberName, configRoot);
            if (loaderInstance is not null)
                TrySetString(loaderType, loaderInstance, memberName, configRoot);
        }

        var settingsRoot = Path.Combine(configRoot, "Mod Settings");
        Directory.CreateDirectory(settingsRoot);
        foreach (var memberName in new[]
        {
            "SettingsFolder", "SettingsDirectory", "ModSettingsFolder",
            "settingsFolder", "settingsDirectory", "modSettingsFolder"
        })
        {
            TrySetString(loaderType, null, memberName, settingsRoot);
            if (loaderInstance is not null)
                TrySetString(loaderType, loaderInstance, memberName, settingsRoot);
        }

        foreach (var collectionName in new[] { "Mods", "LoadedMods" })
        {
            EnsureLegacyCollectionMember(loaderType, null, collectionName);
            if (loaderInstance is not null)
                EnsureLegacyCollectionMember(loaderType, loaderInstance, collectionName);
        }
        EnsureMember(loaderType, null, "Settings", modsRoot);
        EnsureMember(loaderType, null, "Config", configRoot);

        if (loaderInstance is not null)
        {
            EnsureMember(loaderType, loaderInstance, "Settings", modsRoot);
            EnsureMember(loaderType, loaderInstance, "Config", configRoot);
            TrySetMember(loaderType, null, "Instance", loaderInstance);
            TrySetMember(loaderType, loaderInstance, "Instance", loaderInstance);
        }

        // The inspected TLDLoader 2023 build uses the exact static field name
        // "guiskin" (lowercase), and the native InitMainMenu() reuses the
        // "modloaderinit" GameObject when it is already populated.
        if (loaderInstance is Component loaderComponent)
            TrySetMember(loaderType, null, "modloaderinit", loaderComponent.gameObject);

        var skin = ResolveLegacyGuiSkin();
        if (skin is not null)
        {
            foreach (var memberName in new[] { "guiskin", "Skin", "GUISkin", "GuiSkin", "skin", "guiSkin" })
            {
                var memberType = GetMemberType(loaderType, memberName);
                if (memberType is null || !memberType.IsAssignableFrom(skin.GetType()))
                    continue;

                if (GetMemberValue(loaderType, null, memberName) is null)
                    TrySetMember(loaderType, null, memberName, skin);
                if (loaderInstance is not null && GetMemberValue(loaderType, loaderInstance, memberName) is null)
                    TrySetMember(loaderType, loaderInstance, memberName, skin);
            }
        }

        InitializeLegacyLoaderStaticFields(loaderType, modsRoot, loaderInstance, skin);
        SetLegacyModLoaderBasePaths();
    }

    private object? CreateLegacyLoaderHost(Type loaderType, string modsRoot)
    {
        if (typeof(MonoBehaviour).IsAssignableFrom(loaderType))
        {
            var component = UnityEngine.Object.FindObjectOfType(loaderType);
            GameObject? createdHost = null;

            if (component is null)
            {
                createdHost = new GameObject("TLDLoaderHost")
                {
                    hideFlags = HideFlags.None
                };
                createdHost.SetActive(false);
                DontDestroyOnLoad(createdHost);
                component = createdHost.AddComponent(loaderType);
            }

            if (component is not null)
            {
                // On a new inactive host, fields are set before Awake/OnEnable.
                PrepareLegacyLoader(loaderType, modsRoot, component);
                if (component is Component loaderComponent)
                {
                    _legacyLoaderHost = loaderComponent.gameObject;
                    UnityEngine.Object.DontDestroyOnLoad(loaderComponent.gameObject);
                }
            }

            return component;
        }

        var instance = Activator.CreateInstance(loaderType);
        if (instance is null)
            return null;

        PrepareLegacyLoader(loaderType, modsRoot, instance);
        return instance;
    }

    private void InitializeLegacySubsystems(Assembly loaderAssembly)
    {
        var subsystemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ModSettings", "Keybind", "ModConsole", "LoadAssets", "SaveLoad", "ModUI", "SettingsUI"
        };

        _legacySubsystemHost = new GameObject("TLDLoaderSubsystemHost")
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        _legacySubsystemHost.SetActive(false);
        DontDestroyOnLoad(_legacySubsystemHost);

        var subsystemTypes = GetLoadableTypes(loaderAssembly)
            .Where(type => subsystemNames.Contains(type.Name))
            .ToArray();

        foreach (var type in subsystemTypes)
            InitializeLegacySubsystemType(type);

        _legacySubsystemHost.SetActive(true);

        Logger.LogInfo(
            "HorizonCore: initialized legacy TLDLoader subsystems: " +
            string.Join(", ", subsystemTypes.Select(type => type.FullName ?? type.Name)) + ".");
    }

    private void InitializeLegacySubsystemType(Type subsystemType)
    {
        object? instance = null;
        try
        {
            if (typeof(MonoBehaviour).IsAssignableFrom(subsystemType))
            {
                if (_legacySubsystemHost is null)
                    return;

                instance = _legacySubsystemHost.GetComponent(subsystemType);
                if (instance is null)
                    instance = _legacySubsystemHost.AddComponent(subsystemType);
            }
            else if (!subsystemType.IsAbstract &&
                     !subsystemType.IsInterface &&
                     subsystemType.GetConstructor(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                         null, Type.EmptyTypes, null) is not null)
            {
                instance = Activator.CreateInstance(subsystemType, true);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug(
                "HorizonCore: could not create TLDLoader subsystem " +
                subsystemType.FullName + ": " + Unwrap(ex).Message);
        }

        for (var current = subsystemType; current is not null; current = current.BaseType)
        {
            try { System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(current.TypeHandle); }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: TLDLoader static initializer failed for " +
                                current.FullName + ": " + Unwrap(ex).Message);
            }

            const BindingFlags flags = BindingFlags.Static | BindingFlags.Instance |
                                       BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.DeclaredOnly;

            foreach (var field in current.GetFields(flags))
            {
                try
                {
                    var target = field.IsStatic ? null : instance;
                    if (field.GetValue(target) is not null)
                        continue;

                    var normalized = NormalizeLegacyMemberName(field.Name);
                    object? value = CreateLegacyCollectionValue(field.FieldType);

                    if (value is null && normalized.Contains("skin") &&
                        _legacyGuiSkin is not null &&
                        field.FieldType.IsAssignableFrom(_legacyGuiSkin.GetType()))
                        value = _legacyGuiSkin;

                    if (value is null && field.FieldType == typeof(GameObject) &&
                        (normalized.Contains("host") || normalized.Contains("gameobject") ||
                         normalized.Contains("instance")))
                        value = _legacySubsystemHost;

                    if (value is null && typeof(Component).IsAssignableFrom(field.FieldType) &&
                        typeof(MonoBehaviour).IsAssignableFrom(field.FieldType) &&
                        (normalized.Contains("host") || normalized.Contains("instance")) &&
                        _legacySubsystemHost is not null)
                        value = _legacySubsystemHost.GetComponent(field.FieldType) ??
                                _legacySubsystemHost.AddComponent(field.FieldType);

                    if (value is null && typeof(ScriptableObject).IsAssignableFrom(field.FieldType))
                    {
                        try { value = ScriptableObject.CreateInstance(field.FieldType); }
                        catch { }
                    }

                    if (value is null && normalized.Contains("instance") &&
                        field.FieldType.IsAssignableFrom(subsystemType))
                        value = instance;

                    if (value is not null && field.FieldType.IsInstanceOfType(value))
                        field.SetValue(target, value);
                }
                catch (Exception ex)
                {
                    Logger.LogDebug(
                        "HorizonCore: TLDLoader subsystem field " +
                        subsystemType.Name + "." + field.Name + " initialization skipped: " +
                        Unwrap(ex).Message);
                }
            }

            foreach (var property in current.GetProperties(flags))
            {
                try
                {
                    var getter = property.GetGetMethod(true);
                    var setter = property.GetSetMethod(true);
                    if (getter is null || setter is null || getter.IsStatic != setter.IsStatic)
                        continue;

                    var target = getter.IsStatic ? null : instance;
                    if (getter.Invoke(target, null) is not null)
                        continue;

                    var normalized = NormalizeLegacyMemberName(property.Name);
                    object? value = CreateLegacyCollectionValue(property.PropertyType);
                    if (value is null && normalized.Contains("skin") &&
                        _legacyGuiSkin is not null &&
                        property.PropertyType.IsAssignableFrom(_legacyGuiSkin.GetType()))
                        value = _legacyGuiSkin;
                    if (value is null && property.PropertyType == typeof(GameObject) &&
                        (normalized.Contains("host") || normalized.Contains("gameobject")))
                        value = _legacySubsystemHost;

                    if (value is not null && property.PropertyType.IsInstanceOfType(value))
                        setter.Invoke(target, new[] { value });
                }
                catch (Exception ex)
                {
                    Logger.LogDebug(
                        "HorizonCore: TLDLoader subsystem property " +
                        subsystemType.Name + "." + property.Name + " initialization skipped: " +
                        Unwrap(ex).Message);
                }
            }
        }

        foreach (var name in new[] { "Init", "Initialize", "Setup" })
        {
            var methods = subsystemType.GetMethods(
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);
            foreach (var method in methods.Where(method =>
                         string.Equals(method.Name, name, StringComparison.Ordinal) &&
                         method.GetParameters().Length == 0 &&
                         method.ReturnType == typeof(void)))
            {
                if (!method.IsStatic && instance is null)
                    continue;

                try
                {
                    method.Invoke(method.IsStatic ? null : instance, null);
                }
                catch (Exception ex)
                {
                    Logger.LogWarning(
                        "HorizonCore: TLDLoader " + subsystemType.Name + "." + name +
                        "() failed: " + Unwrap(ex));
                }
            }
        }
    }

    private void PatchLegacyLoaderMethods(Assembly loaderAssembly)
    {
        var harmonyType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.Harmony", false))
            .FirstOrDefault(type => type is not null);
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);

        if (harmonyType is null || harmonyMethodType is null)
        {
            Logger.LogWarning("HorizonCore: HarmonyX is not loaded; recursive AssetBundle lookup remains active through the runtime fallback.");
            return;
        }

        try
        {
            _legacyHarmony = Activator.CreateInstance(
                harmonyType,
                "m11735394-beep.horizoncore.legacycompat");
            if (_legacyHarmony is null)
                return;

            var prefix = GetType().GetMethod(
                nameof(LoadBundlePrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var postfix = GetType().GetMethod(
                nameof(SaveLoadPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var configFolderPostfix = GetType().GetMethod(
                nameof(LegacyModConfigFolderPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (prefix is null || postfix is null || configFolderPostfix is null)
                return;

            var configFolderPatchCount = 0;
            foreach (var type in GetLoadableTypes(loaderAssembly)
                .Where(type =>
                    type.Name.Equals("ModLoader", StringComparison.OrdinalIgnoreCase) ||
                    (type.FullName ?? string.Empty).EndsWith(".ModLoader", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.ReturnType != typeof(string) ||
                        (method.Name != "GetModConfigFolder" &&
                         method.Name != "GetModSettingsFolder"))
                        continue;

                    ApplyLegacyHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        method,
                        null,
                        configFolderPostfix);
                    configFolderPatchCount++;

                    Logger.LogInfo(
                        "HorizonCore: Harmony config-folder postfix installed for " +
                        method.DeclaringType?.FullName + "." + method.Name +
                        "(" + string.Join(", ", method.GetParameters()
                            .Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name)) +
                        ") -> string.");
                }
            }

            Logger.LogInfo(
                "HorizonCore: TLDLoader GetModConfigFolder/GetModSettingsFolder overloads patched=" +
                configFolderPatchCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

            var loadAssetsTypes = GetLoadableTypes(loaderAssembly)
                .Where(type => type.Name.Equals("LoadAssets", StringComparison.OrdinalIgnoreCase) ||
                               (type.FullName ?? string.Empty).EndsWith(".LoadAssets", StringComparison.OrdinalIgnoreCase));
            foreach (var type in loadAssetsTypes)
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (!method.Name.Equals("LoadBundle", StringComparison.OrdinalIgnoreCase) ||
                        method.ReturnType != typeof(AssetBundle) ||
                        !method.GetParameters().Any(parameter => parameter.ParameterType == typeof(string)))
                        continue;

                    ApplyLegacyHarmonyPatch(harmonyType, harmonyMethodType, method, prefix, null);
                    Logger.LogInfo("HorizonCore: Harmony prefix installed for " + type.FullName + ".LoadBundle.");
                }
            }

            var saveLoadTypes = GetLoadableTypes(loaderAssembly)
                .Where(type => type.Name.Equals("SaveLoad", StringComparison.OrdinalIgnoreCase) ||
                               (type.FullName ?? string.Empty).EndsWith(".SaveLoad", StringComparison.OrdinalIgnoreCase));
            foreach (var type in saveLoadTypes)
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.IsAbstract || method.IsGenericMethodDefinition ||
                        method.IsSpecialName ||
                        method.Name.IndexOf("save", StringComparison.OrdinalIgnoreCase) < 0 ||
                        (method.ReturnType != typeof(void) && method.ReturnType != typeof(bool)))
                        continue;

                    ApplyLegacyHarmonyPatch(harmonyType, harmonyMethodType, method, null, postfix);
                }
            }

            InstallLegacyGameMenuHarmonyPatches(harmonyType, harmonyMethodType);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("HorizonCore: Harmony legacy patch setup failed: " + Unwrap(ex));
        }
    }

    private void InstallLegacyGameMenuHarmonyPatches(Type harmonyType, Type harmonyMethodType)
    {
        if (_legacyMenuHarmonyInstalled)
            return;

        try
        {
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly =>
                    string.Equals(
                        assembly.GetName().Name,
                        "Assembly-CSharp",
                        StringComparison.OrdinalIgnoreCase));

            if (gameAssembly is null)
            {
                Logger.LogDebug("HorizonCore: Assembly-CSharp is not loaded yet; legacy menu Harmony will retry from the pause hook.");
                return;
            }

            var mainType = gameAssembly.GetType("mainscript", false);
            var pauseType = gameAssembly.GetType("pausescript", false);
            var mainPostfix = GetType().GetMethod(
                nameof(LegacyMainScriptStartPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var pausePrefix = GetType().GetMethod(
                nameof(LegacyPauseScriptOnGuiPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var pausePostfix = GetType().GetMethod(
                nameof(LegacyPauseScriptOnGuiPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);

            if (mainType is not null && mainPostfix is not null)
            {
                var start = mainType.GetMethods(
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(method =>
                        string.Equals(method.Name, "Start", StringComparison.Ordinal) &&
                        method.GetParameters().Length == 0);

                if (start is not null)
                {
                    ApplyLegacyHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        start,
                        null,
                        mainPostfix);

                    Logger.LogInfo("HorizonCore: Harmony postfix installed for mainscript.Start -> TLDLoader menu bootstrap.");
                }
            }

            if (pauseType is not null)
            {
                var onGui = pauseType.GetMethods(
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(method =>
                        string.Equals(method.Name, "OnGUI", StringComparison.Ordinal) &&
                        method.GetParameters().Length == 0);

                if (onGui is not null)
                {
                    ApplyLegacyHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        onGui,
                        pausePrefix,
                        pausePostfix);

                    Logger.LogInfo("HorizonCore: Harmony bridge installed for pausescript.OnGUI -> native TLDLoader ModUI.");
                }

                // Different 2023 builds initialize their pause object in Start or Awake.
                foreach (var lifecycleName in new[] { "Start", "Awake" })
                {
                    var lifecycle = pauseType.GetMethods(
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(method =>
                            string.Equals(method.Name, lifecycleName, StringComparison.Ordinal) &&
                            method.GetParameters().Length == 0);

                    if (lifecycle is null)
                        continue;

                    ApplyLegacyHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        lifecycle,
                        null,
                        mainPostfix);

                    Logger.LogInfo(
                        "HorizonCore: Harmony postfix installed for pausescript." +
                        lifecycleName + " -> TLDLoader menu bootstrap.");
                }
            }

            _legacyMenuHarmonyInstalled = mainType is not null || pauseType is not null;
            if (!_legacyMenuHarmonyInstalled)
                Logger.LogWarning("HorizonCore: mainscript/pausescript were not found; native TLDLoader menu bridge will retry on OnGUI.");
        }
        catch (Exception ex)
        {
            Logger.LogWarning("HorizonCore: TLDLoader game-menu Harmony setup failed: " + Unwrap(ex));
        }
    }

    private static void LegacyMainScriptStartPostfix() =>
        _activeRuntime?.EnsureLegacyMenuIntegration("mainscript.Start");

    private static void LegacyPauseScriptOnGuiPrefix() =>
        _activeRuntime?.EnsureLegacyMenuIntegration("pausescript.OnGUI");

    private static void LegacyPauseScriptOnGuiPostfix()
    {
        var runtime = _activeRuntime;
        if (runtime is null)
            return;

        runtime.EnsureLegacyMenuIntegration("pausescript.OnGUI");
        runtime.DispatchLegacyModUiOnGui();
    }

    private void EnsureLegacyMenuIntegration(string source)
    {
        if (_legacyLoaderType is null)
            return;

        try
        {
            PrepareLegacyLoader(_legacyLoaderType, LegacyModsRoot, _legacyLoaderInstance);

            if (!_legacyMenuInitialized)
            {
                var allSucceeded = true;

                // The normal bootstrap invokes TLDLoader.ModLoader.Init/Initialize.
                // The Harmony path only calls it when that initializer was not seen,
                // so we never double-initialize the native loader.
                if (!_legacyLoaderInitializerInvoked)
                {
                    allSucceeded &= InvokeLegacyNoArgMethods(
                        _legacyLoaderType,
                        _legacyLoaderInstance,
                        new[] { "Init", "Initialize", "Setup" },
                        "ModLoader");
                }

                // TLDLoader 2023 exposes its pause/menu layer as ModUI in some
                // releases. Initialize it after Settings/Keybind hosts are ready.
                var modUiType = GetLoadableTypesFromLegacyLoader()
                    .FirstOrDefault(type =>
                        string.Equals(type.Name, "ModUI", StringComparison.OrdinalIgnoreCase) ||
                        (type.FullName ?? string.Empty).EndsWith(".ModUI", StringComparison.OrdinalIgnoreCase));

                if (modUiType is not null)
                {
                    var modUiInstance = ResolveLegacySubsystemInstance(modUiType);
                    allSucceeded &= InvokeLegacyNoArgMethods(
                        modUiType,
                        modUiInstance,
                        new[] { "Init", "Initialize", "Setup" },
                        "ModUI");
                }

                if (allSucceeded)
                {
                    _legacyMenuInitialized = true;
                    Logger.LogInfo(
                        "HorizonCore: native TLDLoader menu/keybind bridge initialized from " +
                        source + ".");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: native TLDLoader menu bootstrap from " +
                source + " failed: " + Unwrap(ex));
        }
    }

    private IEnumerable<Type> GetLoadableTypesFromLegacyLoader()
    {
        var assembly = _legacyLoaderType?.Assembly;
        return assembly is null
            ? Enumerable.Empty<Type>()
            : GetLoadableTypes(assembly);
    }

    private object? ResolveLegacySubsystemInstance(Type subsystemType)
    {
        if (typeof(MonoBehaviour).IsAssignableFrom(subsystemType))
        {
            try
            {
                if (_legacySubsystemHost is null)
                    return null;

                var component = _legacySubsystemHost.GetComponent(subsystemType);
                if (component is null)
                    component = _legacySubsystemHost.AddComponent(subsystemType);
                return component;
            }
            catch
            {
                return null;
            }
        }

        foreach (var memberName in new[] { "Instance", "instance", "Current", "current" })
        {
            var value = GetMemberValue(subsystemType, null, memberName);
            if (value is not null)
                return value;
        }

        try
        {
            if (!subsystemType.IsAbstract &&
                !subsystemType.IsInterface &&
                subsystemType.GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    null,
                    Type.EmptyTypes,
                    null) is not null)
            {
                var instance = Activator.CreateInstance(subsystemType, true);
                if (instance is not null)
                    TrySetMember(subsystemType, null, "Instance", instance);
                return instance;
            }
        }
        catch
        {
        }

        return null;
    }

    private static bool InvokeLegacyNoArgMethods(
        Type type,
        object? instance,
        IEnumerable<string> methodNames,
        string subsystemName)
    {
        var names = methodNames.ToArray();
        var succeeded = true;
        var methods = type.GetMethods(
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic)
            .Where(method =>
                method.ReturnType == typeof(void) &&
                method.GetParameters().Length == 0 &&
                names.Any(name => string.Equals(name, method.Name, StringComparison.Ordinal)))
            .OrderBy(method => Array.IndexOf(names, method.Name))
            .ToArray();

        foreach (var method in methods)
        {
            if (!method.IsStatic && instance is null)
            {
                succeeded = false;
                _activeRuntime?.Logger.LogWarning(
                    "HorizonCore: TLDLoader " + subsystemName + "." +
                    method.Name + "() needs an instance, but none is available.");
                continue;
            }

            try
            {
                method.Invoke(method.IsStatic ? null : instance, null);
            }
            catch (Exception ex)
            {
                succeeded = false;
                _activeRuntime?.Logger.LogWarning(
                    "HorizonCore: TLDLoader " + subsystemName + "." +
                    method.Name + "() failed: " + Unwrap(ex));
            }
        }

        return succeeded;
    }

    private void DispatchLegacyModUiOnGui()
    {
        if (_legacyPauseUiFrame == Time.frameCount || _legacyModUiPaused)
            return;

        _legacyPauseUiFrame = Time.frameCount;
        var loaderAssembly = _legacyLoaderType?.Assembly;
        if (loaderAssembly is null)
            return;

        if (_legacyModUiAssembly != loaderAssembly)
        {
            _legacyModUiAssembly = loaderAssembly;
            _legacyModUiActions = Array.Empty<Action>();
            _nextLegacyModUiResolveAt = 0f;
        }

        if (_legacyModUiActions.Length == 0)
            ResolveLegacyModUiActions();
        if (_legacyModUiActions.Length == 0)
            return;

        var callbackFailed = false;
        foreach (var action in _legacyModUiActions)
        {
            try
            {
                _legacyExplicitCallbackDepth++;
                action();
            }
            catch (Exception ex)
            {
                callbackFailed = true;
                _legacyModUiFailureStreak++;
                if (!_legacyModUiFailureLogged)
                {
                    _legacyModUiFailureLogged = true;
                    Logger.LogWarning("HorizonCore: cached TLDLoader ModUI callback failed: " + Unwrap(ex));
                }
                if (_legacyModUiFailureStreak > 10)
                {
                    _legacyModUiPaused = true;
                    Logger.LogWarning("HorizonCore: TLDLoader ModUI callbacks paused after more than 10 consecutive failures.");
                }
                break;
            }
            finally
            {
                _legacyExplicitCallbackDepth = Math.Max(0, _legacyExplicitCallbackDepth - 1);
            }
        }

        // A single successful delegate must not mask another delegate that
        // repeatedly fails later in the same IMGUI pass.
        if (!callbackFailed)
        {
            _legacyModUiFailureStreak = 0;
            _legacyModUiFailureLogged = false;
        }
    }

    private void ResolveLegacyModUiActions()
    {
        if (Time.unscaledTime < _nextLegacyModUiResolveAt || _legacyLoaderType is null)
            return;

        _nextLegacyModUiResolveAt = Time.unscaledTime + 2f;
        try
        {
            var modUiType = GetLoadableTypesFromLegacyLoader()
                .FirstOrDefault(type =>
                    string.Equals(type.Name, "ModUI", StringComparison.OrdinalIgnoreCase) ||
                    (type.FullName ?? string.Empty).EndsWith(".ModUI", StringComparison.OrdinalIgnoreCase));
            if (modUiType is null)
                return;

            var instance = ResolveLegacySubsystemInstance(modUiType);
            var actions = new List<Action>();
            foreach (var method in modUiType.GetMethods(
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (method.ReturnType != typeof(void) || method.GetParameters().Length != 0 ||
                    !(method.Name == "OnGUI" || method.Name == "Draw" || method.Name == "Show" ||
                      method.Name == "Menu" || method.Name == "Render"))
                    continue;
                if (!method.IsStatic && instance is null)
                    continue;

                try
                {
                    var action = (method.IsStatic
                        ? method.CreateDelegate(typeof(Action))
                        : method.CreateDelegate(typeof(Action), instance)) as Action;
                    if (action is not null)
                        actions.Add(action);
                }
                catch (Exception ex)
                {
                    Logger.LogDebug("HorizonCore: could not cache ModUI." + method.Name + ": " + Unwrap(ex).Message);
                }
            }

            if (actions.Count > 0)
                _legacyModUiActions = actions.ToArray();
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: TLDLoader ModUI reflection cache failed: " + Unwrap(ex).Message);
        }
    }

    private void ApplyLegacyHarmonyPatch(
        Type harmonyType,
        Type harmonyMethodType,
        MethodBase original,
        MethodInfo? prefix,
        MethodInfo? postfix,
        MethodInfo? finalizer = null)
    {
        try
        {
            var patch = harmonyType.GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(method =>
                {
                    if (method.Name != "Patch")
                        return false;
                    var parameters = method.GetParameters();
                    if (parameters.Length < 3 ||
                        !typeof(MethodBase).IsAssignableFrom(parameters[0].ParameterType) ||
                        parameters[1].ParameterType != harmonyMethodType ||
                        parameters[2].ParameterType != harmonyMethodType)
                        return false;
                    return finalizer is null ||
                           (parameters.Length >= 5 && parameters[4].ParameterType == harmonyMethodType);
                });
            if (patch is null || _legacyHarmony is null)
                return;

            object? CreateHarmonyMethod(MethodInfo? method) =>
                method is null ? null : Activator.CreateInstance(harmonyMethodType, method);

            var args = new object?[patch.GetParameters().Length];
            args[0] = original;
            args[1] = CreateHarmonyMethod(prefix);
            args[2] = CreateHarmonyMethod(postfix);
            if (args.Length >= 5)
                args[4] = CreateHarmonyMethod(finalizer);
            patch.Invoke(_legacyHarmony, args);
        }
        catch (Exception ex)
        {
            Logger.LogDebug(
                "HorizonCore: Harmony patch skipped for " +
                original.DeclaringType?.FullName + "." + original.Name + ": " + Unwrap(ex).Message);
        }
    }

    private static bool MultiToolOnLoadPrefix(object __instance)
    {
        try
        {
            var runtime = _activeRuntime;
            var assembly = __instance?.GetType().Assembly;
            return runtime is null || assembly is null ||
                   runtime.EnsureMultiToolBootstrapped(assembly, __instance);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool OnLoad prerequisite prefix failed: " + Unwrap(ex).Message);
            return true;
        }
    }

    private static readonly string[] MultiToolCacheCollectionNames =
    {
        "items",
        "vehicles",
        "POIs"
    };



    private static bool HasDestroyedMultiToolUnityReference(object value)
    {
        if (value is null)
            return false;

        var type = value.GetType();
        for (var current = type; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly))
            {
                object? nested;
                try
                {
                    nested = field.GetValue(value);
                }
                catch
                {
                    // An unreadable member makes this cache entry unsafe to pass to third-party UI code.
                    return true;
                }

                if (ReferenceEquals(nested, null))
                    continue;

                if (nested is UnityEngine.Object nestedUnityObject)
                {
                    // Unity's overloaded == detects destroyed objects with non-null managed wrappers.
                    if (nestedUnityObject == null)
                        return true;

                    continue;
                }

                if (typeof(UnityEngine.Object).IsAssignableFrom(field.FieldType))
                    return true;
            }

            foreach (var property in current.GetProperties(
                BindingFlags.Instance |
                BindingFlags.Public |
                BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly))
            {
                if (property.GetIndexParameters().Length != 0 ||
                    !property.CanRead ||
                    !typeof(UnityEngine.Object).IsAssignableFrom(property.PropertyType))
                {
                    continue;
                }

                object? nested;
                try
                {
                    nested = property.GetValue(value, null);
                }
                catch
                {
                    return true;
                }

                // A genuinely null reference is not a destroyed Unity object.
                if (ReferenceEquals(nested, null))
                    continue;

                if (nested is not UnityEngine.Object unityObject || unityObject == null)
                    return true;
            }
        }

        return false;
    }

    private static bool IsMultiToolCacheEntryAlive(object? entry)
    {
        if (entry is null)
            return false;

        if (entry is UnityEngine.Object unityObject)
            return unityObject != null;

        // Inspect Unity references before Item.name, which can dereference a destroyed prefab/GameObject.
        if (HasDestroyedMultiToolUnityReference(entry))
            return false;

        var type = entry.GetType();
        try
        {
            if (FindMember(type, "name") is not null)
                _ = GetMemberValue(type, entry, "name");
        }
        catch
        {
            return false;
        }

        return true;
    }

    private static object? CreateMultiToolCollectionReplacement(
        Type memberType,
        IReadOnlyList<object?> liveEntries)
    {
        try
        {
            if (memberType.IsArray)
            {
                var elementType = memberType.GetElementType();
                if (elementType is null)
                    return null;

                var array = Array.CreateInstance(elementType, liveEntries.Count);
                for (var index = 0; index < liveEntries.Count; index++)
                    array.SetValue(liveEntries[index], index);

                return array;
            }

            var replacement = CreateLegacyCollectionValue(memberType);
            if (replacement is null)
                return null;

            if (replacement is IList list)
            {
                foreach (var entry in liveEntries)
                    list.Add(entry);

                return replacement;
            }

            var add = replacement.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                {
                    if (!string.Equals(method.Name, "Add", StringComparison.Ordinal) ||
                        method.GetParameters().Length != 1)
                        return false;

                    if (liveEntries.Count == 0)
                        return true;

                    var parameterType = method.GetParameters()[0].ParameterType;
                    return liveEntries.All(entry =>
                        entry is null || parameterType.IsInstanceOfType(entry));
                });

            if (add is null)
                return null;

            foreach (var entry in liveEntries)
                add.Invoke(replacement, new[] { entry });

            return replacement;
        }
        catch
        {
            return null;
        }
    }

    private static int PruneMultiToolCacheCollection(
        object renderer,
        string collectionName)
    {
        object? collection;
        try
        {
            collection = GetMemberValue(renderer.GetType(), renderer, collectionName);
        }
        catch
        {
            return 0;
        }

        if (collection is not IEnumerable enumerable || collection is string)
            return 0;

        var liveEntries = new List<object?>();
        var removed = 0;
        try
        {
            foreach (var entry in enumerable)
            {
                if (IsMultiToolCacheEntryAlive(entry))
                    liveEntries.Add(entry);
                else
                    removed++;
            }
        }
        catch
        {
            return 0;
        }

        if (removed == 0)
            return 0;

        if (collection is IList list && !list.IsReadOnly && !list.IsFixedSize)
        {
            try
            {
                list.Clear();
                foreach (var entry in liveEntries)
                    list.Add(entry);

                return removed;
            }
            catch
            {
            }
        }

        var replacement = CreateMultiToolCollectionReplacement(
            GetMemberType(renderer.GetType(), collectionName) ?? collection.GetType(),
            liveEntries);
        if (replacement is not null && TrySetMember(
                renderer.GetType(),
                renderer,
                collectionName,
                replacement))
        {
            return removed;
        }

        try
        {
            var clear = collection.GetType().GetMethod(
                "Clear",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                types: Type.EmptyTypes,
                modifiers: null);
            var add = collection.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    string.Equals(method.Name, "Add", StringComparison.Ordinal) &&
                    method.GetParameters().Length == 1);

            if (clear is not null && add is not null)
            {
                clear.Invoke(collection, null);
                foreach (var entry in liveEntries)
                    add.Invoke(collection, new[] { entry });

                return removed;
            }
        }
        catch
        {
        }

        return 0;
    }

    private static void SanitizeMultiToolGuiRendererCaches(object? renderer)
    {
        if (renderer is null)
            return;

        foreach (var collectionName in MultiToolCacheCollectionNames)
        {
            var removed = PruneMultiToolCacheCollection(renderer, collectionName);
            if (removed > 0)
            {
                _activeRuntime?.Logger.LogDebug(
                    "HorizonCore: pruned " + removed +
                    " destroyed M-ultiTool " + collectionName + " cache entries.");
            }
        }
    }

    private static void RestoreMultiToolToggleState(object? instance)
    {
        if (instance is null)
            return;

        try
        {
            if (instance is Behaviour behaviour)
                behaviour.enabled = true;
        }
        catch
        {
        }

        try
        {
            TrySetMember(instance.GetType(), instance, "enabled", true);
        }
        catch
        {
        }

        foreach (var memberName in new[] { "menuKeyConsumed", "_menuKeyConsumed", "MenuKeyConsumed" })
        {
            try
            {
                TrySetMember(instance.GetType(), instance, memberName, false);
            }
            catch
            {
            }
        }
    }

    private static bool MultiToolGuiRendererUpdatePrefix(object __instance)
    {
        try
        {
            var runtime = _activeRuntime;
            var assembly = __instance?.GetType().Assembly;
            if (runtime is not null && assembly is not null)
                runtime.EnsureMultiToolBootstrapped(assembly, null);

            SanitizeMultiToolGuiRendererCaches(__instance);
            RestoreMultiToolToggleState(__instance);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool GUIRenderer.Update() cache safety prefix failed: " +
                Unwrap(ex).Message);
        }

        return true;
    }

    private static bool MultiToolToggleMenuPrefix(object __instance)
    {
        try
        {
            var runtime = _activeRuntime;
            var assembly = __instance?.GetType().Assembly;
            if (runtime is not null && assembly is not null)
                runtime.EnsureMultiToolBootstrapped(assembly, null);

            SanitizeMultiToolGuiRendererCaches(__instance);
            RestoreMultiToolToggleState(__instance);

            var mainType = FindLoadedLegacyType("mainscript");
            var mainField = mainType?.GetField(
                "M",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var main = mainField?.GetValue(null);
            if (main is null)
                return false;

            var menu = mainType is null ? null : GetMemberValue(mainType, main, "menu");
            if (menu is null)
                return false;

            return GetMemberValue(menu.GetType(), menu, "gameObject") is UnityEngine.GameObject gameObject &&
                   gameObject != null;
        }
        catch (Exception ex)
        {
            RestoreMultiToolToggleState(__instance);
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool ToggleMenu prerequisite check failed: " +
                Unwrap(ex).Message);
            return false;
        }
    }

    private static object? GetMultiToolRendererFromTab(object? tab)
    {
        if (tab is null)
            return null;

        try
        {
            var multiToolType = tab.GetType().Assembly.GetType("MultiTool.MultiTool", false);
            return multiToolType is null
                ? null
                : GetMemberValue(multiToolType, null, "Renderer");
        }
        catch
        {
            return null;
        }
    }

    private static bool MultiToolTabUpdatePrefix(object __instance)
    {
        try
        {
            var renderer = GetMultiToolRendererFromTab(__instance);
            SanitizeMultiToolGuiRendererCaches(renderer);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool tab Update() safety prefix failed: " +
                Unwrap(ex).Message);
        }

        return true;
    }

    private static Exception? MultiToolTabUpdateFinalizer(
        Exception? __exception,
        object __instance)
    {
        if (__exception is not NullReferenceException)
            return __exception;

        var tabName = __instance?.GetType().FullName ?? "unknown tab";
        LogMultiToolHarmonyErrorOnce("Tabs.Update." + tabName, __exception);

        try
        {
            var renderer = GetMultiToolRendererFromTab(__instance);
            SanitizeMultiToolGuiRendererCaches(renderer);
            RestoreMultiToolToggleState(renderer);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool tab Update() recovery failed: " +
                Unwrap(ex).Message);
        }

        // A damaged tab must not abort GUIRenderer.Update() before the M key is processed.
        return null;
    }

    private static Exception? MultiToolGuiRendererUpdateFinalizer(
        Exception? __exception,
        object __instance)
    {
        try
        {
            SanitizeMultiToolGuiRendererCaches(__instance);
            RestoreMultiToolToggleState(__instance);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool GUIRenderer.Update() finalizer recovery failed: " +
                Unwrap(ex).Message);
        }

        if (__exception is not null)
            LogMultiToolHarmonyErrorOnce(
                "GUIRenderer.Update.Exception",
                __exception);

        return null;
    }

    private static Exception? MultiToolToggleMenuFinalizer(
        Exception? __exception,
        object __instance)
    {
        try
        {
            SanitizeMultiToolGuiRendererCaches(__instance);
            RestoreMultiToolToggleState(__instance);
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: M-ultiTool ToggleMenu finalizer recovery failed: " +
                Unwrap(ex).Message);
        }

        if (__exception is not null)
            LogMultiToolHarmonyErrorOnce(
                "GUIRenderer.ToggleMenu.Exception",
                __exception);

        // Do not let a nested TabController.Update()/ItemsTab.Update() exception
        // leave the renderer disabled or consume the keyboard toggle forever.
        return null;
    }


    private static void LogMultiToolHarmonyErrorOnce(string key, Exception exception)
    {
        var runtime = _activeRuntime;
        if (runtime is null || !runtime._multiToolHarmonyErrorKeys.Add(key))
            return;

        runtime.Logger.LogWarning(
            "HorizonCore: swallowed one M-ultiTool Harmony " + key +
            " to keep the legacy callback alive: " + Unwrap(exception));
    }

    private void PatchMultiToolRuntimeMethods(Assembly multiToolAssembly, string dllPath)
    {
        if (_multiToolUiHarmonyInstalled || _legacyHarmony is null)
            return;

        var harmonyType = _legacyHarmony.GetType();
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);
        if (harmonyMethodType is null)
        {
            Logger.LogWarning("HorizonCore: HarmonyMethod is unavailable; M-ultiTool UI safety patches were not installed.");
            return;
        }

        var guiRendererType = multiToolAssembly.GetType("MultiTool.Modules.GUIRenderer", false);
        var multiToolType = multiToolAssembly.GetType("MultiTool.MultiTool", false);
        var updatePrefix = GetType().GetMethod(nameof(MultiToolGuiRendererUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var updateFinalizer = GetType().GetMethod(nameof(MultiToolGuiRendererUpdateFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
        var togglePrefix = GetType().GetMethod(nameof(MultiToolToggleMenuPrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var toggleFinalizer = GetType().GetMethod(nameof(MultiToolToggleMenuFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
        var onLoadPrefix = GetType().GetMethod(nameof(MultiToolOnLoadPrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var tabUpdatePrefix = GetType().GetMethod(nameof(MultiToolTabUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var tabUpdateFinalizer = GetType().GetMethod(nameof(MultiToolTabUpdateFinalizer), BindingFlags.Static | BindingFlags.NonPublic);

        if (guiRendererType is null || multiToolType is null ||
            updatePrefix is null || updateFinalizer is null ||
            togglePrefix is null || toggleFinalizer is null || onLoadPrefix is null ||
            tabUpdatePrefix is null || tabUpdateFinalizer is null)
        {
            Logger.LogWarning("HorizonCore: M-ultiTool UI Harmony prerequisites are incomplete.");
            return;
        }

        var patched = 0;
        var update = guiRendererType.GetMethod("Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (update is not null && update.ReturnType == typeof(void) && update.GetParameters().Length == 0)
        {
            ApplyLegacyHarmonyPatch(harmonyType, harmonyMethodType, update, updatePrefix, null, updateFinalizer);
            patched++;
        }

        var toggle = guiRendererType.GetMethod("ToggleMenu", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (toggle is not null && toggle.ReturnType == typeof(void) && toggle.GetParameters().Length == 1)
        {
            ApplyLegacyHarmonyPatch(harmonyType, harmonyMethodType, toggle, togglePrefix, null, toggleFinalizer);
            patched++;
        }

        var onLoad = multiToolType.GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (onLoad is not null && onLoad.ReturnType == typeof(void) && onLoad.GetParameters().Length == 0)
        {
            ApplyLegacyHarmonyPatch(harmonyType, harmonyMethodType, onLoad, onLoadPrefix, null);
            patched++;
        }

        var patchedTabUpdates = new List<string>();
        foreach (var tabName in new[] { "ItemsTab", "VehiclesTab", "POIsTab" })
        {
            var tabType = multiToolAssembly.GetType("MultiTool.Tabs." + tabName, false);
            var tabUpdate = tabType?
                .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    string.Equals(method.Name, "Update", StringComparison.Ordinal) &&
                    method.ReturnType == typeof(void) &&
                    method.GetParameters().Length == 0);

            if (tabUpdate is null)
                continue;

            ApplyLegacyHarmonyPatch(
                harmonyType,
                harmonyMethodType,
                tabUpdate,
                tabUpdatePrefix,
                null,
                tabUpdateFinalizer);
            patchedTabUpdates.Add(tabName + ".Update");
            patched++;
        }

        if (patched > 0)
        {
            _multiToolUiHarmonyInstalled = true;
            Logger.LogInfo(
                "HorizonCore: M-ultiTool UI Harmony patches installed: GUIRenderer.Update Prefix/Finalizer, " +
                "ToggleMenu Prefix/Finalizer, MultiTool.OnLoad Prefix, " +
                string.Join(", ", patchedTabUpdates) + "; DLL=" + dllPath + ".");
        }
    }

    private static bool LoadBundlePrefix(object[] __args, ref AssetBundle __result)
    {
        try
        {
            var runtime = _activeRuntime;
            if (runtime is null)
                return true;

            var bundleName = __args.OfType<string>().FirstOrDefault();
            if (string.IsNullOrWhiteSpace(bundleName))
                return true;

            var mod = __args.FirstOrDefault(argument =>
                argument is not null && IsLegacyModType(argument.GetType()));
            var modId = mod is null
                ? string.Empty
                : GetMemberValue(mod.GetType(), mod, "ID")?.ToString() ?? string.Empty;

            var path = runtime.FindLegacyBundlePath(modId, bundleName);
            if (string.IsNullOrWhiteSpace(path))
                return true;

            var bundle = AssetBundle.LoadFromFile(path);
            if (bundle is null)
            {
                runtime.Logger.LogWarning("HorizonCore: located legacy bundle but Unity could not load it: " + path);
                return true;
            }

            __result = bundle;
            runtime.Logger.LogInfo(
                "HorizonCore: resolved TLDLoader.LoadAssets.LoadBundle('" +
                bundleName + "') to " + path);
            return false;
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogDebug(
                "HorizonCore: LoadBundle fallback failed: " + Unwrap(ex).Message);
            return true;
        }
    }

    private string? FindLegacyBundlePath(string modId, string bundleName)
    {
        var cacheKey = (modId ?? string.Empty) + "|" + bundleName;
        lock (_legacyBundleCacheLock)
        {
            if (_legacyBundlePathCache.TryGetValue(cacheKey, out var cached) && File.Exists(cached))
                return cached;
        }

        var roots = new[]
        {
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Core"),
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Settings"),
            Path.Combine(LegacyModsRoot, "Assets", SanitizeName(string.IsNullOrWhiteSpace(modId) ? "UnknownMod" : (modId ?? "UnknownMod"))),
            Path.Combine(LegacyModsRoot, "Assets"),
            LegacyModsRoot,
            Path.Combine(GameRoot, "BepInEx", "plugins")
        };

        var normalizedName = bundleName.Trim().Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        var fileName = Path.GetFileName(normalizedName);
        var candidates = new List<string>();
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            candidates.Add(Path.Combine(root, normalizedName));
            candidates.Add(Path.Combine(root, fileName));
            if (string.IsNullOrEmpty(Path.GetExtension(fileName)))
            {
                candidates.Add(Path.Combine(root, fileName + ".unity3d"));
                candidates.Add(Path.Combine(root, fileName + ".bundle"));
                candidates.Add(Path.Combine(root, fileName + ".assetbundle"));
            }
        }

        foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(candidate))
                continue;

            lock (_legacyBundleCacheLock)
                _legacyBundlePathCache[cacheKey] = candidate;
            return candidate;
        }

        var namesToMatch = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            fileName,
            Path.GetFileNameWithoutExtension(fileName)
        };
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileName(file);
                    if (!namesToMatch.Contains(name) &&
                        !namesToMatch.Contains(Path.GetFileNameWithoutExtension(name)))
                        continue;

                    lock (_legacyBundleCacheLock)
                        _legacyBundlePathCache[cacheKey] = file;
                    return file;
                }
            }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: bundle scan skipped " + root + ": " + ex.Message);
            }
        }

        return null;
    }

    private static void SaveLoadPostfix() => _activeRuntime?.DispatchLegacySaveCallbacks();

    private void DispatchLegacySaveCallbacks()
    {
        if (_lastLegacySaveFrame == Time.frameCount)
            return;
        _lastLegacySaveFrame = Time.frameCount;

        for (var i = 0; i < _legacyMods.Count; i++)
        {
            var mod = _legacyMods[i];
            if (IsLegacyModReadyForRuntimeCallbacks(mod))
                InvokeLegacyActions(mod.OnSaveActions, mod, "OnSave");
        }
    }

    private static bool HasUsableLegacyGuiSkin(GUISkin? skin)
    {
        try
        {
            return skin != null &&
                   skin.verticalScrollbar != null &&
                   skin.verticalScrollbarThumb != null;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsLegacyModType(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            if (current.FullName == "TLDLoader.Mod")
                return true;
        return false;
    }

    private static string NormalizeLegacyMemberName(string name) =>
        new string((name ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray());

    private void InvokeExplicitLegacyLoaderInitializer(Type loaderType, object instance)
    {
        // TLDLoader 2023.05.02d does not expose ModLoader.Init()/Initialize().
        // Its real native entry point is the static InitMainMenu(), which creates
        ///reuses modloaderinit, assigns Instance, and synchronously runs Bootstrap().
        var nativeMethods = new[] { "InitMainMenu", "Bootstrap" };
        foreach (var name in nativeMethods)
        {
            var method = loaderType.GetMethods(
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, name, StringComparison.Ordinal) &&
                    candidate.GetParameters().Length == 0 &&
                    candidate.ReturnType == typeof(void));

            if (method is null)
                continue;

            try
            {
                // The native InitMainMenu() expects the real ModLoader.Instance
                // to be ready. For the 2023 DLL it also reuses modloaderinit when
                // that static GameObject field already points at our TLDLoaderHost.
                if (method.IsStatic)
                {
                    method.Invoke(null, null);
                }
                else if (instance is not null)
                {
                    method.Invoke(instance, null);
                }
                else
                {
                    continue;
                }

                _legacyLoaderInitializerInvoked = true;
                SyncLegacyLoaderInstance(loaderType, instance);
                PrepareLegacyLoader(loaderType, LegacyModsRoot, _legacyLoaderInstance);
                Logger.LogInfo(
                    "HorizonCore: called native TLDLoader.ModLoader." +
                    name + "() and synchronized native loader state.");
                return;
            }
            catch (Exception ex)
            {
                Logger.LogWarning(
                    "HorizonCore: TLDLoader.ModLoader." +
                    name + "() failed: " + Unwrap(ex));
                if (string.Equals(name, "InitMainMenu", StringComparison.Ordinal))
                    continue;
                return;
            }
        }

        // Compatibility fallback for another TLDLoader release which really
        // exposes Init()/Initialize()/Setup() instead of InitMainMenu().
        foreach (var name in new[] { "Init", "Initialize", "Setup" })
        {
            var method = FindLegacyMethods(loaderType, name, Type.EmptyTypes).FirstOrDefault();
            if (method is null)
                continue;

            try
            {
                method.Invoke(method.IsStatic ? null : instance, null);
                _legacyLoaderInitializerInvoked = true;
                SyncLegacyLoaderInstance(loaderType, instance);
                Logger.LogInfo("HorizonCore: called TLDLoader." + name + "().");
            }
            catch (Exception ex)
            {
                Logger.LogWarning("HorizonCore: TLDLoader." + name + "() failed: " + Unwrap(ex));
            }
            return;
        }
    }

    private void SyncLegacyLoaderInstance(Type loaderType, object? fallbackInstance)
    {
        try
        {
            var current = GetMemberValue(loaderType, null, "Instance");
            if (current is UnityEngine.Object unityObject && unityObject == null)
                current = null;

            if (current is not null)
                _legacyLoaderInstance = current;
            else if (_legacyLoaderInstance is null)
                _legacyLoaderInstance = fallbackInstance;

            if (_legacyLoaderInstance is Component component)
            {
                _legacyLoaderHost = component.gameObject;
                UnityEngine.Object.DontDestroyOnLoad(component.gameObject);
            }
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: could not synchronize TLDLoader.Instance after native initialization: " + ex.Message);
        }
    }

    private void EnsureLegacyLoaderGuiSkin()
    {
        if (_legacyGuiSkin is not null && HasUsableLegacyGuiSkin(_legacyGuiSkin))
            return;
        if (Time.unscaledTime < _nextLegacyGuiSkinRetryAt)
            return;
        _nextLegacyGuiSkinRetryAt = Time.unscaledTime + 1.5f;

        var loaderType = _legacyLoaderType;
        if (loaderType is null)
            return;

        var skin = GetMemberValue(loaderType, null, "guiskin");
        if (skin is not GUISkin)
            skin = GetMemberValue(loaderType, null, "GUISkin");

        if (skin is not GUISkin)
            skin = ResolveLegacyGuiSkin();

        if (skin is not GUISkin)
        {
            try { skin = GUI.skin; }
            catch
            {
                skin = null;
            }
        }

        if (skin is not GUISkin usableSkin)
            return;

        try
        {
            TrySetMember(loaderType, null, "guiskin", usableSkin);
            TrySetMember(loaderType, null, "GUISkin", usableSkin);
            TrySetMember(loaderType, _legacyLoaderInstance, "guiskin", usableSkin);
            TrySetMember(loaderType, _legacyLoaderInstance, "GUISkin", usableSkin);
            _legacyGuiSkin = usableSkin;
        }
        catch
        {
        }
    }

    private void LoadLegacyAssetBundles()
    {
        var corePath = Path.Combine(Application.dataPath, "Managed", "TLDLoader_Core", "core.unity3d");
        var settingsPath = Path.Combine(Application.dataPath, "Managed", "TLDLoader_Settings", "settingsui.unity3d");

        try
        {
            if (_legacyCoreAssetBundle is null && File.Exists(corePath))
            {
                _legacyCoreAssetBundle = AssetBundle.LoadFromFile(corePath);
                Logger.LogInfo(
                    "HorizonCore: " + (_legacyCoreAssetBundle is null
                        ? "could not load legacy asset bundle "
                        : "loaded legacy asset bundle ") + corePath);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning("HorizonCore: legacy asset bundle failed " + corePath + ": " + ex.Message);
        }

        try
        {
            if (_legacySettingsAssetBundle is null && File.Exists(settingsPath))
            {
                _legacySettingsAssetBundle = AssetBundle.LoadFromFile(settingsPath);
                Logger.LogInfo(
                    "HorizonCore: " + (_legacySettingsAssetBundle is null
                        ? "could not load legacy asset bundle "
                        : "loaded legacy asset bundle ") + settingsPath);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning("HorizonCore: legacy asset bundle failed " + settingsPath + ": " + ex.Message);
        }

        _legacyGuiSkin = FindLegacyGuiSkin(_legacyCoreAssetBundle) ??
                         FindLegacyGuiSkin(_legacySettingsAssetBundle);

        if (_legacyGuiSkin is null)
        {
            try { _legacyGuiSkin = GUI.skin; }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: GUI.skin is not available during bootstrap: " + ex.Message);
            }
        }

        Logger.LogInfo(
            "HorizonCore: TLDLoader GUI skin " +
            (_legacyGuiSkin is null
                ? "not found; GUI.skin fallback will be retried during OnGUI."
                : "prepared: " + _legacyGuiSkin.name));
    }

    private static GUISkin? FindLegacyGuiSkin(AssetBundle? bundle)
    {
        if (bundle is null)
            return null;

        try
        {
            var skins = bundle.LoadAllAssets().OfType<GUISkin>().ToArray();
            return skins.FirstOrDefault(skin =>
                       skin.name.IndexOf("tld", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       skin.name.IndexOf("loader", StringComparison.OrdinalIgnoreCase) >= 0) ??
                   skins.FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private GUISkin? ResolveLegacyGuiSkin()
    {
        if (_legacyGuiSkin is not null)
            return _legacyGuiSkin;

        _legacyGuiSkin = FindLegacyGuiSkin(_legacyCoreAssetBundle) ??
                         FindLegacyGuiSkin(_legacySettingsAssetBundle);
        if (_legacyGuiSkin is null)
        {
            try { _legacyGuiSkin = GUI.skin; }
            catch { }
        }

        return _legacyGuiSkin;
    }

    private static void InitializeLegacyLoaderStaticFields(
        Type loaderType,
        string modsRoot,
        object? loaderInstance,
        GUISkin? skin)
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.Public |
                                   BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        for (var current = loaderType; current is not null; current = current.BaseType)
        {
            foreach (var field in current.GetFields(flags))
            {
                if (field.IsLiteral || field.IsInitOnly)
                    continue;

                try
                {
                    if (field.GetValue(null) is not null)
                        continue;

                    var value = CreateLegacyLoaderMemberValue(
                        field.Name, field.FieldType, modsRoot, loaderInstance, skin);
                    if (value is not null && field.FieldType.IsInstanceOfType(value))
                        field.SetValue(null, value);
                }
                catch
                {
                    // Private fields and types vary between TLDLoader releases.
                }
            }

            foreach (var property in current.GetProperties(flags))
            {
                var getter = property.GetGetMethod(true);
                var setter = property.GetSetMethod(true);
                if (getter?.IsStatic != true || setter?.IsStatic != true)
                    continue;

                try
                {
                    if (getter.Invoke(null, null) is not null)
                        continue;

                    var value = CreateLegacyLoaderMemberValue(
                        property.Name, property.PropertyType, modsRoot, loaderInstance, skin);
                    if (value is not null && property.PropertyType.IsInstanceOfType(value))
                        setter.Invoke(null, new[] { value });
                }
                catch
                {
                    // A version-specific loader property is optional.
                }
            }
        }
    }

    private static object? CreateLegacyLoaderMemberValue(
        string memberName,
        Type memberType,
        string modsRoot,
        object? loaderInstance,
        GUISkin? skin)
    {
        var normalized = memberName.TrimStart('_').Trim('<', '>').ToLowerInvariant();

        if (normalized.Contains("skin") &&
            skin is not null &&
            memberType.IsAssignableFrom(skin.GetType()))
            return skin;

        if (normalized.Contains("instance") &&
            loaderInstance is not null &&
            memberType.IsInstanceOfType(loaderInstance))
            return loaderInstance;

        if (normalized == "mods" || normalized == "loadedmods" ||
            normalized.EndsWith("mods", StringComparison.Ordinal))
            return CreateLegacyCollectionValue(memberType);

        if (memberType == typeof(string) &&
            (normalized.Contains("assetsfolder") || normalized.Contains("assetsdirectory")))
            return Path.Combine(modsRoot, "Assets");

        if (memberType == typeof(string) &&
            (normalized.Contains("configfolder") || normalized.Contains("configdirectory")))
            return Path.Combine(modsRoot, "Config");

        if (memberType == typeof(string) &&
            (normalized.Contains("modsfolder") ||
             normalized.Contains("moddirectory") ||
             normalized == "modfolder"))
            return modsRoot;

        if (normalized.Contains("settings") || normalized.Contains("config"))
            return CreateLegacyDefaultValue(memberType, modsRoot);

        return null;
    }    private void StartLegacyAssembly(string dllPath, Type modType)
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

            if (IsMultiToolAssemblyIdentity(Path.GetFileNameWithoutExtension(dllPath), assembly.GetName().Name))
                PatchMultiToolRuntimeMethods(assembly, dllPath);

            foreach (var type in GetLoadableTypes(assembly)
                .Where(type => !type.IsAbstract && modType.IsAssignableFrom(type)))
            {
                var instance = Activator.CreateInstance(type);
                if (instance is null)
                    continue;

                PrepareLegacyMod(type, instance, dllPath);
                _legacyHarmonyResolver?.AddSearchRoot(Path.GetDirectoryName(dllPath));

                var runtime = new LegacyModRuntime(
                    Path.GetFileNameWithoutExtension(dllPath),
                    dllPath,
                    type.FullName ?? type.Name,
                    instance,
                    CreateLegacyActions(
                        FindLegacyMethods(type, "dbLoad", Type.EmptyTypes)
                            .Concat(FindLegacyMethods(type, "DbLoad", Type.EmptyTypes))
                            .Concat(FindLegacyMethods(type, "DBLoad", Type.EmptyTypes)),
                        instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnLoad", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "Update", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnUpdate", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "FixedUpdate", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "LateUpdate", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnGUI", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnSceneLoaded", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnMenuLoad", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnNewGame", Type.EmptyTypes), instance),
                    CreateLegacyActions(FindLegacyMethods(type, "OnSave", Type.EmptyTypes), instance),
                    CreateLegacyIntActions(FindLegacyMethods(type, "OnLevelWasLoaded", typeof(int)), instance));

                PatchLegacyModLifecycleMethods(type);

                AddLegacyModToLoader(instance);

                // TLDLoader.Mod is not a MonoBehaviour. Invoke its conventional hooks explicitly.
                // Stop at the first failing stage so a partially initialized mod is never registered.
                var startupSucceeded = InvokeLegacyStartupMethods(runtime, "SetupSettings");
                if (startupSucceeded)
                    startupSucceeded = InvokeLegacyStartupMethods(runtime, "Start");
                if (startupSucceeded)
                    startupSucceeded = InvokeLegacyStartupMethods(runtime, "Awake");

                if (startupSucceeded)
                    _legacyMods.Add(runtime);
                else
                    RemoveLegacyModFromLoader(instance);

                WriteEngineStatus(
                    Path.GetFileNameWithoutExtension(dllPath),
                    startupSucceeded,
                    "Legacy TLDLoader.Mod " + (startupSucceeded ? "started. " : "created with lifecycle errors. ") +
                    (cacheHit
                        ? "Cecil patch cache hit."
                        : "Cecil translation completed with rewrites=" +
                          rewritten.ToString(System.Globalization.CultureInfo.InvariantCulture) + "."));
                if (startupSucceeded)
                {
                    Logger.LogInfo(
                        "HorizonCore: started TLDLoader.Mod " +
                        type.FullName + " from " + Path.GetFileName(dllPath));
                }
            }
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            _legacyModErrorKeys.Add(Path.GetFileNameWithoutExtension(dllPath) + "|AssemblyLoad");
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

    private const BindingFlags LegacyModMethodBindingFlags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

    private static MethodInfo[] FindLegacyMethods(Type type, string name, params Type[] parameterTypes)
    {
        var methods = new List<MethodInfo>();
        var seenSignatures = new HashSet<string>(StringComparer.Ordinal);

        // Walk the hierarchy to include private base-class hooks. The derived
        // implementation wins when a virtual method is overridden.
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var method in current.GetMethods(LegacyModMethodBindingFlags | BindingFlags.DeclaredOnly))
            {
                if (!string.Equals(method.Name, name, StringComparison.Ordinal) ||
                    method.IsStatic || method.IsAbstract || method.ContainsGenericParameters ||
                    method.ReturnType != typeof(void))
                    continue;

                var parameters = method.GetParameters();
                if (parameters.Length != parameterTypes.Length)
                    continue;

                var matches = true;
                for (var i = 0; i < parameters.Length; i++)
                    if (parameters[i].ParameterType != parameterTypes[i]) { matches = false; break; }

                if (!matches) continue;
                var signature = method.Name + "|" +
                    string.Join("|", parameters.Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name));
                if (seenSignatures.Add(signature))
                    methods.Add(method);
            }
        }

        return methods.ToArray();
    }

    private static MethodInfo? FindLegacyMethod(Type type, string name) =>
        type.GetMethod(
            name,
            LegacyModMethodBindingFlags,
            null,
            Type.EmptyTypes,
            null);

    private static Action[] CreateLegacyActions(IEnumerable<MethodInfo> methods, object instance)
    {
        var actions = new List<Action>();
        foreach (var method in methods)
        {
            try
            {
                var action = method.CreateDelegate(typeof(Action), instance) as Action;
                if (action is not null) actions.Add(action);
            }
            catch { }
        }
        return actions.ToArray();
    }

    private static Action<int>[] CreateLegacyIntActions(IEnumerable<MethodInfo> methods, object instance)
    {
        var actions = new List<Action<int>>();
        foreach (var method in methods)
        {
            try
            {
                var action = method.CreateDelegate(typeof(Action<int>), instance) as Action<int>;
                if (action is not null) actions.Add(action);
            }
            catch { }
        }
        return actions.ToArray();
    }

    private bool InvokeLegacyStartupMethods(LegacyModRuntime mod, string methodName)
    {
        var succeeded = true;
        foreach (var method in FindLegacyMethods(mod.Instance.GetType(), methodName, Type.EmptyTypes))
        {
            try { method.Invoke(mod.Instance, null); }
            catch (Exception ex)
            {
                succeeded = false;
                var real = Unwrap(ex);
                _legacyModErrorKeys.Add(mod.AssemblyName + "|" + mod.TypeName + "|" + methodName);
                Logger.LogError(
                    "HorizonCore: TLDLoader.Mod " + mod.TypeName +
                    " from " + mod.AssemblyName + " threw from " + methodName + ".\n" +
                    real.ToString());
                return false;
            }
        }
        return succeeded;
    }

    private void PrepareLegacyMod(Type type, object instance, string dllPath)
    {
        var modFolder = Path.GetDirectoryName(dllPath) ?? LegacyModsRoot;
        var assemblyName = type.Assembly.GetName();
        var fileId = Path.GetFileNameWithoutExtension(dllPath);
        var id = GetMemberValue(type, instance, "ID")?.ToString();
        if (string.IsNullOrWhiteSpace(id))
            id = GetLegacyModMetadataValue(type, "ID", "Id", "Guid", "GUID", "Identifier");
        if (string.IsNullOrWhiteSpace(id))
            id = fileId;
        if (string.IsNullOrWhiteSpace(id))
            id = assemblyName.Name ?? type.Name;

        var modSettingsFolder = PrepareLegacyModConfigPaths(
            type,
            instance,
            dllPath,
            id!,
            assemblyName.Name);
        var assets = Path.Combine(LegacyModsRoot, "Assets", SanitizeName(id!));
        var configFolder = Path.Combine(LegacyModsRoot, "Config");
        try
        {
            Directory.CreateDirectory(assets);
            Directory.CreateDirectory(configFolder);
            CopyLegacyModAssets(modFolder, fileId, id!, assets);
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: could not prepare mod assets/config directories: " + ex.Message);
        }
        var name = GetLegacyModMetadataValue(type, "Name", "ModName") ??
                   type.Assembly.GetCustomAttributes(typeof(AssemblyTitleAttribute), false)
                       .OfType<AssemblyTitleAttribute>()
                       .Select(attribute => attribute.Title)
                       .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                   fileId;
        var version = GetLegacyModMetadataValue(type, "Version", "ModVersion") ??
                      type.Assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false)
                          .OfType<AssemblyInformationalVersionAttribute>()
                          .Select(attribute => attribute.InformationalVersion)
                          .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                      assemblyName.Version?.ToString() ??
                      "1.0.0";
        var author = GetLegacyModMetadataValue(type, "Author", "Creator") ??
                     type.Assembly.GetCustomAttributes(typeof(AssemblyCompanyAttribute), false)
                         .OfType<AssemblyCompanyAttribute>()
                         .Select(attribute => attribute.Company)
                         .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                     "Unknown";

        foreach (var member in new[] { "ID", "Id", "id", "GUID", "Guid", "guid", "Identifier", "identifier" })
            TrySetLegacyModText(type, instance, member, id ?? fileId);
        foreach (var member in new[] { "Name", "name", "ModName", "modName" })
            TrySetLegacyModText(type, instance, member, name);
        foreach (var member in new[] { "Version", "version", "ModVersion", "modVersion" })
            TrySetLegacyModText(type, instance, member, version);
        foreach (var member in new[] { "Author", "author", "Creator", "creator" })
            TrySetLegacyModText(type, instance, member, author);

        foreach (var member in new[]
        {
            "ModFolder", "ModPath", "ModDirectory", "Folder", "Path",
            "modFolder", "modPath", "modfolder", "modpath", "folder", "path"
        })
            TrySetString(type, instance, member, modFolder);

        foreach (var member in new[]
        {
            "AssetsFolder", "AssetsPath", "AssetsDirectory",
            "assetsFolder", "assetsPath", "assetsDirectory", "assets"
        })
            TrySetString(type, instance, member, assets);

        foreach (var member in new[] { "ConfigFolder", "ConfigPath", "configFolder", "configPath" })
            TrySetString(type, instance, member, configFolder);

        foreach (var member in new[]
        {
            "ModSettingsFolder", "SettingsFolder", "SettingsPath",
            "modSettingsFolder", "settingsFolder", "settingsPath"
        })
            TrySetString(type, instance, member, modSettingsFolder);

        EnsureMember(type, instance, "Settings", modSettingsFolder);
        EnsureMember(type, instance, "Config", configFolder);
    }

    private void SetLegacyModLoaderBasePaths()
    {
        var loaderType = _legacyLoaderType;
        if (loaderType is null)
            return;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ModsFolder"] = LegacyModsRoot,
            ["ModsDirectory"] = LegacyModsRoot,
            ["ModFolder"] = LegacyModsRoot,
            ["AssetsFolder"] = Path.Combine(LegacyModsRoot, "Assets"),
            ["AssetsDirectory"] = Path.Combine(LegacyModsRoot, "Assets"),
            ["ConfigFolder"] = Path.Combine(LegacyModsRoot, "Config"),
            ["ConfigDirectory"] = Path.Combine(LegacyModsRoot, "Config"),
            ["SettingsFolder"] = Path.Combine(LegacyModsRoot, "Config", "Mod Settings"),
            ["SettingsDirectory"] = Path.Combine(LegacyModsRoot, "Config", "Mod Settings"),
            ["ModSettingsFolder"] = Path.Combine(LegacyModsRoot, "Config", "Mod Settings")
        };

        foreach (var value in values.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            Directory.CreateDirectory(value);

        foreach (var pair in values)
        {
            if (GetMemberType(loaderType, pair.Key) != typeof(string))
                continue;

            TrySetString(loaderType, null, pair.Key, pair.Value);
            if (_legacyLoaderInstance is not null)
                TrySetString(loaderType, _legacyLoaderInstance, pair.Key, pair.Value);
        }

        foreach (var pair in values)
        {
            var staticValue = GetMemberValue(loaderType, null, pair.Key)?.ToString();
            var instanceValue = GetMemberValue(loaderType, _legacyLoaderInstance, pair.Key)?.ToString();

            Logger.LogInfo(
                "HorizonCore: TLDLoader.ModLoader." + pair.Key +
                ": static=" + (staticValue ?? "not exposed") +
                " (exists=" + (!string.IsNullOrWhiteSpace(staticValue) && Directory.Exists(staticValue)) + ")" +
                "; instance=" + (instanceValue ?? "not exposed") +
                " (exists=" + (!string.IsNullOrWhiteSpace(instanceValue) && Directory.Exists(instanceValue)) + ").");
        }
    }

    private string PrepareLegacyModConfigPaths(
        Type modType,
        object instance,
        string dllPath,
        string modId,
        string? assemblySimpleName)
    {
        var preparationKey = BuildLegacyConfigPreparationKey(
            modType.FullName ?? modType.Name,
            dllPath,
            modId,
            assemblySimpleName);

        if (_legacyConfigPreparationKeys.Contains(preparationKey))
        {
            if (_legacyConfigPreparationPaths.TryGetValue(preparationKey, out var cachedPath))
                return cachedPath;

            return Path.Combine(
                LegacyModsRoot,
                "Config",
                "Mod Settings",
                SanitizeName(modId));
        }

        _legacyConfigPreparationKeys.Add(preparationKey);
        var configRoot = Path.Combine(LegacyModsRoot, "Config");
        var settingsRoot = Path.Combine(configRoot, "Mod Settings");
        Directory.CreateDirectory(LegacyModsRoot);
        Directory.CreateDirectory(configRoot);
        Directory.CreateDirectory(settingsRoot);

        var modFolder = Path.GetDirectoryName(dllPath) ?? LegacyModsRoot;
        var idCandidates = new[]
        {
            modId,
            Path.GetFileNameWithoutExtension(dllPath),
            assemblySimpleName ?? string.Empty,
            Path.GetFileName(modFolder)
        }
        .Where(value => !string.IsNullOrWhiteSpace(value))
        .Select(value => value.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

        var folderName = ResolveLegacyModSettingsFolderName(settingsRoot, idCandidates);
        var source = FindLegacyModConfigDefaultsFolder(
            modFolder,
            settingsRoot,
            idCandidates,
            folderName);

        var destination = Path.Combine(settingsRoot, SanitizeName(folderName));
        if (!Directory.Exists(destination) && !string.IsNullOrWhiteSpace(source))
        {
            var sourceFolderName = Path.GetFileName(source);
            if (!string.IsNullOrWhiteSpace(sourceFolderName))
                folderName = sourceFolderName;
            destination = Path.Combine(settingsRoot, SanitizeName(folderName));
        }

        Directory.CreateDirectory(destination);
        _legacyConfigPreparationPaths[preparationKey] = destination;
        var copied = source is null ? 0 : CopyLegacyConfigDefaults(source, destination);

        Logger.LogInfo(
            "HorizonCore: legacy per-mod config path prepared: mod=" +
            (modType.FullName ?? modType.Name) +
            "; ID=" + modId +
            "; DLL=" + dllPath +
            "; settings=" + destination +
            "; sourceDefaults=" + (source ?? "not found") +
            "; copiedDefaults=" +
            copied.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");

        return destination;
    }

    private static string BuildLegacyConfigPreparationKey(
        string typeName,
        string dllPath,
        string modId,
        string? assemblySimpleName)
    {
        static string NormalizePath(string value)
        {
            try
            {
                return Path.GetFullPath(value)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return value ?? string.Empty;
            }
        }

        return typeName.Trim() + "|" +
               NormalizePath(dllPath) + "|" +
               (assemblySimpleName ?? string.Empty).Trim() + "|" +
               (modId ?? string.Empty).Trim();
    }

    private static string ResolveLegacyModSettingsFolderName(
        string settingsRoot,
        IEnumerable<string> idCandidates)
    {
        var candidates = idCandidates
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray();

        if (Directory.Exists(settingsRoot))
        {
            var existing = Directory.GetDirectories(settingsRoot)
                .Select(path => new { Name = Path.GetFileName(path) })
                .ToArray();

            foreach (var candidate in candidates)
            {
                var exact = existing.FirstOrDefault(item =>
                    string.Equals(item.Name, candidate, StringComparison.OrdinalIgnoreCase));
                if (exact is not null)
                    return exact.Name;
            }

            foreach (var candidate in candidates)
            {
                var normalized = NormalizeLegacyModFolderKey(candidate);
                if (normalized.Length == 0)
                    continue;

                var match = existing.FirstOrDefault(item =>
                    string.Equals(
                        NormalizeLegacyModFolderKey(item.Name),
                        normalized,
                        StringComparison.OrdinalIgnoreCase));
                if (match is not null)
                    return match.Name;
            }
        }

        return candidates.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "UnknownMod";
    }

    private static string NormalizeLegacyModFolderKey(string? value)
    {
        var normalizedValue = value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedValue))
            return string.Empty;

        var builder = new StringBuilder(normalizedValue.Length);
        foreach (var character in normalizedValue)
            if (char.IsLetterOrDigit(character))
                builder.Append(char.ToLowerInvariant(character));

        return builder.ToString();
    }

    private static string? FindLegacyModConfigDefaultsFolder(
        string modFolder,
        string settingsRoot,
        IEnumerable<string> idCandidates,
        string resolvedFolderName)
    {
        var names = idCandidates
            .Concat(new[] { resolvedFolderName })
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(NormalizeLegacyModFolderKey)
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var searchRoots = new[]
        {
            Path.Combine(modFolder, "Config", "Mod Settings"),
            Path.Combine(modFolder, "config", "Mod Settings"),
            Path.Combine(modFolder, "Config"),
            Path.Combine(modFolder, "config")
        };

        foreach (var root in searchRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            foreach (var child in Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly))
            {
                if (names.Contains(
                    NormalizeLegacyModFolderKey(Path.GetFileName(child)),
                    StringComparer.OrdinalIgnoreCase) &&
                    !string.Equals(
                        Path.GetFullPath(child),
                        Path.GetFullPath(settingsRoot),
                        StringComparison.OrdinalIgnoreCase) &&
                    DirectoryContainsLegacyConfigDefaults(child))
                    return child;
            }

            var rootName = NormalizeLegacyModFolderKey(Path.GetFileName(root));
            if (DirectoryContainsLegacyConfigDefaults(root) &&
                rootName != "config" &&
                rootName != "modsettings")
                return root;
        }

        try
        {
            foreach (var directory in Directory.GetDirectories(
                modFolder,
                "Mod Settings",
                SearchOption.AllDirectories))
            {
                if (string.Equals(
                    Path.GetFullPath(directory),
                    Path.GetFullPath(settingsRoot),
                    StringComparison.OrdinalIgnoreCase))
                    continue;

                foreach (var child in Directory.GetDirectories(directory))
                {
                    if (names.Contains(
                        NormalizeLegacyModFolderKey(Path.GetFileName(child)),
                        StringComparer.OrdinalIgnoreCase) &&
                        DirectoryContainsLegacyConfigDefaults(child))
                        return child;
                }
            }
        }
        catch
        {
            // Optional default config folders may be inaccessible.
        }

        return null;
    }

    private static bool DirectoryContainsLegacyConfigDefaults(string directory)
    {
        try
        {
            return File.Exists(Path.Combine(directory, "Config.json")) ||
                   File.Exists(Path.Combine(directory, "config.json")) ||
                   Directory.Exists(Path.Combine(directory, "Translations"));
        }
        catch
        {
            return false;
        }
    }

    private int CopyLegacyConfigDefaults(string sourceRoot, string destinationRoot)
    {
        var copied = 0;
        try
        {
            Directory.CreateDirectory(destinationRoot);
            foreach (var sourceFile in Directory.GetFiles(
                sourceRoot,
                "*",
                SearchOption.AllDirectories))
            {
                var relative = sourceFile.Substring(
                    sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.IsNullOrWhiteSpace(relative))
                    continue;

                var destinationFile = Path.Combine(destinationRoot, relative);
                if (File.Exists(destinationFile))
                    continue;

                var destinationDirectory = Path.GetDirectoryName(destinationFile);
                if (!string.IsNullOrWhiteSpace(destinationDirectory))
                    Directory.CreateDirectory(destinationDirectory);

                File.Copy(sourceFile, destinationFile, false);
                copied++;
                Logger.LogInfo(
                    "HorizonCore: copied legacy config default " +
                    relative + " -> " + destinationFile);
            }
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: copying legacy config defaults failed from " +
                sourceRoot + " to " + destinationRoot + ": " + Unwrap(ex));
        }

        return copied;
    }

    private void EnsureLegacyModConfigReady(LegacyModRuntime mod)
    {
        try
        {
            PrepareLegacyModConfigPaths(
                mod.Instance.GetType(),
                mod.Instance,
                mod.DllPath,
                GetMemberValue(mod.Instance.GetType(), mod.Instance, "ID")?.ToString() ??
                    Path.GetFileNameWithoutExtension(mod.DllPath),
                mod.Instance.GetType().Assembly.GetName().Name);
        }
        catch (Exception ex)
        {
            Logger.LogError(
                "HorizonCore: config folder preparation failed for " +
                mod.TypeName + " from " + mod.DllPath + ".\n" +
                Unwrap(ex));
        }
    }

    private string ResolveLegacyModConfigFolder(
        object modInstance,
        bool settingsFolder,
        string? requestedIdentifier = null)
    {
        var modType = modInstance.GetType();
        var dllPath = _legacyMods.FirstOrDefault(entry =>
            ReferenceEquals(entry.Instance, modInstance))?.DllPath;

        if (string.IsNullOrWhiteSpace(dllPath))
        {
            try
            {
                var path = modType.Assembly.Location;
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    dllPath = path;
            }
            catch
            {
            }
        }

        var id = GetMemberValue(modType, modInstance, "ID")?.ToString();
        if (string.IsNullOrWhiteSpace(id))
            id = requestedIdentifier;
        if (string.IsNullOrWhiteSpace(id))
            id = string.IsNullOrWhiteSpace(dllPath)
                ? modType.Assembly.GetName().Name ?? modType.Name
                : Path.GetFileNameWithoutExtension(dllPath);

        var resolvedDllPath = string.IsNullOrWhiteSpace(dllPath)
            ? Path.Combine(LegacyModsRoot, id + ".dll")
            : dllPath!;

        return PrepareLegacyModConfigPaths(
            modType,
            modInstance,
            resolvedDllPath,
            id!,
            modType.Assembly.GetName().Name);
    }

    private static bool IsLegacyTldModInstance(object? value)
    {
        if (value is null)
            return false;

        for (var current = value.GetType(); current is not null; current = current.BaseType)
            if (string.Equals(current.FullName, "TLDLoader.Mod", StringComparison.Ordinal))
                return true;

        return false;
    }

    private static void LegacyModConfigFolderPostfix(
        MethodBase __originalMethod,
        object[] __args,
        ref string __result)
    {
        try
        {
            var runtime = _activeRuntime;
            if (runtime is null)
                return;

            var isSettingsFolder = __originalMethod.Name.IndexOf(
                "Settings",
                StringComparison.OrdinalIgnoreCase) >= 0;
            var arguments = __args ?? Array.Empty<object>();
            var mod = arguments.FirstOrDefault(IsLegacyTldModInstance);

            if (mod is null)
            {
                var identifier = arguments.OfType<string>()
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
                if (string.IsNullOrWhiteSpace(identifier))
                    return;

                var settingsRoot = Path.Combine(
                    runtime.LegacyModsRoot,
                    "Config",
                    "Mod Settings");
                Directory.CreateDirectory(settingsRoot);
                var folderName = ResolveLegacyModSettingsFolderName(
                    settingsRoot,
                    new[] { identifier! });
                __result = Path.Combine(settingsRoot, SanitizeName(folderName));
                Directory.CreateDirectory(__result);
                return;
            }

            __result = runtime.ResolveLegacyModConfigFolder(
                mod,
                isSettingsFolder,
                arguments.OfType<string>().FirstOrDefault());
        }
        catch (Exception ex)
        {
            _activeRuntime?.Logger.LogError(
                "HorizonCore: TLDLoader." + __originalMethod.Name +
                " config-folder postfix failed: " + Unwrap(ex));
        }
    }

    private static string? GetLegacyModMetadataValue(Type modType, params string[] memberNames)
    {
        try
        {
            var attributes = modType.GetCustomAttributes(false)
                .Cast<object>()
                .Concat(modType.Assembly.GetCustomAttributes(false).Cast<object>());

            foreach (var attribute in attributes)
            {
                foreach (var memberName in memberNames)
                {
                    var value = GetMemberValue(attribute.GetType(), attribute, memberName)?.ToString();
                    if (!string.IsNullOrWhiteSpace(value))
                        return value;
                }
            }
        }
        catch
        {
            // Metadata is optional; assembly and file names are stable fallbacks.
        }

        return null;
    }

    private static void TrySetLegacyModText(Type ownerType, object owner, string memberName, string value)
    {
        var memberType = GetMemberType(ownerType, memberName);
        if (memberType == typeof(string))
        {
            TrySetMember(ownerType, owner, memberName, value);
        }
        else if (memberType == typeof(Version) && Version.TryParse(value, out var parsedVersion))
        {
            TrySetMember(ownerType, owner, memberName, parsedVersion);
        }
        else if (memberType == typeof(Guid) && Guid.TryParse(value, out var parsedGuid))
        {
            TrySetMember(ownerType, owner, memberName, parsedGuid);
        }
    }

    private void AddLegacyModToLoader(object instance)
    {
        if (_legacyLoaderType is null)
            return;

        foreach (var name in new[] { "Mods", "LoadedMods" })
        {
            var staticCollection = EnsureLegacyCollectionMember(_legacyLoaderType, null, name);
            var instanceCollection = EnsureLegacyCollectionMember(_legacyLoaderType, _legacyLoaderInstance, name);
            if (staticCollection is not null)
                AddToLegacyCollection(staticCollection, instance, name);
            if (instanceCollection is not null && !ReferenceEquals(staticCollection, instanceCollection))
                AddToLegacyCollection(instanceCollection, instance, name);
        }
    }

    private void AddToLegacyCollection(object collection, object instance, string name)
    {
        try
        {
            if (collection is IList list)
            {
                if (!list.IsReadOnly && !list.Contains(instance))
                    list.Add(instance);
                return;
            }

            var add = collection.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    method.Name == "Add" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(instance));
            add?.Invoke(collection, new[] { instance });
        }
        catch (Exception ex)
        {
            Logger.LogWarning(
                "HorizonCore: could not add mod to ModLoader." + name + ": " + Unwrap(ex).Message);
        }
    }

    private void RemoveLegacyModFromLoader(object instance)
    {
        if (_legacyLoaderType is null)
            return;

        foreach (var name in new[] { "Mods", "LoadedMods" })
        {
            var staticCollection = GetMemberValue(_legacyLoaderType, null, name);
            var instanceCollection = GetMemberValue(_legacyLoaderType, _legacyLoaderInstance, name);
            RemoveFromLegacyCollection(staticCollection, instance);
            if (instanceCollection is not null && !ReferenceEquals(staticCollection, instanceCollection))
                RemoveFromLegacyCollection(instanceCollection, instance);
        }
    }

    private static void RemoveFromLegacyCollection(object? collection, object instance)
    {
        if (collection is null)
            return;

        try
        {
            if (collection is IList list && !list.IsReadOnly && !list.IsFixedSize)
            {
                list.Remove(instance);
                return;
            }

            var remove = collection.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    method.Name == "Remove" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(instance));
            remove?.Invoke(collection, new[] { instance });
        }
        catch { }
    }

    private void CopyLegacyModAssets(string modFolder, string dllName, string modId, string destination)
    {
        var roots = new[]
        {
            Path.Combine(modFolder, "Assets"),
            Path.Combine(modFolder, "assets"),
            Path.Combine(modFolder, "AssetBundles"),
            Path.Combine(modFolder, "assetbundles"),
            Path.Combine(modFolder, "Bundles"),
            Path.Combine(modFolder, "bundles"),
            Path.Combine(modFolder, "Resources"),
            Path.Combine(LegacyModsRoot, "Assets", SanitizeName(modId)),
            Path.Combine(LegacyModsRoot, "Assets", SanitizeName(dllName)),
            Path.Combine(LegacyModsRoot, SanitizeName(modId), "Assets"),
            Path.Combine(LegacyModsRoot, SanitizeName(dllName), "Assets")
        };

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var fullDestination = Path.GetFullPath(destination).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(fullRoot, fullDestination, StringComparison.OrdinalIgnoreCase) ||
                fullDestination.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            CopyLegacyAssetDirectory(fullRoot, fullDestination);
        }

        // Some single-DLL packages carry Unity bundles beside the assembly.
        if (!string.Equals(
            Path.GetFullPath(modFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            Path.GetFullPath(LegacyModsRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(modFolder, "*", SearchOption.TopDirectoryOnly))
                {
                    if (!IsLegacyAssetBundleFile(file))
                        continue;

                    var target = Path.Combine(destination, Path.GetFileName(file));
                    if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                        File.Copy(file, target, true);
                }
            }
            catch (Exception ex)
            {
                Logger.LogDebug("HorizonCore: sidecar AssetBundle scan failed for " + dllName + ": " + ex.Message);
            }
        }
    }

    private static void CopyLegacyAssetDirectory(string sourceRoot, string destinationRoot)
    {
        const long maxCopiedBytes = 1024L * 1024L * 1024L;
        long copiedBytes = 0;
        Directory.CreateDirectory(destinationRoot);

        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var sourceFull = Path.GetFullPath(source);
            var prefix = sourceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                         Path.DirectorySeparatorChar;
            if (!sourceFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;

            var relative = sourceFull.Substring(prefix.Length);
            var target = Path.GetFullPath(Path.Combine(destinationRoot, relative));
            if (string.Equals(sourceFull, target, StringComparison.OrdinalIgnoreCase))
                continue;

            var info = new FileInfo(sourceFull);
            if (!info.Exists || info.Length < 0 || copiedBytes + info.Length > maxCopiedBytes)
                continue;

            var directory = Path.GetDirectoryName(target);
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            Directory.CreateDirectory(directory);
            File.Copy(sourceFull, target, true);
            copiedBytes += info.Length;

            if (IsLegacyAssetBundleFile(sourceFull))
            {
                var directTarget = Path.Combine(destinationRoot, Path.GetFileName(sourceFull));
                if (!string.Equals(sourceFull, Path.GetFullPath(directTarget), StringComparison.OrdinalIgnoreCase))
                    File.Copy(sourceFull, directTarget, true);
            }
        }
    }

    private static bool IsLegacyAssetBundleFile(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".unity3d", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".bundle", StringComparison.OrdinalIgnoreCase) ||
            extension.Equals(".assetbundle", StringComparison.OrdinalIgnoreCase))
            return true;

        try
        {
            using var stream = File.OpenRead(path);
            var signature = new byte[16];
            var read = stream.Read(signature, 0, signature.Length);
            var header = Encoding.ASCII.GetString(signature, 0, read);
            return header.StartsWith("UnityFS", StringComparison.Ordinal) ||
                   header.StartsWith("UnityRaw", StringComparison.Ordinal) ||
                   header.StartsWith("UnityWeb", StringComparison.Ordinal) ||
                   header.StartsWith("UnityArchive", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private bool InvokeLegacyActions(IEnumerable<Action> actions, LegacyModRuntime mod, string name)
    {
        if (mod.RuntimePaused || mod.IsCallbackPaused(name))
            return false;

        var succeeded = true;
        foreach (var action in actions)
        {
            if (!InvokeLegacyActionWithOwnership(mod, action, name))
                succeeded = false;
        }

        return succeeded;
    }

    private static bool IsRecurringLegacyCallback(string name) =>
        string.Equals(name, "Update", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "OnUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "FixedUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "LateUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "OnGUI", StringComparison.OrdinalIgnoreCase);

    private bool InvokeLegacyActionWithOwnership(LegacyModRuntime mod, Action action, string name)
    {
        if (mod.RuntimePaused)
            return false;

        try
        {
            _legacyExplicitCallbackDepth++;
            action();
            mod.RecordCallbackSuccess(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            return true;
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            var streak = mod.RecordCallbackFailure(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            if (string.Equals(name, "OnGUI", StringComparison.OrdinalIgnoreCase))
                _legacyGuiErrorKeys.Add(mod.AssemblyName + "|" + mod.TypeName + "|OnGUI");

            var key = mod.AssemblyName + "|" + mod.TypeName + "|" + name;
            if (_legacyModErrorKeys.Add(key))
            {
                WriteEngineStatus(mod.AssemblyName, false, name + ": " + real);
                Logger.LogError(
                    "HorizonCore: TLDLoader.Mod " + mod.TypeName +
                    " from " + mod.AssemblyName + " threw from " + name + ".\n" + real.ToString());
            }

            if (IsRecurringLegacyCallback(name) && streak >= 5)
            {
                mod.PauseCallback(name);
                Logger.LogWarning(
                    "HorizonCore: paused only " + name + " callback(s) for TLDLoader.Mod " +
                    mod.TypeName + " from " + mod.AssemblyName + " after 5 consecutive failures.");
            }
            else if (!IsRecurringLegacyCallback(name) && streak > 10)
            {
                mod.RuntimePaused = true;
                Logger.LogWarning(
                    "HorizonCore: paused TLDLoader.Mod " + mod.TypeName + " from " +
                    mod.AssemblyName + " after more than 10 consecutive " + name + " failures.");
            }
            return false;
        }
        finally
        {
            _legacyExplicitCallbackDepth = Math.Max(0, _legacyExplicitCallbackDepth - 1);
        }
    }

    private void InvokeLegacyIntActions(IEnumerable<Action<int>> actions, LegacyModRuntime mod, int value, string name)
    {
        if (mod.RuntimePaused)
            return;

        foreach (var action in actions)
        {
            try
            {
                action(value);
                mod.RecordCallbackSuccess(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            }
            catch (Exception ex)
            {
                var real = Unwrap(ex);
                var streak = mod.RecordCallbackFailure(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
                var key = mod.AssemblyName + "|" + mod.TypeName + "|" + name;
                if (_legacyModErrorKeys.Add(key))
                {
                    WriteEngineStatus(mod.AssemblyName, false, name + ": " + real);
                    Logger.LogError(
                        "HorizonCore: TLDLoader.Mod " + mod.TypeName +
                        " from " + mod.AssemblyName + " threw from " + name + ".\n" + real.ToString());
                }
                if (streak > 10)
                {
                    mod.RuntimePaused = true;
                    Logger.LogWarning(
                        "HorizonCore: paused TLDLoader.Mod " + mod.TypeName + " from " +
                        mod.AssemblyName + " after more than 10 consecutive " + name + " failures.");
                }
                return;
            }
        }
    }

    private bool InvokeLegacyAction(LegacyModRuntime mod, Action action, string name)
    {
        if (mod.RuntimePaused)
            return false;

        try
        {
            action();
            mod.RecordCallbackSuccess(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            return true;
        }
        catch (Exception ex)
        {
            var real = Unwrap(ex);
            var streak = mod.RecordCallbackFailure(name + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            if (string.Equals(name, "OnGUI", StringComparison.OrdinalIgnoreCase))
                _legacyGuiErrorKeys.Add(mod.AssemblyName + "|" + mod.TypeName + "|OnGUI");
            var key = mod.AssemblyName + "|" + mod.TypeName + "|" + name;
            if (_legacyModErrorKeys.Add(key))
            {
                WriteEngineStatus(mod.AssemblyName, false, name + ": " + real);
                Logger.LogError(
                    "HorizonCore: TLDLoader.Mod " + mod.TypeName +
                    " from " + mod.AssemblyName + " threw from " + name + ".\n" + real.ToString());
            }
            if (IsRecurringLegacyCallback(name) && streak >= 5)
            {
                mod.PauseCallback(name);
                Logger.LogWarning(
                    "HorizonCore: paused only " + name + " callback(s) for TLDLoader.Mod " +
                    mod.TypeName + " from " + mod.AssemblyName + " after 5 consecutive failures.");
            }
            else if (!IsRecurringLegacyCallback(name) && streak > 10)
            {
                mod.RuntimePaused = true;
                Logger.LogWarning(
                    "HorizonCore: paused TLDLoader.Mod " + mod.TypeName + " from " +
                    mod.AssemblyName + " after more than 10 consecutive " + name + " failures.");
            }
            return false;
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

    private static Type? GetMemberType(Type ownerType, string name)
    {
        return FindMember(ownerType, name) switch
        {
            FieldInfo field => field.FieldType,
            PropertyInfo property => property.PropertyType,
            _ => null
        };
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
                if (setter is not null)
                {
                    setter.Invoke(setter.IsStatic ? null : owner, new[] { value });
                    return true;
                }

                var normalizedName = NormalizeLegacyMemberName(name);
                for (var current = ownerType; current is not null; current = current.BaseType)
                {
                    foreach (var backing in current.GetFields(
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        var backingName = NormalizeLegacyMemberName(backing.Name)
                            .Replace("kbackingfield", string.Empty);
                        if (backingName != normalizedName)
                            continue;
                        backing.SetValue(backing.IsStatic ? null : owner, value);
                        return true;
                    }
                }

                return false;
            }
        }
        catch
        {
        }

        return false;
    }

    private static void TrySetString(Type ownerType, object? owner, string name, string value)
    {
        if (GetMemberType(ownerType, name) == typeof(string))
            TrySetMember(ownerType, owner, name, value);
    }

    private static object? CreateLegacyCollectionValue(Type memberType)
    {
        try
        {
            if (memberType.IsArray)
                return Array.CreateInstance(memberType.GetElementType()!, 0);

            if (memberType.IsGenericType)
            {
                var definition = memberType.GetGenericTypeDefinition();
                var arguments = memberType.GetGenericArguments();

                if (definition == typeof(List<>) ||
                    definition == typeof(IList<>) ||
                    definition == typeof(ICollection<>) ||
                    definition == typeof(IEnumerable<>) ||
                    definition == typeof(IReadOnlyList<>) ||
                    definition == typeof(IReadOnlyCollection<>))
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(arguments));

                if (definition == typeof(ISet<>))
                    return Activator.CreateInstance(typeof(HashSet<>).MakeGenericType(arguments));

                if (definition == typeof(Dictionary<,>) ||
                    definition == typeof(IDictionary<,>) ||
                    definition == typeof(IReadOnlyDictionary<,>))
                    return Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(arguments));
            }

            if (!memberType.IsAbstract && !memberType.IsInterface)
                return Activator.CreateInstance(memberType, true);
        }
        catch
        {
        }

        return null;
    }

    private static object? CreateLegacyDefaultValue(Type memberType, string fallbackPath)
    {
        if (memberType == typeof(string))
            return fallbackPath;

        if (memberType.IsValueType)
            return Activator.CreateInstance(memberType);

        var collection = CreateLegacyCollectionValue(memberType);
        if (collection is not null)
            return collection;

        if (typeof(ScriptableObject).IsAssignableFrom(memberType))
        {
            try { return ScriptableObject.CreateInstance(memberType); }
            catch { return null; }
        }

        if (!memberType.IsAbstract && !memberType.IsInterface)
        {
            try { return Activator.CreateInstance(memberType, true); }
            catch { }
        }

        return null;
    }

    private static object? EnsureLegacyCollectionMember(Type ownerType, object? owner, string name)
    {
        var current = GetMemberValue(ownerType, owner, name);
        if (current is not null)
            return current;

        var memberType = GetMemberType(ownerType, name);
        if (memberType is null)
            return null;

        var value = CreateLegacyCollectionValue(memberType);
        if (value is null)
            return null;

        if (TrySetMember(ownerType, owner, name, value))
        {
            current = GetMemberValue(ownerType, owner, name);
            if (current is not null)
                return current;
        }

        var normalizedName = NormalizeLegacyMemberName(name);
        for (var currentType = ownerType; currentType is not null; currentType = currentType.BaseType)
        {
            foreach (var field in currentType.GetFields(
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                var fieldName = NormalizeLegacyMemberName(field.Name)
                    .Replace("kbackingfield", string.Empty);
                if (field.FieldType != memberType || fieldName != normalizedName)
                    continue;

                try
                {
                    field.SetValue(field.IsStatic ? null : owner, value);
                    current = GetMemberValue(ownerType, owner, name);
                    if (current is not null)
                        return current;
                    return value;
                }
                catch
                {
                    // Keep looking for another private backing-field layout.
                }
            }
        }

        return GetMemberValue(ownerType, owner, name);
    }

    private static void EnsureCollection(Type ownerType, object? owner, string name) =>
        EnsureLegacyCollectionMember(ownerType, owner, name);

    private static void EnsureMember(Type ownerType, object? owner, string name, string fallbackPath)
    {
        var memberType = GetMemberType(ownerType, name);
        if (memberType is null || GetMemberValue(ownerType, owner, name) is not null)
            return;

        var value = CreateLegacyDefaultValue(memberType, fallbackPath);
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

    private void WriteEngineProgress(
        string phase,
        int completed,
        int total,
        string current,
        int successCount,
        int failureCount,
        bool isComplete)
    {
        try
        {
            Directory.CreateDirectory(HorizonRoot);
            var entry = new EngineProgressEntry
            {
                Phase = phase ?? string.Empty,
                Completed = Math.Max(0, completed),
                Total = Math.Max(0, total),
                Current = current ?? string.Empty,
                SuccessCount = Math.Max(0, successCount),
                FailureCount = Math.Max(0, failureCount),
                IsComplete = isComplete,
                TimestampUtc = DateTimeOffset.UtcNow
            };

            var progressPath = Path.Combine(HorizonRoot, "progress.json");
            using var output = File.Create(progressPath);
            var serializer = new DataContractJsonSerializer(typeof(EngineProgressEntry));
            serializer.WriteObject(output, entry);
        }
        catch (Exception ex)
        {
            Logger.LogDebug("HorizonCore: progress file write failed: " + ex.Message);
        }
    }

    [DataContract]
    private sealed class EngineProgressEntry
    {
        [DataMember(Name = "phase")]
        public string Phase { get; set; } = string.Empty;

        [DataMember(Name = "completed")]
        public int Completed { get; set; }

        [DataMember(Name = "total")]
        public int Total { get; set; }

        [DataMember(Name = "current")]
        public string Current { get; set; } = string.Empty;

        [DataMember(Name = "successCount")]
        public int SuccessCount { get; set; }

        [DataMember(Name = "failureCount")]
        public int FailureCount { get; set; }

        [DataMember(Name = "isComplete")]
        public bool IsComplete { get; set; }

        [DataMember(Name = "timestampUtc")]
        public DateTimeOffset TimestampUtc { get; set; }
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
        private readonly Dictionary<string, int> _callbackFailureStreaks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pausedCallbacks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public bool RuntimePaused { get; set; }
        public bool OnMenuLoadInvoked { get; set; }

        public bool IsCallbackPaused(string methodName) => _pausedCallbacks.Contains(methodName);
        public void PauseCallback(string methodName) => _pausedCallbacks.Add(methodName);

        public int RecordCallbackFailure(string methodName)
        {
            _callbackFailureStreaks.TryGetValue(methodName, out var count);
            count++;
            _callbackFailureStreaks[methodName] = count;
            return count;
        }

        public void RecordCallbackSuccess(string methodName) => _callbackFailureStreaks[methodName] = 0;

        public string AssemblyName { get; }
        public string DllPath { get; }
        public string TypeName { get; }
        public object Instance { get; }
        public Action[] DbLoadActions { get; }
        public bool DatabaseLoadInvoked { get; set; }
        public bool DatabaseLoadSucceeded { get; set; } = true;
        public Action[] OnLoadActions { get; }
        public bool OnLoadInvoked { get; set; }
        public Action[] UpdateActions { get; }
        public Action[] OnUpdateActions { get; }
        public Action[] FixedUpdateActions { get; }
        public Action[] LateUpdateActions { get; }
        public Action[] OnGUIActions { get; }
        public Action[] OnSceneLoadedActions { get; }
        public Action[] OnMenuLoadActions { get; }
        public Action[] OnNewGameActions { get; }
        public Action[] OnSaveActions { get; }
        public Action<int>[] OnLevelWasLoadedActions { get; }

        public LegacyModRuntime(
            string assemblyName,
            string dllPath,
            string typeName,
            object instance,
            Action[] dbLoadActions,
            Action[] onLoadActions,
            Action[] updateActions,
            Action[] onUpdateActions,
            Action[] fixedUpdateActions,
            Action[] lateUpdateActions,
            Action[] onGuiActions,
            Action[] onSceneLoadedActions,
            Action[] onMenuLoadActions,
            Action[] onNewGameActions,
            Action[] onSaveActions,
            Action<int>[] onLevelWasLoadedActions)
        {
            AssemblyName = assemblyName;
            DllPath = dllPath;
            TypeName = typeName;
            Instance = instance;
            DbLoadActions = dbLoadActions;
            OnLoadActions = onLoadActions;
            UpdateActions = updateActions;
            OnUpdateActions = onUpdateActions;
            FixedUpdateActions = fixedUpdateActions;
            LateUpdateActions = lateUpdateActions;
            OnGUIActions = onGuiActions;
            OnSceneLoadedActions = onSceneLoadedActions;
            OnMenuLoadActions = onMenuLoadActions;
            OnNewGameActions = onNewGameActions;
            OnSaveActions = onSaveActions;
            OnLevelWasLoadedActions = onLevelWasLoadedActions;
        }
    }
}
