using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Net.Http;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.SceneManagement;
using HorizonPerformance;
using HorizonCompatibility;

namespace HorizonInGameMenu;

private const string PluginVersion = "1.2.6";

[BepInPlugin("m11735394-beep.horizonloader.ingame", "HorizonLoader In-Game Overlay", PluginVersion)]
public sealed class Plugin : BaseUnityPlugin
{
    public static bool IsEmbeddedLegacyRuntimeClaimed =>
        HorizonOverlayBehaviour.IsEmbeddedLegacyRuntimeClaimed;


    private void Awake()
    {
        var host = new GameObject("HorizonInGameMenuHost");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        host.AddComponent<HorizonOverlayBehaviour>().Initialize(Logger);
        PersistVerifiedPlugins();
        Logger.LogInfo("HorizonLoader Steam-style in-game overlay loaded. Press M to toggle.");
    }

    private void PersistVerifiedPlugins()
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader");
            Directory.CreateDirectory(directory);

            var entries = Chainloader.PluginInfos.Values
                .Select(info => new VerifiedPlugin
                {
                    Guid = info.Metadata.GUID,
                    Name = info.Metadata.Name,
                    Version = info.Metadata.Version.ToString(),
                    VerifiedAtUtc = DateTimeOffset.UtcNow
                })
                .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            var path = Path.Combine(directory, "verified_mods.json");
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
            var serializer = new DataContractJsonSerializer(typeof(List<VerifiedPlugin>));
            serializer.WriteObject(stream, entries);
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Could not persist verified mod list: " + ex.Message);
        }
    }

    [DataContract]
    private sealed class VerifiedPlugin
    {
        [DataMember(Name = "Guid")] public string Guid { get; set; } = string.Empty;
        [DataMember(Name = "Name")] public string Name { get; set; } = string.Empty;
        [DataMember(Name = "Version")] public string Version { get; set; } = string.Empty;
        [DataMember(Name = "VerifiedAtUtc")] public DateTimeOffset VerifiedAtUtc { get; set; }
    }
}

public sealed partial class HorizonOverlayBehaviour : MonoBehaviour
{
    public static bool IsEmbeddedLegacyRuntimeClaimed =>
        _activeLegacyOverlay?._embeddedLegacyRuntimeOwnerClaimed == true;

    private const int WindowId = 73194;
    private const float WindowTextureWidth = 760f;
    private const float WindowTextureHeight = 520f;
    private const long MaxDownloadBytes = 512L * 1024L * 1024L;
    private const string RemoteCatalogUrl = "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog.json";

    private static readonly Color OverlayColor = new Color(0.005f, 0.008f, 0.012f, 0.54f);
    private static readonly Color WindowColor = new Color(0.0588f, 0.0706f, 0.0980f, 1f);
    private static readonly Color CardColor = new Color(0.0863f, 0.1059f, 0.1490f, 1f);
    private static readonly Color AccentColor = new Color(0.9608f, 0.6157f, 0.0431f, 1f);
    private static readonly Color TextPrimary = new Color(0.94f, 0.96f, 0.99f, 1f);
    private static readonly Color TextSecondary = new Color(0.60f, 0.66f, 0.75f, 1f);
    private static readonly Color GreenColor = new Color(0.34f, 0.84f, 0.57f, 1f);
    private static readonly Color YellowColor = new Color(0.98f, 0.78f, 0.22f, 1f);
    private static readonly Color RedColor = new Color(0.96f, 0.30f, 0.27f, 1f);
    private static readonly Color BorderColor = new Color(0.16f, 0.19f, 0.25f, 1f);
    private static readonly string[] FrameRateOptions = { "Без обмежень", "60 FPS", "120 FPS", "144 FPS" };
    private static readonly string[] HorizonOnlineLabels = { "Вимкнено", "М'яке", "Середнє", "Агресивне" };
    private static readonly string[] HorizonOnlineModes = { "Disabled", "Soft", "Medium", "Aggressive" };

    private readonly HttpClient _http = CreateHttpClient();
    private readonly List<ModEntry> _mods = new List<ModEntry>();
    private readonly List<ModEntry> _filteredMods = new List<ModEntry>();
    private readonly List<float> _filteredModRowOffsets = new List<float>();
    private float _filteredModsRowsHeight;
    private readonly List<CatalogItem> _catalog = new List<CatalogItem>();
    private readonly List<CatalogItem> _filteredCatalog = new List<CatalogItem>();
    private readonly Queue<PluginStatusToast> _pendingPluginToasts = new Queue<PluginStatusToast>();
    private readonly List<PluginStatusToast> _activePluginToasts = new List<PluginStatusToast>();
    private readonly List<string> _capturedPluginErrors = new List<string>();
    private readonly object _pluginErrorLock = new object();
    private readonly Dictionary<string, string> _modFailureDetails = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reportedModFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private PluginStatusToast? _modProgressToast;
    private string _expandedModErrorKey = string.Empty;
    private float _nextCoreProgressPollAt;
    private float _nextCoreStatusPollAt;
    private string _lastCoreProgressSignature = string.Empty;
    private DateTimeOffset _coreStatusPollStartedUtc = DateTimeOffset.UtcNow;
    private float _nextCoreRuntimeStatusRefreshAt;
    private string _cachedCoreRuntimeStatus = "Unavailable";
    private PropertyInfo? _coreRuntimeStatusProperty;
    private float _nextTldLoaderModUiResolveAt;
    private Action[] _tldLoaderModUiActions = Array.Empty<Action>();
    private int _tldLoaderModUiFailureStreak;
    private bool _tldLoaderModUiPaused;
    private float _nextTldLoaderGuiSkinRetryAt;
    private int _overlayRenderFailureStreak;
    private bool _overlayRenderFailureLogged;
    private bool _overlayRenderPaused;
    private int _toastRenderFailureStreak;
    private bool _toastRenderFailureLogged;
    private bool _toastRenderPaused;
    private int _embeddedOnGuiBridgeFailureStreak;
    private bool _embeddedOnGuiBridgeFailureLogged;
    private bool _embeddedOnGuiBridgePaused;
    private int _embeddedHostMaintenanceFailureStreak;
    private bool _embeddedHostMaintenanceFailureLogged;
    private bool _embeddedHostMaintenancePaused;
    private int _creatorStudioUpdateFailureStreak;
    private bool _creatorStudioUpdateFailureLogged;
    private bool _creatorStudioRuntimePaused;
    private int _embeddedRuntimeUpdateFailureStreak;
    private bool _embeddedRuntimeUpdateFailureLogged;
    private bool _embeddedRuntimeUpdatePaused;

    private ManualLogSource? _logger;
    private HorizonOptimizer? _optimizer;
    private HorizonRenderScaler? _renderScaler;
    private HorizonOnlineModule? _horizonOnline;
    private HorizonLegacyBugfixesProxy? _legacyBugfixes;
    private HorizonLegacyBugfixesStatus? _cachedLegacyBugfixesStatus;
    private OnlinePresenceService? _onlinePresence;
    private LegacyHarmonyAssemblyResolver? _legacyHarmonyResolver;
    private bool _isOpen;
    private bool _wasCursorVisible;
    private CursorLockMode _prevLockState;
    private int _lastToggleFrame = -1;
    private float _nextOverlaySnapshotAt;
    private float _nextOverlayTextRefreshAt;
    private float _nextOverlayClockRefreshAt;
    private float _contentViewportHeight;
    private Camera? _optimizedCamera;
    private float _optimizedCameraOriginalFarClip = 1000f;
    private int _optimizedOriginalTextureLimit;
    private bool _optimizedOriginalTextureLimitCaptured;
    private ShadowQuality _optimizedOriginalShadowQuality = ShadowQuality.All;
    private bool _optimizedOriginalShadowQualityCaptured;
    private bool _renderScaleSliderDragging;
    private int _renderScaleSliderValue = 100;
    private int _cachedRenderScalePercent = 100;
    private string _filteredModQuery = "\0";
    private string _filteredCatalogQuery = "\0";
    private string _cachedClockText = "--:--";
    private string _cachedSessionText = "Сесія 00m";
    private string _cachedTelemetryText = "FPS -- • -- ms • RAM --";
    private string _cachedRenderScaleText = "Масштаб: 100% • Рендер: native";
    private string _cachedRenderResolutionText = "Рендер: недоступно";
    private string _cachedCatalogCountText = "0 модів у базі";
    private string _launcherLanguageCode = "uk";
    private readonly Dictionary<string, string> _launcherTranslations =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _launcherEnglishTranslations =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _launcherSourceTextKeys =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private string _cachedPresenceSummary = "● Онлайн у Horizon: локальний режим / офлайн";
    private string _cachedInGameSummary = "Presence endpoint не налаштований";
    private string _cachedMultiplayerSummary = "Мультиплеєр: очікування мережевих об'єктів / віддалених гравців";
    private string _cachedProtectionSummary = "Захист: очікування";
    private string _cachedOnlineModeSummary = "Режим Середнє • адаптивне згладжування мережі";
    private string _cachedRemoteTransportSummary = "Зовнішній транспорт: 0 • захищених Rigidbody: 0";
    private string _cachedAntiJitterSummary = "Anti-Jitter / Anti-Teleport: очікування";
    private string _cachedAntiExplodeSummary = "Anti-Explode / Attachment Guard: очікування";
    private HorizonOnlineStatus? _cachedOnlineStatus;
    private bool _cachedPresenceConfigured;
    private bool _cachedPresenceOnline;
    private int _cachedPresenceCount;
    private int _cachedInGameCount;

    private OverlayTab _tab = OverlayTab.MyMods;
    private Rect _window;
    private string _modSearch = string.Empty;
    private string _catalogSearch = string.Empty;
    private Vector2 _contentScrollPos;
    private string _notes = string.Empty;
    private string _lastPersistedNotes = string.Empty;
    private string _operationMessage = string.Empty;
    private string _catalogMessage = string.Empty;
    private bool _catalogLoading;
    private bool _operationBusy;
    private float _fps = 60f;
    private float _sessionSeconds;
    private float _legacyGuiReadyAt;
    private float _statusFallbackAt;
    private float _nextPluginToastAt;
    private bool _pluginStatusCheckStarted;
    private bool _embeddedLegacyLoaderStarted;
    private bool _embeddedLegacyAssemblyScanRunning;
    private bool _embeddedLegacyRuntimeOwnerClaimed;
    private bool _legacyCoreBootstrapProbePending;
    private int _legacyCoreBootstrapProbeFrame = -1;
    private float _legacyCoreBootstrapDeadline;
    private bool _pendingLegacyModStart;
    private int _pendingLegacyModStartFrame = -1;
    private bool _embeddedLegacyLoaderBootstrapComplete;
    private bool _embeddedLegacySubsystemsInitialized;
    private bool _tldLoaderBootstrapped;
    private bool _embeddedLegacyWorldStarted;
    private bool _legacyGameModeConfigured;
    private int _legacyStartupProbeFrame = -1;
    private bool _legacyStartupProbeReady;
    private Type? _legacyPlayerControllerType;
    private bool _legacyPlayerControllerTypeResolved;
    private float _nextLegacyPlayerControllerProbeAt;
    private bool _cachedLegacyPlayerControllerPresent;
    private float _nextLegacyStartupProbeLogAt;
    private float _nextEmbeddedLegacyDatabaseWaitLogAt;
    private int _lastEmbeddedLegacySaveFrame = -1;
    private bool _compatibilityEmulatorEnabled = true;
    private bool _horizonCoreRuntimeDetected;
    private bool _legacyDependencyResolverRegistered;
    private readonly HashSet<string> _legacyModAssemblyDirectories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private Type? _tldLoaderLoaderType;
    private object? _tldLoaderLoaderInstance;
    private GameObject? _tldLoaderLoaderHost;
    private GameObject? _tldLoaderSubsystemHost;
    private object? _tldLoaderHarmony;
    private static HorizonOverlayBehaviour? _activeLegacyOverlay;
    private readonly HashSet<int> _embeddedLegacySceneHandles = new HashSet<int>();
    private readonly Dictionary<string, string> _embeddedLegacyBundlePathCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly object _embeddedLegacyBundleCacheLock = new object();
    private AssetBundle? _tldLoaderCoreAssetBundle;
    private AssetBundle? _tldLoaderSettingsAssetBundle;
    private GUISkin? _tldLoaderGuiSkin;
    private Assembly? _tldLoaderAssembly;
    private Type? _tldLoaderModType;
    private readonly List<LegacyTldModRuntime> _embeddedLegacyMods = new List<LegacyTldModRuntime>();
    private readonly HashSet<string> _legacyConfigPreparationKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _legacyConfigPreparationPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _multiToolConfigMirrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _embeddedLegacyModDlls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _legacyModErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _legacyGuiErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<MethodBase> _legacyLifecyclePatchMethods = new HashSet<MethodBase>();
    private readonly HashSet<string> _legacySubsystemDiagnosticKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _multiToolHarmonyErrorKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private bool _multiToolUiHarmonyInstalled;
    private bool _multiToolBootstrapped;
    private bool _multiToolConfigSeeded;
    private int _legacyExplicitCallbackDepth;
    private const BindingFlags LegacyModMethodBindingFlags =
        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
    private const float PluginToastLifetime = 7.2f;

    private Texture2D? _windowTexture;
    private Texture2D? _panelBgTex;
    private Texture2D? _cardTexture;
    private Texture2D? _buttonNormal;
    private Texture2D? _buttonHover;
    private Texture2D? _buttonActive;
    private Texture2D? _accentButton;
    private Texture2D? _accentHover;
    private Texture2D? _accentActive;
    private Texture2D? _dangerButton;
    private Texture2D? _dangerHover;
    private Texture2D? _dangerActive;
    private Texture2D? _inputTexture;
    private Texture2D? _tabSelectedTexture;
    private Texture2D? _toggleOffTexture;
    private Texture2D? _toggleOnTexture;
    private Texture2D? _toggleKnobTexture;
    private GUIStyle? _toggleTextStyle;
    private float _compatibilityToggleVisual;
    private float _horizonOnlineToggleVisual;

    private GUIStyle? _windowStyle;
    private GUIStyle? _logoStyle;
    private GUIStyle? _clockStyle;
    private GUIStyle? _sessionStyle;
    private GUIStyle? _fpsStyle;
    private GUIStyle? _tabStyle;
    private GUIStyle? _tabSelectedStyle;
    private GUIStyle? _buttonStyle;
    private GUIStyle? _accentButtonStyle;
    private GUIStyle? _dangerButtonStyle;
    private GUIStyle? _disabledButtonStyle;
    private GUIStyle? _inputStyle;
    private GUIStyle? _wideVerticalScrollbarStyle;
    private GUIStyle? _placeholderStyle;
    private GUIStyle? _footerStatusStyle;
    private GUIStyle? _notesStyle;
    private GUIStyle? _cardStyle;
    private GUIStyle? _titleStyle;
    private GUIStyle? _bodyStyle;
    private GUIStyle? _mutedStyle;
    private GUIStyle? _statusStyle;
    private GUIStyle? _errorStyle;
    private GUIStyle? _closeStyle;
    private GUIContent? _footerStatusContent;

    private enum OverlayTab
    {
        MyMods,
        Catalog,
        Notes,
        Optimization,
        HorizonOnline,
        LegacyBugfixes,
        CreatorStudio
    }

    internal void Initialize(ManualLogSource logger)
    {
        _logger = logger;
        _activeLegacyOverlay = this;
        LoadLauncherLanguageSettings();
        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName ??
                       AppDomain.CurrentDomain.BaseDirectory;
        var bepinExRoot = Directory.GetParent(Paths.PluginPath)?.FullName;
        _legacyHarmonyResolver = new LegacyHarmonyAssemblyResolver(
            message => _logger?.LogDebug("HorizonLoader: " + message));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(gameRoot, "BepInEx", "core"));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(gameRoot, "BepInEx", "plugins"));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(gameRoot, "HorizonCore"));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(gameRoot, "HorizonMods", "plugins"));
        _legacyHarmonyResolver.AddSearchRoot(Path.Combine(Application.dataPath, "Managed"));
        _legacyHarmonyResolver.AddSearchRoot(GetLegacyTldModsDirectory());
        if (!string.IsNullOrWhiteSpace(bepinExRoot))
            _legacyHarmonyResolver.AddSearchRoot(Path.Combine(bepinExRoot, "core"));
        AppDomain.CurrentDomain.AssemblyResolve += ResolveLegacyModDependency;
        _legacyDependencyResolverRegistered = true;
        _compatibilityEmulatorEnabled = LoadCompatibilityEmulatorSetting();
        _legacyGameModeConfigured = LoadLegacyGameModeSetting();
        _horizonCoreRuntimeDetected = IsHorizonCoreRuntimeLoaded();
        if (_legacyGameModeConfigured)
            _logger?.LogInfo("HorizonLoader: config.json requests 2023 Legacy; classic loader auto-start is enabled.");
        _coreStatusPollStartedUtc = DateTimeOffset.UtcNow;
        _optimizer = new HorizonOptimizer(
            message => _logger?.LogInfo("HorizonLoader optimizer: " + message),
            applySettings: !_horizonCoreRuntimeDetected);
        _renderScaler = HorizonRenderScaler.Ensure();
        _horizonOnline = new HorizonOnlineModule();
        _legacyBugfixes = new HorizonLegacyBugfixesProxy();
        InitializeCreatorStudio();
        _legacyBugfixes.Refresh();
        _cachedLegacyBugfixesStatus = _legacyBugfixes.Status;
        _onlinePresence = new OnlinePresenceService("game");
        _onlinePresence.Start();
        EnsureWindowPosition();
        RefreshMods();
        _notes = LoadNotes();
        _lastPersistedNotes = _notes;

        Application.logMessageReceived += OnUnityLogMessage;
        SceneManager.sceneLoaded += OnSceneLoaded;
        _legacyGuiReadyAt = Time.unscaledTime + 2f;
        _statusFallbackAt = Time.unscaledTime + 8f;

        // Do not use a coroutine for the legacy bootstrap hand-off. The overlay
        // host is a permanent DontDestroyOnLoad object, so Update() is the
        // authoritative frame boundary for starting the embedded loader.
        if (_legacyGameModeConfigured)
        {
            _legacyCoreBootstrapProbePending = true;
            _legacyCoreBootstrapProbeFrame = Time.frameCount;
            _legacyCoreBootstrapDeadline = Time.unscaledTime + 30f;
        }

        _ = LoadCatalogInBackground(false);
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        try
        {
            var multiToolAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly =>
                    string.Equals(
                        assembly.GetName().Name,
                        "M-ultiTool",
                        StringComparison.OrdinalIgnoreCase) ||
                    (assembly.GetName().Name ?? string.Empty)
                        .IndexOf("MultiTool", StringComparison.OrdinalIgnoreCase) >= 0);

            if (multiToolAssembly is not null)
                EnsureMultiToolF1MenuState(multiToolAssembly);

            if (_optimizer?.Enabled == true)
                ApplyImmediateOptimizationSettings();
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: M-ultiTool F1 scene-state refresh skipped: " +
                UnwrapLegacyException(ex).Message);
        }

        if (!_horizonCoreRuntimeDetected &&
            !_embeddedLegacyAssemblyScanRunning &&
            scene.IsValid() &&
            scene.isLoaded &&
            _embeddedLegacyMods.Count > 0 &&
            _embeddedLegacySceneHandles.Add(scene.handle))
            InvokeEmbeddedLegacySceneCallbacks(scene.buildIndex, scene.name);

        if (_pluginStatusCheckStarted)
            return;

        var sceneName = scene.name ?? string.Empty;
        if (scene.buildIndex == 0 ||
            sceneName.IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            _embeddedLegacyWorldStarted = false;
            StartPluginStatusCheck();
        }
    }

    private void StartPluginStatusCheck()
    {
        if (_pluginStatusCheckStarted)
            return;

        _pluginStatusCheckStarted = true;
        StartCoroutine(ShowPluginStatusesAfterMenu());
    }

    private IEnumerator ShowPluginStatusesAfterMenu()
    {
        // Let BepInEx finish the plugin chain and give the game its main-menu
        // initialization window before evaluating Awake/initialization errors.
        yield return new WaitForSecondsRealtime(4.5f);

        // HorizonCore loads legacy DLLs and then runs the menu/world callbacks
        // across frames. Do not snapshot status.json halfway through that pass.
        if (_horizonCoreRuntimeDetected)
        {
            var deadline = Time.unscaledTime + 30f;
            while (Time.unscaledTime < deadline && IsHorizonCoreLegacyProgressPending())
                yield return null;
        }

        QueuePluginStatuses();
    }

    private bool IsHorizonCoreLegacyProgressPending()
    {
        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrWhiteSpace(gameRoot))
            return false;

        var progressPath = Path.Combine(gameRoot, "HorizonCore", "progress.json");
        if (!File.Exists(progressPath))
            return false;

        try
        {
            using var stream = new FileStream(
                progressPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var serializer = new DataContractJsonSerializer(typeof(HorizonCoreProgressEntry));
            var progress = serializer.ReadObject(stream) as HorizonCoreProgressEntry;
            return progress is not null &&
                   progress.Total > 0 &&
                   !progress.IsComplete &&
                   progress.TimestampUtc >= _coreStatusPollStartedUtc.AddMinutes(-1) &&
                   DateTimeOffset.UtcNow - progress.TimestampUtc < TimeSpan.FromMinutes(2);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: could not wait for HorizonCore progress: " + ex.Message);
            return false;
        }
    }

    private void OnUnityLogMessage(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception)
            return;

        var combined = (condition ?? string.Empty) + "\n" + (stackTrace ?? string.Empty);
        lock (_pluginErrorLock)
        {
            if (_capturedPluginErrors.Count >= 80)
                _capturedPluginErrors.RemoveAt(0);

            _capturedPluginErrors.Add(combined);
        }
    }

    private List<string> ReadBepInExErrorBlocks()
    {
        var blocks = new List<string>();
        try
        {
            var bepinExDirectory = Directory.GetParent(Paths.PluginPath)?.FullName;
            if (string.IsNullOrWhiteSpace(bepinExDirectory))
                return blocks;

            var logPath = Path.Combine(bepinExDirectory, "LogOutput.log");
            if (!File.Exists(logPath) ||
                DateTime.UtcNow - File.GetLastWriteTimeUtc(logPath) > TimeSpan.FromMinutes(2))
                return blocks;

            using (var stream = new FileStream(
                logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                const int maxLogBytes = 2 * 1024 * 1024;
                var byteCount = (int)Math.Min(stream.Length, maxLogBytes);
                stream.Position = Math.Max(0L, stream.Length - byteCount);
                var buffer = new byte[byteCount];
                var totalRead = 0;
                while (totalRead < buffer.Length)
                {
                    var read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                    if (read <= 0) break;
                    totalRead += read;
                }

                var lines = Encoding.UTF8.GetString(buffer, 0, totalRead)
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);

                for (var i = 0; i < lines.Length; i++)
                {
                    var line = lines[i];
                    // A [Info] line in LogOutput.log is a status record, not a failure.
                    if (IsBepInExInfoLine(line))
                        continue;

                    var isBepInExErrorLine =
                        line.IndexOf("[Error", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        line.IndexOf("BepInEx", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!isBepInExErrorLine &&
                        line.IndexOf("Error", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("Failed", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("Could not load", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("Missing", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("dependenc", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("not loaded", StringComparison.OrdinalIgnoreCase) < 0 &&
                        line.IndexOf("incompatib", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    var start = Math.Max(0, i - 2);
                    var end = Math.Min(lines.Length, i + 13);
                    var context = lines.Skip(start).Take(end - start)
                        .Where(contextLine => !IsBepInExInfoLine(contextLine));
                    blocks.Add(string.Join("\n", context));
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: could not inspect BepInEx LogOutput.log: " + ex.Message);
        }

        return blocks;
    }

    private void QueuePluginStatuses()
    {
        List<string> errors;
        lock (_pluginErrorLock)
            errors = new List<string>(_capturedPluginErrors);
        errors.AddRange(ReadBepInExErrorBlocks());

        // BepInEx 5 records dependency, incompatibility and chainloader failures
        // here even when a rejected DLL never receives a PluginInfo instance.
        try
        {
            foreach (var dependencyError in Chainloader.DependencyErrors)
            {
                if (!string.IsNullOrWhiteSpace(dependencyError))
                    errors.Add(dependencyError);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: could not inspect BepInEx dependency errors: " + ex.Message);
        }

        errors = errors
            .Where(error => !string.IsNullOrWhiteSpace(error))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var statuses = new Dictionary<string, ModStatusResult>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var info in Chainloader.PluginInfos.Values)
            {
                var guid = info.Metadata.GUID ?? string.Empty;
                if (guid.Equals("m11735394-beep.horizonloader.ingame", StringComparison.OrdinalIgnoreCase))
                    continue;

                var name = string.IsNullOrWhiteSpace(info.Metadata.Name) ? guid : info.Metadata.Name;
                if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name))
                    continue;

                var failure = FindPluginFailure(info, errors);
                var success = string.IsNullOrWhiteSpace(failure);
                statuses[name] = new ModStatusResult(
                    name,
                    success,
                    success
                        ? "BepInEx ініціалізував плагін без зафіксованих винятків."
                        : FitToastDetail(failure!));
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: plugin status scan failed: " + ex.Message);
        }

        // Read explicit TLDLoader startup records before the generic installed-DLL scan.
        QueueLegacyModStatuses(seenNames, statuses);

        // Also surface initialization errors for installed DLLs rejected before
        // BepInEx can create a PluginInfo entry.
        foreach (var mod in _mods)
        {
            if (!mod.Enabled)
                continue;

            var name = Path.GetFileNameWithoutExtension(mod.Path);
            if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name))
                continue;

            string? matchingError = null;
            foreach (var error in errors)
            {
                if (ErrorReferencesPlugin(error, name))
                {
                    matchingError = error;
                    break;
                }
            }

            if (!string.IsNullOrWhiteSpace(matchingError))
                statuses[name] = new ModStatusResult(name, false, FitToastDetail(matchingError!));
        }

        QueueHorizonCoreStatuses(seenNames, statuses);
        if (statuses.Count > 0)
        {
            var ordered = statuses.Values
                .OrderBy(status => status.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            StartCoroutine(ShowModStatusSummary(ordered));
        }
        else
        {
            CompleteModProgressToast(0, 0);
        }
    }

    private string GetHorizonCoreLegacyRuntimeStatus()
    {
        if (Time.unscaledTime < _nextCoreRuntimeStatusRefreshAt)
            return _cachedCoreRuntimeStatus;

        _nextCoreRuntimeStatusRefreshAt = Time.unscaledTime + 0.5f;
        try
        {
            if (_coreRuntimeStatusProperty is null)
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .FirstOrDefault(candidate =>
                    {
                        try { return string.Equals(candidate.GetName().Name, "HorizonCore.Runtime", StringComparison.OrdinalIgnoreCase); }
                        catch { return false; }
                    });
                var type = assembly?.GetType("HorizonCompatibility.HorizonCorePlugin", false);
                _coreRuntimeStatusProperty = type?.GetProperty("LegacyRuntimeStatus", BindingFlags.Public | BindingFlags.Static);
            }

            if (_coreRuntimeStatusProperty is not null)
                _cachedCoreRuntimeStatus = _coreRuntimeStatusProperty.GetValue(null)?.ToString() ?? "Unavailable";
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: cached HorizonCore status refresh failed: " + ex.Message);
            _cachedCoreRuntimeStatus = "Unavailable";
        }

        return _cachedCoreRuntimeStatus;
    }

    private bool IsHorizonCoreRuntimeLoaded()
    {
        try
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
            {
                try
                {
                    return string.Equals(
                        assembly.GetName().Name,
                        "HorizonCore.Runtime",
                        StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });
        }
        catch
        {
            return false;
        }
    }

    private void QueueHorizonCoreStatuses(
        HashSet<string> seenNames,
        Dictionary<string, ModStatusResult> statuses)
    {
        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrWhiteSpace(gameRoot))
            return;

        var statusPath = Path.Combine(gameRoot, "HorizonCore", "status.json");
        if (!File.Exists(statusPath))
            return;

        try
        {
            using var stream = new FileStream(
                statusPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var serializer = new DataContractJsonSerializer(typeof(List<HorizonCoreStatusEntry>));
            var entries = serializer.ReadObject(stream) as List<HorizonCoreStatusEntry>;
            if (entries is null)
                return;

            foreach (var entry in entries.OrderBy(item => item.TimestampUtc))
            {
                var name = string.IsNullOrWhiteSpace(entry.Id) ? "HorizonCore" : entry.Id;
                if (!seenNames.Add(name))
                    continue;

                statuses[name] = new ModStatusResult(name, entry.Success, FitToastDetail(entry.Message));
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: HorizonCore status read failed: " + ex.Message);
        }
    }

    private void QueueLegacyModStatuses(
        HashSet<string> seenNames,
        Dictionary<string, ModStatusResult> statuses)
    {
        var root = GetLegacyTldModsDirectory();
        if (!Directory.Exists(root))
            return;

        var lines = ReadLegacyLoaderLogLines();
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
                .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                               path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return;
        }

        foreach (var path in files)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var isEmbeddedMod = _embeddedLegacyMods.Any(mod =>
                string.Equals(mod.AssemblyName, name, StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(name) || !seenNames.Add(name))
                continue;

            string? latestStatusLine = null;
            var latestStatusLineIndex = -1;
            var latestStatusSucceeded = false;
            for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
            {
                var line = lines[lineIndex];
                if (line.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;

                if (IsBepInExInfoLine(line))
                {
                    if (IsLegacyModStartedInfoLine(line) ||
                        ContainsAny(line, "loaded", "loading complete", "initialized", "initialised", "registered", "success"))
                    {
                        latestStatusLine = line;
                        latestStatusLineIndex = lineIndex;
                        latestStatusSucceeded = true;
                    }

                    continue;
                }

                if (IsLegacyModFailureLine(line))
                {
                    latestStatusLine = line;
                    latestStatusLineIndex = lineIndex;
                    latestStatusSucceeded = false;
                }
                else if (ContainsAny(line, "loaded", "loading complete", "initialized", "initialised", "registered", "success"))
                {
                    latestStatusLine = line;
                    latestStatusLineIndex = lineIndex;
                    latestStatusSucceeded = true;
                }
            }

            if (latestStatusLine is not null)
            {
                statuses[name] = new ModStatusResult(
                    name,
                    latestStatusSucceeded,
                    latestStatusSucceeded
                        ? FitToastDetail(latestStatusLine)
                        : FormatLegacyModFailureDetail(lines, latestStatusLineIndex));
            }
            else if (isEmbeddedMod)
            {
                statuses[name] = new ModStatusResult(
                    name,
                    true,
                    "Класичний TLDLoader.Mod запущено вбудованим runtime.");
            }
            // Unknown status is not a warning or an error; omit it from the summary.
        }
    }

    private IEnumerator ShowModStatusSummary(List<ModStatusResult> statuses)
    {
        if (statuses.Count == 0)
            yield break;

        var successfulNames = new List<string>();
        var total = statuses.Count;
        var succeeded = 0;
        UpdateModProgressToast("Перевірка модів", 0, total, "Підрахунок результатів...");

        for (var i = 0; i < total; i++)
        {
            var status = statuses[i];
            UpdateModProgressToast("Перевірка модів", i + 1, total, status.Name);
            if (status.Success)
            {
                succeeded++;
                successfulNames.Add(status.Name);
            }
            else
            {
                QueueModFailure(status.Name, status.Detail);
            }

            yield return new WaitForSecondsRealtime(0.06f);
        }

        CompleteModProgressToast(succeeded, total, successfulNames,
            succeeded == total ? "Перевірка завершена без помилок." : "Помилки винесено в окремі сповіщення та список модів у меню (M).");
    }

    private static string GetLegacyTldModsDirectory()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "TheLongDrive",
            "Mods");
    }

    private static string GetCompatibilityConfigPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "config.json");
    }

    private void LoadLauncherLanguageSettings()
    {
        try
        {
            var root = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader");
            LoadLauncherTranslationSources(root);
            var configPath = Path.Combine(root, "config.json");
            if (File.Exists(configPath))
            {
                var configJson = File.ReadAllText(configPath);
                var languageMatch = Regex.Match(
                    configJson,
                    "\"(?:Language|language)\"\\s*:\\s*\"(?<code>[a-zA-Z]{2,3}(?:-[a-zA-Z0-9]{2,8})?)\"",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (languageMatch.Success)
                {
                    var code = languageMatch.Groups["code"].Value.Replace('_', '-').ToLowerInvariant();
                    if (code.Length <= 35 &&
                        Regex.IsMatch(code, "^[a-z]{2,3}(-[a-z0-9]{2,8})*\\z"))
                        _launcherLanguageCode = code;
                }
            }

            var localePath = Path.Combine(root, "locales", _launcherLanguageCode + ".json");
            var expectedCode = _launcherLanguageCode;
            if (!File.Exists(localePath))
            {
                localePath = Path.Combine(root, "locales", "en.json");
                expectedCode = "en";
            }

            var package = ReadLauncherLanguagePackage(localePath);
            if (package == null ||
                !string.Equals(package.Code, expectedCode, StringComparison.OrdinalIgnoreCase) ||
                package.Translations == null ||
                package.Translations.Count < 60)
                return;

            _launcherTranslations.Clear();
            foreach (var translation in package.Translations)
                if (!string.IsNullOrWhiteSpace(translation.Key) && translation.Value != null)
                    _launcherTranslations[translation.Key] = translation.Value;

            _logger?.LogInfo(
                "HorizonLoader overlay: loaded language pack " + package.Code +
                " (" + _launcherTranslations.Count + " keys) from the launcher cache.");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader overlay: language pack load failed; fallback text will be used: " + ex.Message);
        }
    }

    private void LoadLauncherTranslationSources(string root)
    {
        _launcherEnglishTranslations.Clear();
        _launcherSourceTextKeys.Clear();

        foreach (var code in new[] { "uk", "en" })
        {
            var package = ReadLauncherLanguagePackage(Path.Combine(root, "locales", code + ".json"));
            if (package?.Translations == null)
                continue;

            foreach (var translation in package.Translations)
            {
                if (string.IsNullOrWhiteSpace(translation.Key) ||
                    string.IsNullOrWhiteSpace(translation.Value))
                    continue;

                if (string.Equals(code, "en", StringComparison.Ordinal))
                    _launcherEnglishTranslations[translation.Key] = translation.Value;

                var sourceText = translation.Key.StartsWith("literal:", StringComparison.OrdinalIgnoreCase)
                    ? translation.Key.Substring("literal:".Length)
                    : translation.Value;
                if (!_launcherSourceTextKeys.ContainsKey(sourceText))
                    _launcherSourceTextKeys[sourceText] = translation.Key;
            }
        }
    }

    private static LauncherLanguagePackage? ReadLauncherLanguagePackage(string path)
    {
        if (!File.Exists(path))
            return null;

        using (var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete))
        {
            var serializer = new DataContractJsonSerializer(
                typeof(LauncherLanguagePackage),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            return serializer.ReadObject(stream) as LauncherLanguagePackage;
        }
    }

    private string TranslateOverlayText(string key, string fallback)
    {
        if (_launcherTranslations.TryGetValue(key, out var translated) &&
            !string.IsNullOrWhiteSpace(translated))
            return translated;
        if (_launcherEnglishTranslations.TryGetValue(key, out var english) &&
            !string.IsNullOrWhiteSpace(english))
            return english;
        return fallback;
    }

    private string TranslateOverlayText(string fallback)
    {
        return _launcherSourceTextKeys.TryGetValue(fallback, out var key)
            ? TranslateOverlayText(key, fallback)
            : fallback;
    }

    private void OverlayGUILayoutLabel(string text) =>
        GUILayout.Label(TranslateOverlayText(text));

    private void OverlayGUILayoutLabel(string text, GUIStyle? style, params GUILayoutOption[] options) =>
        GUILayout.Label(TranslateOverlayText(text), style!, options);

    private bool OverlayGUILayoutButton(string text, GUIStyle? style, params GUILayoutOption[] options) =>
        GUILayout.Button(TranslateOverlayText(text), style!, options);

    private bool OverlayGUILayoutButton(string text, params GUILayoutOption[] options) =>
        GUILayout.Button(TranslateOverlayText(text), options);

    private bool OverlayGUILayoutToggle(bool value, string text) =>
        GUILayout.Toggle(value, TranslateOverlayText(text));

    private bool OverlayGUILayoutToggle(
        bool value,
        string text,
        GUIStyle? style,
        params GUILayoutOption[] options) =>
        GUILayout.Toggle(value, TranslateOverlayText(text), style!, options);

    private void OverlayGUILabel(Rect rect, string text, GUIStyle? style) =>
        GUI.Label(rect, TranslateOverlayText(text), style!);

    private void OverlayGUILabel(Rect rect, GUIContent content, GUIStyle? style) =>
        GUI.Label(
            rect,
            new GUIContent(TranslateOverlayText(content.text), content.image, content.tooltip),
            style!);

    private bool OverlayGUIButton(Rect rect, string text, GUIStyle? style) =>
        GUI.Button(rect, TranslateOverlayText(text), style!);

    private bool OverlayGUIButton(Rect rect, GUIContent content, GUIStyle? style) =>
        GUI.Button(
            rect,
            new GUIContent(TranslateOverlayText(content.text), content.image, content.tooltip),
            style!);

    [DataContract]
    private sealed class LauncherLanguagePackage
    {
        [DataMember(Name = "code")]
        public string Code = string.Empty;

        [DataMember(Name = "translations")]
        public Dictionary<string, string> Translations = new Dictionary<string, string>();
    }

    private bool LoadCompatibilityEmulatorSetting()
    {
        try
        {
            var path = GetCompatibilityConfigPath();
            if (!File.Exists(path))
                return true;

            var json = File.ReadAllText(path);
            var match = Regex.Match(
                json,
                "\"EnableLegacyCompatibilityEmulator\"\\s*:\\s*(true|false)",
                RegexOptions.IgnoreCase);
            return !match.Success || bool.Parse(match.Groups[1].Value);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: compatibility setting read failed; using enabled default: " + ex.Message);
            return true;
        }
    }

    private bool LoadLegacyGameModeSetting()
    {
        try
        {
            var path = GetCompatibilityConfigPath();
            if (!File.Exists(path))
                return false;

            var json = File.ReadAllText(path);
            var match = Regex.Match(
                json,
                "\"(?:TargetGameVersion|targetGameVersion|target_game_version)\"\\s*:\\s*\"(?<value>[^\"]*)\"",
                RegexOptions.IgnoreCase);
            if (!match.Success)
                return false;

            var value = match.Groups["value"].Value;
            return value.IndexOf("2023", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   value.IndexOf("legacy", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: legacy game mode read failed: " + ex.Message);
            return false;
        }
    }

    private void SaveCompatibilityEmulatorSetting()
    {
        try
        {
            var path = GetCompatibilityConfigPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var json = File.Exists(path) ? File.ReadAllText(path) : "{}";
            var value = _compatibilityEmulatorEnabled ? "true" : "false";
            var pattern = "(\"EnableLegacyCompatibilityEmulator\"\\s*:\\s*)(true|false)";
            if (Regex.IsMatch(json, pattern, RegexOptions.IgnoreCase))
            {
                json = Regex.Replace(
                    json,
                    pattern,
                    match => match.Groups[1].Value + value,
                    RegexOptions.IgnoreCase);
            }
            else
            {
                var closingBrace = json.LastIndexOf('}');
                if (closingBrace < 0)
                    json = "{\"EnableLegacyCompatibilityEmulator\":" + value + "}";
                else
                {
                    var before = json.Substring(0, closingBrace);
                    var openingBrace = before.IndexOf('{');
                    var hasProperties = openingBrace >= 0 &&
                        before.Substring(openingBrace + 1).Trim().Length > 0;
                    json = before + (hasProperties ? "," : string.Empty) +
                        "\"EnableLegacyCompatibilityEmulator\":" + value +
                        json.Substring(closingBrace);
                }
            }

            File.WriteAllText(path, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: compatibility setting save failed: " + ex.Message);
        }
    }

    private bool ShouldUseLegacyCompatibilityEmulator()
    {
        if (!_compatibilityEmulatorEnabled)
            return false;

        if (LegacyEmulator.Is2024OrNewer(Application.version))
            return true;

        var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly =>
            {
                try { return string.Equals(assembly.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase); }
                catch { return false; }
            });

        return gameAssembly is not null &&
               LegacyEmulator.Is2024OrNewer(gameAssembly.GetName().Version?.ToString());
    }

    private void RegisterLegacyModDependencyDirectory(string dllPath)
    {
        var directory = Path.GetDirectoryName(dllPath);
        if (string.IsNullOrWhiteSpace(directory))
            return;

        _legacyModAssemblyDirectories.Add(directory);
        _legacyHarmonyResolver?.AddSearchRoot(directory);
        if (_legacyDependencyResolverRegistered)
            return;

        AppDomain.CurrentDomain.AssemblyResolve += ResolveLegacyModDependency;
        _legacyDependencyResolverRegistered = true;
    }

    private Assembly? ResolveLegacyModDependency(object? sender, ResolveEventArgs args)
    {
        try
        {
            if (_legacyHarmonyResolver?.Handles(args) == true)
                return _legacyHarmonyResolver.Resolve(args);

            var name = new AssemblyName(args.Name).Name;
            if (string.IsNullOrWhiteSpace(name))
                return null;

            var searchRoots = _legacyModAssemblyDirectories
                .Concat(new[]
                {
                    GetLegacyTldModsDirectory(),
                    Path.Combine(GetLegacyTldModsDirectory(), "References"),
                    Path.Combine(GetLegacyTldModsDirectory(), "Libs"),
                    Path.Combine(GetLegacyTldModsDirectory(), "Assets"),
                    Path.Combine(Directory.GetParent(Paths.PluginPath)?.FullName ?? string.Empty, "core"),
                    Path.Combine(Directory.GetParent(Paths.PluginPath)?.Parent?.FullName ?? string.Empty, "HorizonCore"),
                    Path.Combine(Directory.GetParent(Paths.PluginPath)?.Parent?.FullName ?? string.Empty, "BepInEx", "plugins"),
                    Path.Combine(Application.dataPath, "Managed")
                })
                .Where(Directory.Exists)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var candidateNames = name.Equals("#!AMT", StringComparison.OrdinalIgnoreCase) ||
                                 name.Equals("AMT", StringComparison.OrdinalIgnoreCase)
                ? new[] { "#!AMT.dll", "AMT.dll", "__AMT.dll" }
                : name.Equals("RUNDEN_AI", StringComparison.OrdinalIgnoreCase)
                    ? new[] { "RUNDEN_AI.dll" }
                    : new[] { name + ".dll" };

            foreach (var directory in searchRoots)
            {
                foreach (var candidateName in candidateNames)
                {
                    var candidate = Path.Combine(directory, candidateName);
                    if (File.Exists(candidate))
                    {
                        var resolved = Assembly.LoadFrom(candidate);
                        _logger?.LogDebug(
                            "HorizonLoader: resolved legacy dependency " +
                            name + " from " + candidate + ".");
                        return resolved;
                    }

                    var recursive = Directory.EnumerateFiles(
                        directory,
                        candidateName,
                        SearchOption.AllDirectories).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(recursive))
                    {
                        var resolved = Assembly.LoadFrom(recursive);
                        _logger?.LogDebug(
                            "HorizonLoader: resolved legacy dependency " +
                            name + " from " + recursive + ".");
                        return resolved;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: legacy dependency resolution failed: " + ex.Message);
        }

        return null;
    }

    private static Exception UnwrapLegacyException(Exception ex)
    {
        var current = ex;
        while (current.InnerException is not null)
            current = current.InnerException;
        return current;
    }

    private void LogLegacyException(string context, Exception ex)
    {
        var realEx = UnwrapLegacyException(ex);
        _logger?.LogError(
            "HorizonLoader: " + context + "\n" +
            realEx.ToString());
    }

    private static string GetLegacyExceptionHeadline(Exception ex)
    {
        var realEx = UnwrapLegacyException(ex);
        var message = (realEx.Message ?? string.Empty)
            .Replace("\r", " ")
            .Replace("\n", " ")
            .Trim();

        return message.Length <= 110 ? message : message.Substring(0, 107) + "...";
    }

    private static FieldInfo? FindField(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var flags = BindingFlags.Instance |
                        BindingFlags.Static |
                        BindingFlags.Public |
                        BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly;

            var field = current.GetField(name, flags) ??
                        current.GetFields(flags)
                            .FirstOrDefault(candidate =>
                                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (field is not null)
                return field;
        }

        return null;
    }

    private static PropertyInfo? FindProperty(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var flags = BindingFlags.Instance |
                        BindingFlags.Static |
                        BindingFlags.Public |
                        BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly;

            var property = current.GetProperty(name, flags) ??
                           current.GetProperties(flags)
                               .FirstOrDefault(candidate =>
                                   string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (property is not null)
                return property;
        }

        return null;
    }

    private static bool IsLegacyCollectionMemberName(string memberName) =>
        string.Equals(memberName, "Mods", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(memberName, "LoadedMods", StringComparison.OrdinalIgnoreCase);

    private static bool TrySetMember(
        Type type,
        object? target,
        string memberName,
        object? value)
    {
        try
        {
            var field = FindField(type, memberName);
            if (field is not null)
            {
                if (field.IsInitOnly)
                    return false;

                field.SetValue(target, value);
                return true;
            }

            var property = FindProperty(type, memberName);
            if (property is not null)
            {
                var setter = property.GetSetMethod(true);
                if (setter is not null)
                {
                    setter.Invoke(setter.IsStatic ? null : target, new[] { value });
                    return true;
                }

                var normalizedName = NormalizeLegacyFieldName(memberName);
                foreach (var current in EnumerateTypeHierarchy(type))
                {
                    foreach (var backing in current.GetFields(
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (NormalizeLegacyFieldName(backing.Name) != normalizedName)
                            continue;
                        backing.SetValue(backing.IsStatic ? null : target, value);
                        return true;
                    }
                }

                return false;
            }
        }
        catch
        {
            // The caller will log a useful diagnostic if the member is required.
        }

        return false;
    }

    private static object? GetMemberValue(Type type, object? target, string memberName)
    {
        try
        {
            var field = FindField(type, memberName);
            if (field is not null)
                return field.GetValue(target);

            var property = FindProperty(type, memberName);
            return property?.GetValue(target, null);
        }
        catch
        {
            return null;
        }
    }

    private static object? CreateCollectionForMember(Type memberType)
    {
        try
        {
            if (!memberType.IsAbstract &&
                !memberType.IsInterface &&
                memberType.GetConstructor(Type.EmptyTypes) is not null)
            {
                return Activator.CreateInstance(memberType);
            }

            if (memberType.IsGenericType)
            {
                var definition = memberType.GetGenericTypeDefinition();
                if (definition == typeof(List<>) ||
                    definition == typeof(IList<>) ||
                    definition == typeof(ICollection<>) ||
                    definition == typeof(IEnumerable<>) ||
                    definition == typeof(IReadOnlyList<>) ||
                    definition == typeof(IReadOnlyCollection<>))
                {
                    return Activator.CreateInstance(typeof(List<>).MakeGenericType(memberType.GetGenericArguments()));
                }

                if (definition == typeof(Dictionary<,>) ||
                    definition == typeof(IDictionary<,>) ||
                    definition == typeof(IReadOnlyDictionary<,>))
                {
                    return Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(memberType.GetGenericArguments()));
                }
            }

            if (memberType.IsArray)
                return Array.CreateInstance(memberType.GetElementType()!, 0);

            if (memberType == typeof(IList) ||
                memberType == typeof(ICollection) ||
                memberType == typeof(IEnumerable))
            {
                return new ArrayList();
            }

            if (!memberType.IsAbstract && !memberType.IsInterface)
            {
                try
                {
                    return Activator.CreateInstance(memberType, nonPublic: true);
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return null;
    }
    private object? CreatePreferredLegacyModsCollection(Type memberType)
    {
        var modType = _tldLoaderModType;
        if (modType is null)
            return CreateCollectionForMember(memberType);

        try
        {
            var modListType = typeof(List<>).MakeGenericType(modType);
            if (memberType.IsAssignableFrom(modListType))
                return Activator.CreateInstance(modListType);

            if (memberType.IsGenericType)
            {
                var definition = memberType.GetGenericTypeDefinition();
                var arguments = memberType.GetGenericArguments();
                if (arguments.Length == 1 &&
                    arguments[0] == modType &&
                    (definition == typeof(IList<>) ||
                     definition == typeof(ICollection<>) ||
                     definition == typeof(IEnumerable<>) ||
                     definition == typeof(IReadOnlyList<>) ||
                     definition == typeof(IReadOnlyCollection<>)))
                {
                    return Activator.CreateInstance(modListType);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(
                "HorizonLoader: explicit List<TLDLoader.Mod> construction failed for " +
                memberType.FullName + ".\n" + ex.ToString());
        }

        return CreateCollectionForMember(memberType);
    }


    private static object? EnsureLegacyCollectionMember(Type ownerType, object? ownerInstance, string memberName)
    {
        var field = FindField(ownerType, memberName);
        var property = FindProperty(ownerType, memberName);
        if (field is null && property is null)
            return null;

        var getter = property?.GetGetMethod(true);
        var setter = property?.GetSetMethod(true);
        var isStatic = field?.IsStatic ?? (getter?.IsStatic ?? setter?.IsStatic ?? false);
        var target = isStatic ? null : ownerInstance;
        if (!isStatic && target is null)
            return null;

        Type? memberType = field?.FieldType ?? property?.PropertyType;
        if (memberType is null)
            return null;

        object? current = null;
        try
        {
            current = field is not null
                ? field.GetValue(target)
                : property!.GetValue(target, null);
        }
        catch
        {
            // An inaccessible or throwing getter is handled by the backing-field fallback below.
        }

        if (current is not null)
            return current;

        var collection = CreateCollectionForMember(memberType);
        if (collection is null || !memberType.IsAssignableFrom(collection.GetType()))
            return null;

        if (!TrySetLegacyCollectionMember(ownerType, ownerInstance, memberName, collection))
            return null;

        try
        {
            current = field is not null
                ? field.GetValue(target)
                : property!.GetValue(target, null);
        }
        catch { }

        return current ?? collection;
    }

    private static bool TrySetLegacyCollectionMember(
        Type ownerType,
        object? ownerInstance,
        string memberName,
        object value)
    {
        var field = FindField(ownerType, memberName);
        if (field is not null)
        {
            var target = field.IsStatic ? null : ownerInstance;
            if (field.IsStatic || target is not null)
            {
                try
                {
                    if (!field.IsInitOnly || IsLegacyCollectionMemberName(memberName))
                    {
                        field.SetValue(target, value);
                        return true;
                    }
                }
                catch { }
            }
        }

        var property = FindProperty(ownerType, memberName);
        if (property is not null)
        {
            var setter = property.GetSetMethod(true);
            var getter = property.GetGetMethod(true);
            var isStatic = setter?.IsStatic ?? getter?.IsStatic ?? false;
            var target = isStatic ? null : ownerInstance;
            if (isStatic || target is not null)
            {
                if (setter is not null)
                {
                    try
                    {
                        setter.Invoke(target, new[] { value });
                        return true;
                    }
                    catch { }
                }

                var normalizedName = NormalizeLegacyFieldName(memberName);
                foreach (var currentType in EnumerateTypeHierarchy(ownerType))
                {
                    foreach (var backing in currentType.GetFields(
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (backing.IsStatic != isStatic ||
                            NormalizeLegacyFieldName(backing.Name) != normalizedName ||
                            !backing.FieldType.IsInstanceOfType(value))
                            continue;

                        try
                        {
                            backing.SetValue(target, value);
                            return true;
                        }
                        catch { }
                    }
                }
            }
        }

        return false;
    }

    private static object? EnsureModsCollection(Type loaderType, object? loaderInstance) =>
        EnsureLegacyCollectionMember(loaderType, loaderInstance, "Mods");

    private static string NormalizeLegacyFieldName(string value) =>
        new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit)
            .Select(char.ToLowerInvariant)
            .ToArray())
        .Replace("kbackingfield", string.Empty);

    private static IEnumerable<Type> EnumerateTypeHierarchy(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            yield return current;
    }

    private static bool EnsureLegacyMemberInitialized(
        Type ownerType,
        object? ownerInstance,
        string memberName,
        string fallbackPath)
    {
        if (GetMemberValue(ownerType, ownerInstance, memberName) is not null)
            return true;

        var field = FindField(ownerType, memberName);
        var property = FindProperty(ownerType, memberName);
        var memberType = field?.FieldType ?? property?.PropertyType;
        if (memberType is null)
            return false;

        object? value = null;
        if (memberType == typeof(string))
        {
            value = fallbackPath;
        }
        else
        {
            value = CreateCollectionForMember(memberType);
            if (value is null && typeof(ScriptableObject).IsAssignableFrom(memberType))
            {
                try { value = ScriptableObject.CreateInstance(memberType); } catch { }
            }
            if (value is null && !memberType.IsAbstract && !memberType.IsInterface)
            {
                try { value = Activator.CreateInstance(memberType, true); } catch { }
            }
        }

        return value is not null && TrySetMember(ownerType, ownerInstance, memberName, value);
    }

    private static Type? GetMemberType(Type type, string memberName)
    {
        return FindField(type, memberName)?.FieldType ??
               FindProperty(type, memberName)?.PropertyType;
    }

    private static void TrySetStringMember(Type type, object instance, string memberName, string value)
    {
        if (GetMemberType(type, memberName) == typeof(string))
            TrySetMember(type, instance, memberName, value);
    }

    private void PrepareLegacyModInstance(Type modType, object instance, string dllPath)
    {
        var modFolder = Path.GetDirectoryName(dllPath) ?? GetLegacyTldModsDirectory();
        var assemblyName = modType.Assembly.GetName();
        var fileId = Path.GetFileNameWithoutExtension(dllPath);

        var id = GetMemberValue(modType, instance, "ID")?.ToString();
        if (string.IsNullOrWhiteSpace(id))
            id = GetLegacyModMetadataValue(modType, "ID", "Id", "Guid", "GUID", "Identifier");
        if (string.IsNullOrWhiteSpace(id))
            id = fileId;
        if (string.IsNullOrWhiteSpace(id))
            id = assemblyName.Name ?? modType.Name;

        var modsRoot = GetLegacyTldModsDirectory();
        var modSettingsFolder = PrepareLegacyModConfigPaths(
            modType,
            instance,
            dllPath,
            id!,
            assemblyName.Name);
        var assetsFolder = Path.Combine(modsRoot, "Assets", SanitizeLegacyAssetFolderName(id!));
        var configFolder = Path.Combine(modsRoot, "Config");
        Directory.CreateDirectory(assetsFolder);
        Directory.CreateDirectory(configFolder);
        var resolvedAssetsFolder = ResolveLegacyModAssetsFolder(modType, instance, id!);
        if (!string.Equals(
            Path.GetFullPath(resolvedAssetsFolder),
            Path.GetFullPath(assetsFolder),
            StringComparison.OrdinalIgnoreCase))
            CopyLegacyAssetFiles(resolvedAssetsFolder, assetsFolder, false);
        var mirroredAssetCount = MirrorLegacyModAssets(modFolder, fileId, id!, assetsFolder);
        _logger?.LogInfo(
            "HorizonLoader: legacy assets prepared for " + fileId +
            "; folder=" + assetsFolder +
            "; mirrored files=" + mirroredAssetCount.ToString(CultureInfo.InvariantCulture) + ".");

        var name = GetLegacyModMetadataValue(modType, "Name", "ModName") ??
                   modType.Assembly.GetCustomAttributes(typeof(AssemblyTitleAttribute), false)
                       .OfType<AssemblyTitleAttribute>()
                       .Select(attribute => attribute.Title)
                       .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                   fileId;
        var version = GetLegacyModMetadataValue(modType, "Version", "ModVersion") ??
                      modType.Assembly.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false)
                          .OfType<AssemblyInformationalVersionAttribute>()
                          .Select(attribute => attribute.InformationalVersion)
                          .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                      assemblyName.Version?.ToString() ??
                      "1.0.0";
        var author = GetLegacyModMetadataValue(modType, "Author", "Creator") ??
                     modType.Assembly.GetCustomAttributes(typeof(AssemblyCompanyAttribute), false)
                         .OfType<AssemblyCompanyAttribute>()
                         .Select(attribute => attribute.Company)
                         .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ??
                     "Unknown";

        foreach (var memberName in new[] { "ID", "Id", "id", "GUID", "Guid", "guid", "Identifier", "identifier" })
            TrySetLegacyMetadataValue(modType, instance, memberName, id!);
        foreach (var memberName in new[] { "Name", "name", "ModName", "modName" })
            TrySetLegacyMetadataValue(modType, instance, memberName, name);
        foreach (var memberName in new[] { "Version", "version", "ModVersion", "modVersion" })
            TrySetLegacyMetadataValue(modType, instance, memberName, version);
        foreach (var memberName in new[] { "Author", "author", "Creator", "creator" })
            TrySetLegacyMetadataValue(modType, instance, memberName, author);

        foreach (var memberName in new[]
        {
            "ModFolder", "ModPath", "ModDirectory", "Folder", "Path",
            "modFolder", "modPath", "modfolder", "modpath", "folder", "path"
        })
            TrySetStringMember(modType, instance, memberName, modFolder);

        foreach (var memberName in new[]
        {
            "AssetsFolder", "AssetsPath", "AssetsDirectory",
            "assetsFolder", "assetsPath", "assetsDirectory", "assets"
        })
            TrySetStringMember(modType, instance, memberName, assetsFolder);

        // Legacy TLDLoader builds differ in how they expose per-mod config paths.
        // Keep the loader-wide Config root intact, but expose the actual per-mod folder
        // through Mod.ConfigFolder/ConfigPath as well. This is the shape used by several
        // 2023 mods (including M-ultiTool).
        foreach (var memberName in new[]
        {
            "ConfigFolder", "ConfigDirectory", "configFolder", "configDirectory"
        })
            TrySetStringMember(modType, instance, memberName, modSettingsFolder);

        foreach (var memberName in new[] { "ConfigPath", "configPath" })
            TrySetStringMember(
                modType,
                instance,
                memberName,
                Path.Combine(modSettingsFolder, "Config.json"));

        foreach (var memberName in new[]
        {
            "ModSettingsFolder", "SettingsFolder", "SettingsPath",
            "modSettingsFolder", "settingsFolder", "settingsPath"
        })
            TrySetStringMember(modType, instance, memberName, modSettingsFolder);

        EnsureLegacyMemberInitialized(modType, instance, "Settings", modSettingsFolder);
        EnsureLegacyMemberInitialized(modType, instance, "Config", configFolder);

        if (IsMultiToolAssemblyIdentity(assemblyName.Name, id, Path.GetFileNameWithoutExtension(dllPath)))
            EnsureMultiToolBootstrapped(modType.Assembly, instance);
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
                GetLegacyTldModsDirectory(),
                "Config",
                "Mod Settings",
                SanitizeLegacyAssetFolderName(modId));
        }

        _legacyConfigPreparationKeys.Add(preparationKey);
        var modsRoot = GetLegacyTldModsDirectory();
        var configRoot = Path.Combine(modsRoot, "Config");
        var settingsRoot = Path.Combine(configRoot, "Mod Settings");
        Directory.CreateDirectory(modsRoot);
        Directory.CreateDirectory(configRoot);
        Directory.CreateDirectory(settingsRoot);

        var modFolder = Path.GetDirectoryName(dllPath) ?? modsRoot;
        var fileId = Path.GetFileNameWithoutExtension(dllPath);
        var idCandidates = new[]
        {
            modId,
            fileId,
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

        var destination = Path.Combine(settingsRoot, SanitizeLegacyAssetFolderName(folderName));
        if (!Directory.Exists(destination) && !string.IsNullOrWhiteSpace(source))
        {
            var sourceFolderName = Path.GetFileName(source);
            if (!string.IsNullOrWhiteSpace(sourceFolderName))
                folderName = sourceFolderName;
            destination = Path.Combine(settingsRoot, SanitizeLegacyAssetFolderName(folderName));
        }

        Directory.CreateDirectory(destination);
        _legacyConfigPreparationPaths[preparationKey] = destination;
        var copied = source is null ? 0 : CopyLegacyConfigDefaults(source, destination);

        _logger?.LogInfo(
            "HorizonLoader: legacy per-mod config path prepared: mod=" +
            (modType.FullName ?? modType.Name) +
            "; ID=" + modId +
            "; DLL=" + dllPath +
            "; settings=" + destination +
            "; sourceDefaults=" + (source ?? "not found") +
            "; copiedDefaults=" + copied.ToString(CultureInfo.InvariantCulture) + ".");

        // Some historical TLDLoader packages use a slightly different spelling
        // for the same mod folder. Materialize both spellings so Directory.Exists(...)
        // succeeds regardless of which identity the DLL uses.
        EnsureLegacyConfigPathVariant(
            configRoot,
            settingsRoot,
            destination,
            idCandidates);

        if (idCandidates.Any(IsMultiToolIdentity))
            EnsureMultiToolConfigMirrors(dllPath, source, destination);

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

    private void EnsureLegacyConfigPathVariant(
        string configRoot,
        string settingsRoot,
        string primaryFolder,
        IEnumerable<string> idCandidates)
    {
        var names = idCandidates
            .Concat(new[]
            {
                "M-ultiTool",
                "MultiTool",
                "M-ultiTool_v4.0.0",
                "M-ultiTool_v4.0.1"
            })
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var name in names)
        {
            if (NormalizeLegacyModFolderKey(name) != "multitool")
                continue;

            foreach (var folder in new[]
            {
                name,
                "M-ultiTool",
                "MultiTool"
            }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var settingsVariant = Path.Combine(settingsRoot, SanitizeLegacyAssetFolderName(folder));
                Directory.CreateDirectory(settingsVariant);
                EnsureLegacyConfigJson(settingsVariant, primaryFolder);

                // A few legacy releases look directly under Config\\<mod name>
                // rather than Config\\Mod Settings\\<mod name>.
                var configVariant = Path.Combine(configRoot, SanitizeLegacyAssetFolderName(folder));
                Directory.CreateDirectory(configVariant);
                EnsureLegacyConfigJson(configVariant, primaryFolder);
            }

            break;
        }

        EnsureLegacyConfigJson(primaryFolder, null);
    }

    private static void EnsureLegacyConfigJson(string directory, string? sourceFolder)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var destination = Path.Combine(directory, "Config.json");
            if (File.Exists(destination))
                return;

            if (!string.IsNullOrWhiteSpace(sourceFolder))
            {
                var source = Path.Combine(sourceFolder, "Config.json");
                if (File.Exists(source))
                {
                    File.Copy(source, destination, false);
                    return;
                }
            }

            // The file is deliberately minimal: old mods normally populate it with
            // their own settings on first save. Its presence is enough for the legacy
            // loader's path existence checks.
            File.WriteAllText(destination, "{}");
        }
        catch
        {
            // Config materialization is best-effort; the caller still gets the folder.
        }
    }

    private static bool IsMultiToolIdentity(string? value)
    {
        var key = NormalizeLegacyModFolderKey(value);
        return key.Equals("multitool", StringComparison.OrdinalIgnoreCase) ||
               key.StartsWith("multitool", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsMultiToolAssemblyIdentity(params string?[] values)
    {
        return values.Any(IsMultiToolIdentity);
    }

    private static string GetLegacyGameModsDirectory()
    {
        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrWhiteSpace(gameRoot))
            gameRoot = Paths.GameRootPath;
        if (string.IsNullOrWhiteSpace(gameRoot))
            gameRoot = AppDomain.CurrentDomain.BaseDirectory;

        return Path.Combine(gameRoot, "Mods");
    }

    private static bool AreLegacyPathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
        }
    }

    private void EnsureMultiToolConfigMirrors(
        string? dllPath,
        string? preferredSourceFolder,
        string? primaryConfigFolder)
    {
        try
        {
            var mirrorKey = BuildMultiToolMirrorKey(dllPath);
            if (!_multiToolConfigMirrorKeys.Add(mirrorKey))
                return;

            var documentsModsRoot = GetLegacyTldModsDirectory();
            var gameModsRoot = GetLegacyGameModsDirectory();
            var documentsConfigRoot = Path.Combine(documentsModsRoot, "Config");
            var documentsSettingsRoot = Path.Combine(documentsConfigRoot, "Mod Settings");
            var documentsSettingsFolder = Path.Combine(documentsSettingsRoot, "M-ultiTool");
            var documentsDirectFolder = Path.Combine(documentsConfigRoot, "M-ultiTool");
            var gameConfigRoot = Path.Combine(gameModsRoot, "Config");
            var gameSettingsRoot = Path.Combine(gameConfigRoot, "Mod Settings");
            var gameSettingsFolder = Path.Combine(gameSettingsRoot, "M-ultiTool");
            var gameDirectFolder = Path.Combine(gameConfigRoot, "M-ultiTool");

            var modFolder = !string.IsNullOrWhiteSpace(dllPath)
                ? Path.GetDirectoryName(dllPath) ?? documentsModsRoot
                : documentsModsRoot;
            var idCandidates = new[]
            {
                "M-ultiTool",
                "MultiTool",
                !string.IsNullOrWhiteSpace(dllPath) ? Path.GetFileNameWithoutExtension(dllPath) : string.Empty
            };

            var sourceCandidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(preferredSourceFolder))
                sourceCandidates.Add(preferredSourceFolder!);
            if (!string.IsNullOrWhiteSpace(primaryConfigFolder))
                sourceCandidates.Add(primaryConfigFolder!);

            sourceCandidates.AddRange(new[]
            {
                Path.Combine(modFolder, "Config", "Mod Settings", "M-ultiTool"),
                Path.Combine(modFolder, "Config", "Mod Settings", "MultiTool"),
                Path.Combine(modFolder, "Config", "M-ultiTool"),
                Path.Combine(modFolder, "Config", "MultiTool"),
                Path.Combine(modFolder, "M-ultiTool"),
                modFolder
            });

            var source = sourceCandidates
                .Where(path => !string.IsNullOrWhiteSpace(path) &&
                               Directory.Exists(path) &&
                               DirectoryContainsLegacyConfigDefaults(path))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (source is null && Directory.Exists(modFolder))
            {
                source = FindLegacyModConfigDefaultsFolder(
                    modFolder,
                    documentsSettingsRoot,
                    idCandidates,
                    "M-ultiTool");
            }

            Directory.CreateDirectory(documentsModsRoot);
            Directory.CreateDirectory(documentsConfigRoot);
            Directory.CreateDirectory(documentsSettingsRoot);

            if (!string.IsNullOrWhiteSpace(source) &&
                !AreLegacyPathsEqual(source!, documentsSettingsFolder))
            {
                CopyLegacyConfigDefaults(source!, documentsSettingsFolder);
            }

            EnsureLegacyConfigJson(documentsSettingsFolder, source);
            EnsureMultiToolEnglishTranslation(documentsSettingsFolder, source, modFolder);

            var targets = new[]
            {
                documentsDirectFolder,
                gameSettingsFolder,
                gameDirectFolder
            };

            foreach (var target in targets)
            {
                Directory.CreateDirectory(target);
                if (!AreLegacyPathsEqual(documentsSettingsFolder, target))
                    CopyLegacyConfigDefaults(documentsSettingsFolder, target);

                EnsureLegacyConfigJson(target, documentsSettingsFolder);
                EnsureMultiToolEnglishTranslation(target, documentsSettingsFolder);
            }

            _logger?.LogInfo(
                "HorizonLoader: M-ultiTool config mirrored once for this game run. " +
                "DocumentsSettings=" + documentsSettingsFolder +
                "; DocumentsConfig=" + documentsDirectFolder +
                "; GameSettings=" + gameSettingsFolder +
                "; GameConfig=" + gameDirectFolder +
                "; ConfigExists=" + File.Exists(Path.Combine(documentsSettingsFolder, "Config.json")) +
                "; EnglishExists=" + File.Exists(Path.Combine(documentsSettingsFolder, "Translations", "English.json")) +
                "; DefaultsSource=" + (source ?? "generated fallback") + ".");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "HorizonLoader: M-ultiTool config mirroring failed: " +
                UnwrapLegacyException(ex));
        }
    }

    private static string BuildMultiToolMirrorKey(string? dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath))
            return "M-ultiTool|unknown";
        try { return "M-ultiTool|" + Path.GetFullPath(dllPath); }
        catch { return "M-ultiTool|" + (dllPath ?? string.Empty).Trim(); }
    }

    private void EnsureMultiToolEnglishTranslation(
        string destinationFolder,
        params string?[] sourceFolders)
    {
        try
        {
            var translationsFolder = Path.Combine(destinationFolder, "Translations");
            Directory.CreateDirectory(translationsFolder);
            var destination = Path.Combine(translationsFolder, "English.json");
            if (File.Exists(destination))
                return;

            var sourceCandidates = new List<string>();
            foreach (var sourceFolder in sourceFolders)
            {
                if (string.IsNullOrWhiteSpace(sourceFolder) || !Directory.Exists(sourceFolder))
                    continue;

                sourceCandidates.Add(Path.Combine(sourceFolder, "Translations", "English.json"));
                sourceCandidates.Add(Path.Combine(sourceFolder, "translations", "English.json"));

                try
                {
                    sourceCandidates.AddRange(Directory.GetFiles(
                        sourceFolder,
                        "English.json",
                        SearchOption.AllDirectories)
                        .Where(path => path.IndexOf(
                            "Translations",
                            StringComparison.OrdinalIgnoreCase) >= 0));
                }
                catch
                {
                    // A restricted nested folder should not block the other sources.
                }
            }

            var source = sourceCandidates
                .Where(path => File.Exists(path) && !AreLegacyPathsEqual(path, destination))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();

            if (!string.IsNullOrWhiteSpace(source))
            {
                File.Copy(source, destination, false);
                _logger?.LogInfo(
                    "HorizonLoader: copied M-ultiTool English translation " +
                    source + " -> " + destination);
                return;
            }

            // Keep the expected file layout present even when a particular archive
            // omits translations; the mod can populate it on its next save/update.
            File.WriteAllText(destination, "{}");
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: M-ultiTool English translation preparation skipped: " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private void SeedMultiToolConfigurationPathMembers(
        Assembly multiToolAssembly,
        string configDirectory,
        object? modInstance = null)
    {
        if (_multiToolConfigSeeded)
            return;

        _multiToolConfigSeeded = true;
        var configFile = Path.Combine(configDirectory, "Config.json");
        var types = GetLoadableTypesForLegacyAssembly(multiToolAssembly);
        var discoveredInstances = new List<object>();

        // Resolve static singleton references from every type first. A ConfigManager
        // instance is often held by a separate bootstrap/module class.
        foreach (var ownerType in types)
        {
            const BindingFlags flags =
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.FlattenHierarchy;

            foreach (var field in ownerType.GetFields(flags))
            {
                var normalized = NormalizeLegacyFieldName(field.Name);
                if (!normalized.Contains("instance") &&
                    !normalized.Contains("current") &&
                    !normalized.Contains("manager") &&
                    !normalized.Contains("config") &&
                    !normalized.Contains("settings"))
                    continue;

                try
                {
                    var value = field.GetValue(null);
                    if (value is not null && multiToolAssembly == value.GetType().Assembly)
                        discoveredInstances.Add(value);
                }
                catch (Exception ex)
                {
                    _logger?.LogDebug(
                        "HorizonLoader: M-ultiTool singleton field read skipped for " +
                        ownerType.FullName + "." + field.Name + ": " +
                        UnwrapLegacyException(ex).Message);
                }
            }

            foreach (var property in ownerType.GetProperties(flags))
            {
                var getter = property.GetGetMethod(true);
                if (getter is null || !getter.IsStatic || getter.GetParameters().Length != 0)
                    continue;

                var normalized = NormalizeLegacyFieldName(property.Name);
                if (!normalized.Contains("instance") &&
                    !normalized.Contains("current") &&
                    !normalized.Contains("manager") &&
                    !normalized.Contains("config") &&
                    !normalized.Contains("settings"))
                    continue;

                try
                {
                    var value = getter.Invoke(null, null);
                    if (value is not null && multiToolAssembly == value.GetType().Assembly)
                        discoveredInstances.Add(value);
                }
                catch (Exception ex)
                {
                    _logger?.LogDebug(
                        "HorizonLoader: M-ultiTool singleton property read skipped for " +
                        ownerType.FullName + "." + property.Name + ": " +
                        UnwrapLegacyException(ex).Message);
                }
            }
        }

        foreach (var type in types)
        {
            var targets = new List<object?> { null };
            if (modInstance is not null && type.IsInstanceOfType(modInstance))
                targets.Add(modInstance);

            targets.AddRange(discoveredInstances.Where(type.IsInstanceOfType));

            foreach (var singletonName in new[]
            {
                "Instance", "Current", "CurrentInstance", "Manager",
                "ConfigManager", "SettingsManager", "Configuration"
            })
            {
                var singleton = GetMemberValue(type, null, singletonName);
                if (singleton is not null && type.IsInstanceOfType(singleton))
                    targets.Add(singleton);
            }

            foreach (var target in targets.Distinct())
            {
                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.DeclaredOnly;

                foreach (var field in type.GetFields(flags))
                {
                    if (field.FieldType != typeof(string) ||
                        !IsMultiToolConfigPathMember(field.Name, type))
                        continue;

                    var fieldTarget = field.IsStatic ? null : target;
                    if (!field.IsStatic && fieldTarget is null)
                        continue;

                    var value = GetMultiToolConfigPathMemberValue(field.Name, type, configDirectory, configFile);
                    if (value is null)
                        continue;

                    try
                    {
                        if (field.IsInitOnly)
                            continue;

                        field.SetValue(fieldTarget, value);
                        _logger?.LogInfo(
                            "HorizonLoader: M-ultiTool config field seeded: " +
                            type.FullName + "." + field.Name + " -> " + value);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogDebug(
                            "HorizonLoader: M-ultiTool config field seed skipped for " +
                            type.FullName + "." + field.Name + ": " +
                            UnwrapLegacyException(ex).Message);
                    }
                }

                foreach (var property in type.GetProperties(flags))
                {
                    if (property.PropertyType != typeof(string) ||
                        !IsMultiToolConfigPathMember(property.Name, type))
                        continue;

                    var setter = property.GetSetMethod(true);
                    var getter = property.GetGetMethod(true);
                    var isStatic = setter?.IsStatic ?? getter?.IsStatic ?? false;
                    var propertyTarget = isStatic ? null : target;
                    if (!isStatic && propertyTarget is null)
                        continue;

                    var value = GetMultiToolConfigPathMemberValue(
                        property.Name,
                        type,
                        configDirectory,
                        configFile);
                    if (value is null)
                        continue;

                    if (TrySetMember(type, propertyTarget, property.Name, value))
                    {
                        _logger?.LogInfo(
                            "HorizonLoader: M-ultiTool config property seeded: " +
                            type.FullName + "." + property.Name + " -> " + value);
                    }
                }
            }
        }
    }

    private static bool IsMultiToolConfigPathMember(string memberName, Type declaringType)
    {
        var normalized = NormalizeLegacyFieldName(memberName);
        var typeName = NormalizeLegacyFieldName(declaringType.FullName ?? declaringType.Name);
        var hasConfigContext =
            normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
            typeName.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            typeName.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0;
        var hasPathShape =
            normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0;
        return hasConfigContext && hasPathShape;
    }

    private static string? GetMultiToolConfigPathMemberValue(
        string memberName,
        Type declaringType,
        string configDirectory,
        string configFile)
    {
        var normalized = NormalizeLegacyFieldName(memberName);
        if (normalized.Equals("configpath", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("configdirectory", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("configfolder", StringComparison.OrdinalIgnoreCase) ||
            normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
            (normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 &&
             normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) < 0 &&
             normalized.IndexOf("file", StringComparison.OrdinalIgnoreCase) < 0))
            return configDirectory;

        if (normalized.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.Equals("path", StringComparison.OrdinalIgnoreCase))
            return configFile;

        var typeName = NormalizeLegacyFieldName(declaringType.FullName ?? declaringType.Name);
        if (normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 &&
            typeName.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0)
            return configFile;

        return null;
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
                .Select(path => new
                {
                    Path = path,
                    Name = Path.GetFileName(path)
                })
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
        {
            if (char.IsLetterOrDigit(character))
                builder.Append(char.ToLowerInvariant(character));
        }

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

            var rootName = NormalizeLegacyModFolderKey(Path.GetFileName(root));
            if (rootName == NormalizeLegacyModFolderKey(resolvedFolderName) &&
                !string.Equals(Path.GetFullPath(root), Path.GetFullPath(settingsRoot),
                    StringComparison.OrdinalIgnoreCase) &&
                DirectoryContainsLegacyConfigDefaults(root))
                return root;

            foreach (var child in Directory.GetDirectories(root, "*", SearchOption.TopDirectoryOnly))
            {
                var childName = NormalizeLegacyModFolderKey(Path.GetFileName(child));
                if (names.Contains(childName, StringComparer.OrdinalIgnoreCase) &&
                    !string.Equals(Path.GetFullPath(child), Path.GetFullPath(settingsRoot),
                        StringComparison.OrdinalIgnoreCase) &&
                    DirectoryContainsLegacyConfigDefaults(child))
                    return child;
            }

            if (DirectoryContainsLegacyConfigDefaults(root) &&
                rootName != "config" &&
                rootName != "modsettings")
                return root;
        }

        // Some packages nest Config/Mod Settings deeper than the DLL directory.
        // Only inspect folders named "Mod Settings" and their immediate children.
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
            // An optional nested defaults folder may be inaccessible.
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
                _logger?.LogInfo(
                    "HorizonLoader: copied legacy config default " +
                    relative + " -> " + destinationFile);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "HorizonLoader: copying legacy config defaults failed from " +
                sourceRoot + " to " + destinationRoot + ": " +
                UnwrapLegacyException(ex));
        }

        return copied;
    }

    private string? FindLegacyDllPathForInstance(object modInstance)
    {
        var runtime = _embeddedLegacyMods.FirstOrDefault(entry =>
            ReferenceEquals(entry.Instance, modInstance));
        if (runtime is not null && !string.IsNullOrWhiteSpace(runtime.DllPath))
            return runtime.DllPath;

        try
        {
            var modFolder = GetMemberValue(modInstance.GetType(), modInstance, "ModFolder")?.ToString() ??
                            GetMemberValue(modInstance.GetType(), modInstance, "ModPath")?.ToString();
            var assemblyLocation = modInstance.GetType().Assembly.Location;
            if (!string.IsNullOrWhiteSpace(assemblyLocation) && File.Exists(assemblyLocation))
                return assemblyLocation;

            if (!string.IsNullOrWhiteSpace(modFolder) && Directory.Exists(modFolder))
            {
                var candidate = Directory.GetFiles(modFolder, "*.dll", SearchOption.TopDirectoryOnly)
                    .FirstOrDefault(path =>
                        string.Equals(
                            Path.GetFileNameWithoutExtension(path),
                            modInstance.GetType().Assembly.GetName().Name,
                            StringComparison.OrdinalIgnoreCase));
                if (candidate is not null)
                    return candidate;
            }
        }
        catch
        {
        }

        return null;
    }

    private string ResolveEmbeddedLegacyModConfigFolder(
        object modInstance,
        bool settingsFolder,
        string? requestedIdentifier = null)
    {
        var modType = modInstance.GetType();
        var dllPath = FindLegacyDllPathForInstance(modInstance) ??
                      modType.Assembly.Location;
        var id = GetMemberValue(modType, modInstance, "ID")?.ToString();
        if (string.IsNullOrWhiteSpace(id))
            id = requestedIdentifier;
        if (string.IsNullOrWhiteSpace(id))
            id = Path.GetFileNameWithoutExtension(dllPath);
        if (string.IsNullOrWhiteSpace(id))
            id = modType.Assembly.GetName().Name ?? modType.Name;

        var resolved = PrepareLegacyModConfigPaths(
            modType,
            modInstance,
            dllPath,
            id!,
            modType.Assembly.GetName().Name);

        if (!settingsFolder)
            return resolved;

        return resolved;
    }

    private void SetEmbeddedLegacyModLoaderBasePaths()
    {
        var loaderType = _tldLoaderLoaderType;
        if (loaderType is null)
            return;

        var modsRoot = GetLegacyTldModsDirectory();
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["ModsFolder"] = modsRoot,
            ["ModsDirectory"] = modsRoot,
            ["ModFolder"] = modsRoot,
            ["AssetsFolder"] = Path.Combine(modsRoot, "Assets"),
            ["AssetsDirectory"] = Path.Combine(modsRoot, "Assets"),
            ["ConfigFolder"] = Path.Combine(modsRoot, "Config"),
            ["ConfigDirectory"] = Path.Combine(modsRoot, "Config"),
            ["SettingsFolder"] = Path.Combine(modsRoot, "Config", "Mod Settings"),
            ["SettingsDirectory"] = Path.Combine(modsRoot, "Config", "Mod Settings"),
            ["ModSettingsFolder"] = Path.Combine(modsRoot, "Config", "Mod Settings")
        };

        foreach (var value in values.Values.Distinct(StringComparer.OrdinalIgnoreCase))
            Directory.CreateDirectory(value);

        foreach (var pair in values)
        {
            if (GetMemberType(loaderType, pair.Key) != typeof(string))
                continue;

            TrySetMember(loaderType, null, pair.Key, pair.Value);
            if (_tldLoaderLoaderInstance is not null)
                TrySetMember(loaderType, _tldLoaderLoaderInstance, pair.Key, pair.Value);
        }

        foreach (var pair in values)
        {
            var staticValue = GetMemberValue(loaderType, null, pair.Key)?.ToString();
            var instanceValue = GetMemberValue(loaderType, _tldLoaderLoaderInstance, pair.Key)?.ToString();
            _logger?.LogInfo(
                "HorizonLoader: TLDLoader.ModLoader." + pair.Key +
                ": static=" + (staticValue ?? "not exposed") +
                " (exists=" + (!string.IsNullOrWhiteSpace(staticValue) && Directory.Exists(staticValue)) + ")" +
                "; instance=" + (instanceValue ?? "not exposed") +
                " (exists=" + (!string.IsNullOrWhiteSpace(instanceValue) && Directory.Exists(instanceValue)) + ").");
        }
    }

    private string ResolveLegacyModAssetsFolder(Type modType, object instance, string modId)
    {
        var folder = Path.Combine(
            GetLegacyTldModsDirectory(),
            "Assets",
            SanitizeLegacyAssetFolderName(modId));
        Directory.CreateDirectory(folder);
        return Path.GetFullPath(folder);
    }

    private int MirrorLegacyModAssets(string modFolder, string dllName, string modId, string destination)
    {
        var copied = 0;
        try
        {
            Directory.CreateDirectory(destination);
            var modsRoot = Path.GetFullPath(GetLegacyTldModsDirectory()).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var modRoot = Path.GetFullPath(modFolder).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var destinationRoot = Path.GetFullPath(destination).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

            var candidates = new[]
            {
                Path.Combine(modRoot, "Assets"),
                Path.Combine(modRoot, "assets"),
                Path.Combine(modRoot, "AssetBundles"),
                Path.Combine(modRoot, "assetbundles"),
                Path.Combine(modRoot, "Bundles"),
                Path.Combine(modRoot, "bundles"),
                Path.Combine(modRoot, "Resources"),
                Path.Combine(modRoot, "resources"),
                Path.Combine(modsRoot, "Assets", SanitizeLegacyAssetFolderName(modId)),
                Path.Combine(modsRoot, "Assets", SanitizeLegacyAssetFolderName(dllName)),
                Path.Combine(modsRoot, SanitizeLegacyAssetFolderName(modId), "Assets"),
                Path.Combine(modsRoot, SanitizeLegacyAssetFolderName(dllName), "Assets"),
                Path.Combine(modsRoot, SanitizeLegacyAssetFolderName(modId)),
                Path.Combine(modsRoot, SanitizeLegacyAssetFolderName(dllName))
            };

            foreach (var candidate in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(candidate))
                    continue;

                var sourceRoot = Path.GetFullPath(candidate).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (string.Equals(sourceRoot, destinationRoot, StringComparison.OrdinalIgnoreCase) ||
                    destinationRoot.StartsWith(sourceRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    continue;

                copied += CopyLegacyAssetFiles(sourceRoot, destinationRoot, false);
            }

            // A DLL stored in its own subfolder may have bundles next to it.
            // Do not recursively scan the shared Mods root: it contains other mods.
            if (!string.Equals(modRoot, modsRoot, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(modRoot, destinationRoot, StringComparison.OrdinalIgnoreCase) &&
                !destinationRoot.StartsWith(modRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                copied += CopyLegacyAssetFiles(modRoot, destinationRoot, true);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: asset mirroring failed for " + dllName + ": " + ex.Message);
        }

        return copied;
    }

    private static int CopyLegacyAssetFiles(string sourceRoot, string destinationRoot, bool filterToAssets)
    {
        const long MaxCopiedBytes = 512L * 1024L * 1024L;
        long copiedBytes = 0;
        var copiedFiles = 0;

        foreach (var sourceFile in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(sourceFile);
            if (filterToAssets && !IsLegacyAssetFile(extension))
                continue;
            if (!filterToAssets &&
                (extension.Equals(".dll", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".pdb", StringComparison.OrdinalIgnoreCase) ||
                 extension.Equals(".mdb", StringComparison.OrdinalIgnoreCase)))
                continue;

            var info = new FileInfo(sourceFile);
            if (!info.Exists || info.Length < 0 || copiedBytes + info.Length > MaxCopiedBytes)
                continue;

            var sourceRootFull = Path.GetFullPath(sourceRoot).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var sourceFileFull = Path.GetFullPath(sourceFile);
            if (!sourceFileFull.StartsWith(sourceRootFull, StringComparison.OrdinalIgnoreCase))
                continue;
            var relativePath = sourceFileFull.Substring(sourceRootFull.Length);
            var targetFile = Path.GetFullPath(Path.Combine(destinationRoot, relativePath));
            if (string.Equals(Path.GetFullPath(sourceFile), targetFile, StringComparison.OrdinalIgnoreCase))
                continue;

            var targetDirectory = Path.GetDirectoryName(targetFile);
            if (string.IsNullOrWhiteSpace(targetDirectory))
                continue;

            Directory.CreateDirectory(targetDirectory);
            File.Copy(sourceFile, targetFile, true);
            copiedBytes += info.Length;
            copiedFiles++;

            if (IsLegacyAssetBundleFile(sourceFile))
            {
                var directTarget = Path.Combine(destinationRoot, Path.GetFileName(sourceFile));
                if (!string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(directTarget), StringComparison.OrdinalIgnoreCase))
                    File.Copy(sourceFile, directTarget, true);
            }
        }

        return copiedFiles;
    }

    private static bool IsLegacyAssetFile(string extension)
    {
        if (string.IsNullOrEmpty(extension))
            return true;

        return new[]
        {
            ".unity3d", ".bundle", ".assetbundle", ".assets", ".bytes",
            ".resource", ".ress", ".png", ".jpg", ".jpeg", ".tga",
            ".wav", ".ogg", ".mp3", ".bank", ".json", ".xml", ".txt",
            ".dat", ".bin", ".ttf", ".otf", ".prefab"
        }.Contains(extension, StringComparer.OrdinalIgnoreCase);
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

    private static string SanitizeLegacyAssetFolderName(string value)
    {
        var builder = new StringBuilder(string.IsNullOrWhiteSpace(value) ? "UnknownMod" : value.Trim());
        foreach (var character in Path.GetInvalidFileNameChars())
            builder.Replace(character, '_');
        return builder.ToString();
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
            // Type/assembly metadata is optional; use file and assembly names as fallbacks.
        }

        return null;
    }

    private static void TrySetLegacyMetadataValue(Type ownerType, object owner, string memberName, string value)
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
        if (_tldLoaderLoaderType is null)
            return;

        foreach (var name in new[] { "Mods", "LoadedMods" })
        {
            var staticCollection = EnsureLegacyCollectionMember(
                _tldLoaderLoaderType,
                null,
                name);
            var instanceCollection = EnsureLegacyCollectionMember(
                _tldLoaderLoaderType,
                _tldLoaderLoaderInstance,
                name);

            if (staticCollection is not null)
                AddToLegacyCollection(
                    staticCollection,
                    instance,
                    name,
                    _tldLoaderLoaderType,
                    null);

            if (instanceCollection is not null &&
                !ReferenceEquals(staticCollection, instanceCollection))
            {
                AddToLegacyCollection(
                    instanceCollection,
                    instance,
                    name,
                    _tldLoaderLoaderType,
                    _tldLoaderLoaderInstance);
            }
        }
    }

    private void AddToLegacyCollection(
        object collection,
        object instance,
        string name,
        Type ownerType,
        object? ownerInstance)
    {
        try
        {
            if (collection is Array array)
            {
                var elementType = array.GetType().GetElementType();
                if (elementType is null || !elementType.IsInstanceOfType(instance))
                    return;

                for (var i = 0; i < array.Length; i++)
                {
                    if (Equals(array.GetValue(i), instance))
                        return;
                }

                var expanded = Array.CreateInstance(elementType, array.Length + 1);
                Array.Copy(array, expanded, array.Length);
                expanded.SetValue(instance, array.Length);

                if (!TrySetLegacyCollectionMember(
                        ownerType,
                        ownerInstance,
                        name,
                        expanded))
                {
                    _logger?.LogError(
                        "HorizonLoader: TLDLoader.ModLoader." + name +
                        " is an array but its owner does not expose a writable member.");
                }

                return;
            }

            if (collection is IList list)
            {
                if (!list.IsReadOnly &&
                    !list.IsFixedSize &&
                    !list.Contains(instance))
                {
                    list.Add(instance);
                }

                return;
            }

            var contains = collection.GetType().GetMethods(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    method.Name == "Contains" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(instance));

            if (contains?.Invoke(collection, new[] { instance }) is true)
                return;

            var add = collection.GetType().GetMethods(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(method =>
                    method.Name == "Add" &&
                    method.GetParameters().Length == 1 &&
                    method.GetParameters()[0].ParameterType.IsInstanceOfType(instance));

            if (add is null)
            {
                _logger?.LogError(
                    "HorizonLoader: TLDLoader.ModLoader." + name +
                    " collection " + collection.GetType().FullName +
                    " has no compatible Add(instance) method.");
                return;
            }

            add.Invoke(collection, new[] { instance });
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogError(
                "HorizonLoader: could not add legacy mod to TLDLoader.ModLoader." +
                name + ".\n" + realEx.ToString());
        }
    }

    private void InitializeTldLoaderModCollections()
    {
        var loaderType = _tldLoaderLoaderType;
        if (loaderType is null)
            return;

        _logger?.LogInfo(
            "HorizonLoader: initializing TLDLoader.ModLoader collections for " +
            loaderType.FullName + ".");

        foreach (var collectionName in new[] { "Mods", "LoadedMods" })
        {
            try
            {
                var field = FindField(loaderType, collectionName);
                var property = FindProperty(loaderType, collectionName);
                var memberType = field?.FieldType ?? property?.PropertyType;

                _logger?.LogInfo(
                    "HorizonLoader: " + collectionName +
                    " declaration: field=" + (field?.FieldType.FullName ?? "none") +
                    "; property=" + (property?.PropertyType.FullName ?? "none") +
                    "; static=" + (field?.IsStatic.ToString() ?? "n/a") + ".");

                var staticCollection = EnsureLegacyCollectionMember(
                    loaderType,
                    null,
                    collectionName);
                var instanceCollection = EnsureLegacyCollectionMember(
                    loaderType,
                    _tldLoaderLoaderInstance,
                    collectionName);

                if (staticCollection is null &&
                    instanceCollection is null &&
                    memberType is not null &&
                    string.Equals(collectionName, "Mods", StringComparison.OrdinalIgnoreCase))
                {
                    _logger?.LogError(
                        "HorizonLoader: TLDLoader.ModLoader.Mods collection could not be initialized by the generic reflection path; trying explicit List<TLDLoader.Mod> fallback.");

                    var fallback = CreatePreferredLegacyModsCollection(memberType);
                    if (fallback is not null)
                    {
                        var propertyGetter = property?.GetGetMethod(true);
                        var propertySetter = property?.GetSetMethod(true);
                        var isStaticProperty =
                            propertySetter?.IsStatic ??
                            propertyGetter?.IsStatic ??
                            false;
                        var target = field?.IsStatic == true || isStaticProperty
                            ? null
                            : _tldLoaderLoaderInstance;

                        if (TrySetLegacyCollectionMember(
                                loaderType,
                                target,
                                collectionName,
                                fallback))
                        {
                            _logger?.LogInfo(
                                "HorizonLoader: explicit List<TLDLoader.Mod> fallback assigned to Mods: " +
                                fallback.GetType().FullName + ".");
                        }
                        else
                        {
                            _logger?.LogError(
                                "HorizonLoader: explicit List<TLDLoader.Mod> fallback could not be assigned to Mods. DeclaredType=" +
                                memberType.FullName + ".");
                        }
                    }
                    else
                    {
                        _logger?.LogError(
                            "HorizonLoader: explicit List<TLDLoader.Mod> fallback construction returned null for " +
                            memberType.FullName + ".");
                    }
                }

                staticCollection = GetMemberValue(
                    loaderType,
                    null,
                    collectionName);
                instanceCollection = GetMemberValue(
                    loaderType,
                    _tldLoaderLoaderInstance,
                    collectionName);

                _logger?.LogInfo(
                    "HorizonLoader: TLDLoader.ModLoader." + collectionName +
                    " final state: static=" +
                    (staticCollection is null
                        ? "null"
                        : staticCollection.GetType().FullName) +
                    "; instance=" +
                    (instanceCollection is null
                        ? "null"
                        : instanceCollection.GetType().FullName) + ".");
            }
            catch (Exception ex)
            {
                var realEx = UnwrapLegacyException(ex);
                _logger?.LogError(
                    "HorizonLoader: exception while initializing TLDLoader.ModLoader." +
                    collectionName + ".\n" + realEx.ToString());
            }
        }

        foreach (var mod in _embeddedLegacyMods)
            AddLegacyModToLoader(mod.Instance);

        var staticMods = GetMemberValue(loaderType, null, "Mods");
        var instanceMods = GetMemberValue(loaderType, _tldLoaderLoaderInstance, "Mods");
        var staticLoadedMods = GetMemberValue(loaderType, null, "LoadedMods");
        var instanceLoadedMods = GetMemberValue(
            loaderType,
            _tldLoaderLoaderInstance,
            "LoadedMods");

        var modsFieldDeclared = FindField(loaderType, "Mods") is not null;
        var modsPropertyDeclared = FindProperty(loaderType, "Mods") is not null;
        var modsDeclared = modsFieldDeclared || modsPropertyDeclared;

        if (!modsDeclared)
        {
            _logger?.LogInfo(
                "HorizonLoader: TLDLoader.ModLoader has no Mods field/property declaration; " +
                "LoadedMods is the available mod collection for this TLDLoader version.");
        }
        else if (staticMods is null && instanceMods is null)
        {
            _logger?.LogError(
                "HorizonLoader: TLDLoader.ModLoader.Mods is STILL null after explicit initialization attempts.");
        }

        _logger?.LogInfo(
            "HorizonLoader: TLDLoader collections synchronized. " +
            "Mods=" +
            ((staticMods is not null || instanceMods is not null)
                ? "initialized"
                : "null") +
            "; LoadedMods=" +
            ((staticLoadedMods is not null || instanceLoadedMods is not null)
                ? "initialized"
                : "null") +
            "; loadedInstances=" +
            _embeddedLegacyMods.Count.ToString(CultureInfo.InvariantCulture) + ".");
    }

    private static Type? FindLegacyLoaderType(Assembly assembly)
    {
        var exact = assembly.GetType("TLDLoader.ModLoader", throwOnError: false);
        if (exact is not null)
            return exact;

        try
        {
            return assembly.GetTypes()
                .FirstOrDefault(type =>
                    typeof(MonoBehaviour).IsAssignableFrom(type) &&
                    (type.Name.IndexOf("ModLoader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     type.FullName?.IndexOf("ModLoader", StringComparison.OrdinalIgnoreCase) >= 0));
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types
                .Where(type => type is not null)
                .Cast<Type>()
                .FirstOrDefault(type =>
                    typeof(MonoBehaviour).IsAssignableFrom(type) &&
                    (type.Name.IndexOf("ModLoader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     type.FullName?.IndexOf("ModLoader", StringComparison.OrdinalIgnoreCase) >= 0));
        }
    }

    private void PrepareLegacyLoaderConfiguration(
        Type loaderType,
        string modsRoot,
        string coreAssetBundlePath,
        object? loaderInstance = null)
    {
        if (_tldLoaderBootstrapped)
            return;

        var assetsRoot = Path.Combine(modsRoot, "Assets");
        var configRoot = Path.Combine(modsRoot, "Config");
        Directory.CreateDirectory(modsRoot);
        Directory.CreateDirectory(assetsRoot);
        Directory.CreateDirectory(configRoot);

        var modsFolderSet = false;
        foreach (var memberName in new[]
        {
            "ModsFolder", "ModsDirectory", "ModFolder", "modsFolder", "modsDirectory"
        })
        {
            if (GetMemberType(loaderType, memberName) == typeof(string))
                modsFolderSet |= TrySetMember(loaderType, null, memberName, modsRoot);
            if (loaderInstance is not null)
                TrySetStringMember(loaderType, loaderInstance, memberName, modsRoot);
        }

        foreach (var memberName in new[] { "AssetsFolder", "AssetsDirectory", "assetsFolder", "assetsDirectory" })
        {
            TrySetMember(loaderType, null, memberName, assetsRoot);
            if (loaderInstance is not null)
                TrySetStringMember(loaderType, loaderInstance, memberName, assetsRoot);
        }

        foreach (var memberName in new[] { "ConfigFolder", "ConfigDirectory", "configFolder", "configDirectory" })
        {
            TrySetMember(loaderType, null, memberName, configRoot);
            if (loaderInstance is not null)
                TrySetStringMember(loaderType, loaderInstance, memberName, configRoot);
        }

        var settingsRoot = Path.Combine(configRoot, "Mod Settings");
        Directory.CreateDirectory(settingsRoot);
        foreach (var memberName in new[]
        {
            "SettingsFolder", "SettingsDirectory", "ModSettingsFolder",
            "settingsFolder", "settingsDirectory", "modSettingsFolder"
        })
        {
            if (GetMemberType(loaderType, memberName) == typeof(string))
                TrySetMember(loaderType, null, memberName, settingsRoot);
            if (loaderInstance is not null)
                TrySetStringMember(loaderType, loaderInstance, memberName, settingsRoot);
        }

        foreach (var collectionName in new[] { "Mods", "LoadedMods" })
        {
            EnsureLegacyCollectionMember(loaderType, null, collectionName);
            if (loaderInstance is not null)
                EnsureLegacyCollectionMember(loaderType, loaderInstance, collectionName);
        }

        if (loaderInstance is Component loaderComponent)
            TrySetMember(loaderType, null, "modloaderinit", loaderComponent.gameObject);

        var modsCollection = GetMemberValue(loaderType, null, "Mods") ??
                             GetMemberValue(loaderType, loaderInstance, "Mods");
        var loadedModsCollection = GetMemberValue(loaderType, null, "LoadedMods") ??
                                   GetMemberValue(loaderType, loaderInstance, "LoadedMods");
        var settingsReady = EnsureLegacyMemberInitialized(loaderType, null, "Settings", configRoot);
        var configReady = EnsureLegacyMemberInitialized(loaderType, null, "Config", configRoot);

        if (loaderInstance is not null)
        {
            EnsureLegacyCollectionMember(loaderType, loaderInstance, "Mods");
            EnsureLegacyCollectionMember(loaderType, loaderInstance, "LoadedMods");
            EnsureLegacyMemberInitialized(loaderType, loaderInstance, "Settings", configRoot);
            EnsureLegacyMemberInitialized(loaderType, loaderInstance, "Config", configRoot);
            TrySetMember(loaderType, null, "Instance", loaderInstance);
            TrySetMember(loaderType, loaderInstance, "Instance", loaderInstance);
        }

        var skin = ResolveTldLoaderGuiSkin();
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

        InitializeTldLoaderStaticFields(loaderType, modsRoot, loaderInstance, skin);
        SetEmbeddedLegacyModLoaderBasePaths();

        if (!modsFolderSet && loaderInstance is null)
            _logger?.LogWarning("HorizonLoader: TLDLoader.ModLoader.ModsFolder will be filled on its created loader instance.");
        if (modsCollection is null && loaderInstance is not null)
        {
            _logger?.LogDebug(
                "HorizonLoader: TLDLoader.ModLoader.Mods is not initialized before host Awake/Start; collection initialization will be retried after the next persistent Update() frame.");
        }

        _logger?.LogInfo(
            "HorizonLoader: TLDLoader bootstrap configuration prepared. " +
            "ModsFolder=" + modsRoot +
            "; AssetsFolder=" + assetsRoot +
            "; ConfigFolder=" + configRoot +
            "; Mods=" + (modsCollection is null ? "null" : "initialized") +
            "; LoadedMods=" + (loadedModsCollection is null ? "null" : "initialized") +
            "; Skin=" + (skin is null ? "GUI skin unavailable" : skin.name) +
            "; Instance=" + (loaderInstance is null ? "pending host" : "set") +
            "; Settings=" + (settingsReady ? "initialized" : "not exposed") +
            "; Config=" + (configReady ? "initialized" : "not exposed") +
            "; core=" + (File.Exists(coreAssetBundlePath) ? coreAssetBundlePath : "missing"));
    }

    private GUISkin? ResolveTldLoaderGuiSkin()
    {
        if (_tldLoaderGuiSkin is not null)
            return _tldLoaderGuiSkin;

        foreach (var bundle in new[] { _tldLoaderCoreAssetBundle, _tldLoaderSettingsAssetBundle })
        {
            if (bundle is null)
                continue;

            try
            {
                var skins = bundle.LoadAllAssets().OfType<GUISkin>().ToArray();
                _tldLoaderGuiSkin = skins.FirstOrDefault(skin =>
                                        skin.name.IndexOf("tld", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                        skin.name.IndexOf("loader", StringComparison.OrdinalIgnoreCase) >= 0) ??
                                    skins.FirstOrDefault();
                if (_tldLoaderGuiSkin is not null)
                    return _tldLoaderGuiSkin;
            }
            catch
            {
                // Some legacy bundles contain no GUISkin asset.
            }
        }

        try { _tldLoaderGuiSkin = GUI.skin; }
        catch { }

        return _tldLoaderGuiSkin;
    }

    private static void InitializeTldLoaderStaticFields(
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

                    var value = CreateTldLoaderStaticMemberValue(
                        field.Name, field.FieldType, modsRoot, loaderInstance, skin);
                    if (value is not null && field.FieldType.IsInstanceOfType(value))
                        field.SetValue(null, value);
                }
                catch
                {
                    // Private TLDLoader fields vary across legacy versions.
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

                    var value = CreateTldLoaderStaticMemberValue(
                        property.Name, property.PropertyType, modsRoot, loaderInstance, skin);
                    if (value is not null && property.PropertyType.IsInstanceOfType(value))
                        setter.Invoke(null, new[] { value });
                }
                catch
                {
                    // A version-specific or read-only property is optional.
                }
            }
        }
    }

    private static object? CreateTldLoaderStaticMemberValue(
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
            return CreateCollectionForMember(memberType);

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
        {
            var collection = CreateCollectionForMember(memberType);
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
        }

        return null;
    }

    private void InitializeEmbeddedTldLoaderSubsystems(Assembly loaderAssembly)
    {
        var subsystemNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ModSettings", "Keybind", "ModConsole", "LoadAssets", "SaveLoad", "ModUI", "SettingsUI"
        };
        var subsystemHost = new GameObject("TLDLoaderSubsystemHost")
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        subsystemHost.SetActive(false);
        UnityEngine.Object.DontDestroyOnLoad(subsystemHost);
        _tldLoaderSubsystemHost = subsystemHost;

        Type[] subsystemTypes;
        try
        {
            subsystemTypes = loaderAssembly.GetTypes()
                .Where(type => subsystemNames.Contains(type.Name))
                .ToArray();
        }
        catch (ReflectionTypeLoadException ex)
        {
            subsystemTypes = ex.Types
                .Where(type => type is not null)
                .Cast<Type>()
                .Where(type => subsystemNames.Contains(type.Name))
                .ToArray();
        }

        foreach (var type in subsystemTypes)
            InitializeEmbeddedTldLoaderSubsystemType(type);

        subsystemHost.SetActive(true);
        _logger?.LogInfo(
            "HorizonLoader: initialized legacy TLDLoader subsystems: " +
            string.Join(", ", subsystemTypes.Select(type => type.FullName ?? type.Name)) + ".");
    }

    private void InitializeEmbeddedTldLoaderSubsystemType(Type subsystemType)
    {
        object? instance = null;
        try
        {
            if (typeof(MonoBehaviour).IsAssignableFrom(subsystemType))
            {
                if (_tldLoaderSubsystemHost is null)
                    return;

                instance = _tldLoaderSubsystemHost.GetComponent(subsystemType) ??
                           _tldLoaderSubsystemHost.AddComponent(subsystemType);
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
            _logger?.LogDebug(
                "HorizonLoader: could not create TLDLoader subsystem " +
                subsystemType.FullName + ": " + UnwrapLegacyException(ex).Message);
        }

        for (var current = subsystemType; current is not null; current = current.BaseType)
        {
            try { System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(current.TypeHandle); }
            catch (Exception ex)
            {
                _logger?.LogDebug(
                    "HorizonLoader: TLDLoader static initializer failed for " +
                    current.FullName + ": " + UnwrapLegacyException(ex).Message);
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

                    var normalized = NormalizeLegacyFieldName(field.Name);
                    object? value = CreateCollectionForMember(field.FieldType);
                    if (value is null && normalized.Contains("skin") &&
                        _tldLoaderGuiSkin is not null &&
                        field.FieldType.IsAssignableFrom(_tldLoaderGuiSkin.GetType()))
                        value = _tldLoaderGuiSkin;
                    if (value is null && field.FieldType == typeof(GameObject) &&
                        (normalized.Contains("host") || normalized.Contains("gameobject") || normalized.Contains("instance")))
                        value = _tldLoaderSubsystemHost;
                    if (value is null && typeof(Component).IsAssignableFrom(field.FieldType) &&
                        _tldLoaderSubsystemHost is not null &&
                        (normalized.Contains("host") || normalized.Contains("instance")))
                    {
                        value = _tldLoaderSubsystemHost.GetComponent(field.FieldType) ??
                                _tldLoaderSubsystemHost.AddComponent(field.FieldType);
                    }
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
                    _logger?.LogDebug(
                        "HorizonLoader: TLDLoader subsystem field " +
                        subsystemType.Name + "." + field.Name + " skipped: " +
                        UnwrapLegacyException(ex).Message);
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

                    var normalized = NormalizeLegacyFieldName(property.Name);
                    object? value = CreateCollectionForMember(property.PropertyType);
                    if (value is null && normalized.Contains("skin") &&
                        _tldLoaderGuiSkin is not null &&
                        property.PropertyType.IsAssignableFrom(_tldLoaderGuiSkin.GetType()))
                        value = _tldLoaderGuiSkin;
                    if (value is null && property.PropertyType == typeof(GameObject) &&
                        (normalized.Contains("host") || normalized.Contains("gameobject")))
                        value = _tldLoaderSubsystemHost;

                    if (value is not null && property.PropertyType.IsInstanceOfType(value))
                        setter.Invoke(target, new[] { value });
                }
                catch (Exception ex)
                {
                    _logger?.LogDebug(
                        "HorizonLoader: TLDLoader subsystem property " +
                        subsystemType.Name + "." + property.Name + " skipped: " +
                        UnwrapLegacyException(ex).Message);
                }
            }
        }

        foreach (var name in new[] { "Init", "Initialize", "Setup" })
        {
            foreach (var method in subsystemType.GetMethods(
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic)
                .Where(method => method.Name == name &&
                                 method.ReturnType == typeof(void) &&
                                 method.GetParameters().Length == 0))
            {
                if (!method.IsStatic && instance is null)
                    continue;
                try { method.Invoke(method.IsStatic ? null : instance, null); }
                catch (Exception ex)
                {
                    _logger?.LogWarning(
                        "HorizonLoader: TLDLoader " + subsystemType.Name + "." + name +
                        "() failed: " + UnwrapLegacyException(ex));
                }
            }
        }
    }

    private void PatchEmbeddedTldLoaderMethods(Assembly loaderAssembly)
    {
        var harmonyType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.Harmony", false))
            .FirstOrDefault(type => type is not null);
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);

        if (harmonyType is null || harmonyMethodType is null)
        {
            _logger?.LogDebug("HorizonLoader: HarmonyX is not available for fallback LoadAssets interception.");
            return;
        }

        try
        {
            _tldLoaderHarmony = Activator.CreateInstance(
                harmonyType,
                "m11735394-beep.horizonloader.tldloader-compat");
            var prefix = GetType().GetMethod(
                nameof(EmbeddedLoadBundlePrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var postfix = GetType().GetMethod(
                nameof(EmbeddedSaveLoadPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var configFolderPostfix = GetType().GetMethod(
                nameof(EmbeddedModConfigFolderPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (_tldLoaderHarmony is null || prefix is null || postfix is null ||
                configFolderPostfix is null)
                return;

            var configFolderPatchCount = 0;
            foreach (var type in GetLoadableTypesForLegacyAssembly(loaderAssembly)
                .Where(type =>
                    type.Name.Equals("ModLoader", StringComparison.OrdinalIgnoreCase) ||
                    (type.FullName ?? string.Empty).EndsWith(".ModLoader", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.ReturnType != typeof(string) ||
                        !IsLegacyConfigPathMethod(method))
                        continue;

                    ApplyEmbeddedHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        method,
                        null,
                        configFolderPostfix);
                    configFolderPatchCount++;

                    _logger?.LogInfo(
                        "HorizonLoader: Harmony config-path postfix installed for " +
                        method.DeclaringType?.FullName + "." + method.Name +
                        "(" + string.Join(", ", method.GetParameters()
                            .Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name)) +
                        ") -> string.");
                }
            }

            var modPathPatchCount = 0;
            var modTypeForPathPatch = loaderAssembly.GetType("TLDLoader.Mod", throwOnError: false);
            if (modTypeForPathPatch is not null)
            {
                foreach (var method in modTypeForPathPatch.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.ReturnType != typeof(string) ||
                        !IsLegacyConfigPathMethod(method))
                        continue;

                    ApplyEmbeddedHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        method,
                        null,
                        GetType().GetMethod(
                            nameof(EmbeddedLegacyModConfigPathPostfix),
                            BindingFlags.Static | BindingFlags.NonPublic));
                    modPathPatchCount++;
                    _logger?.LogInfo(
                        "HorizonLoader: Harmony Mod config-path postfix installed for " +
                        method.DeclaringType?.FullName + "." + method.Name + ".");
                }
            }

            _logger?.LogInfo(
                "HorizonLoader: TLDLoader GetModConfigFolder/GetModSettingsFolder overloads patched=" +
                configFolderPatchCount.ToString(CultureInfo.InvariantCulture) +
                "; Mod config-path members patched=" +
                modPathPatchCount.ToString(CultureInfo.InvariantCulture) + ".");

            foreach (var type in GetLoadableTypesForLegacyAssembly(loaderAssembly)
                .Where(type => type.Name.Equals("LoadAssets", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.Name != "LoadBundle" ||
                        method.ReturnType != typeof(AssetBundle) ||
                        !method.GetParameters().Any(parameter => parameter.ParameterType == typeof(string)))
                        continue;
                    ApplyEmbeddedHarmonyPatch(harmonyType, harmonyMethodType, method, prefix, null);
                }
            }

            foreach (var type in GetLoadableTypesForLegacyAssembly(loaderAssembly)
                .Where(type => type.Name.Equals("SaveLoad", StringComparison.OrdinalIgnoreCase)))
            {
                foreach (var method in type.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    if (method.IsAbstract || method.IsGenericMethodDefinition || method.IsSpecialName ||
                        method.Name.IndexOf("save", StringComparison.OrdinalIgnoreCase) < 0 ||
                        (method.ReturnType != typeof(void) && method.ReturnType != typeof(bool)))
                        continue;
                    ApplyEmbeddedHarmonyPatch(harmonyType, harmonyMethodType, method, null, postfix);
                }
            }

            _logger?.LogInfo("HorizonLoader: fallback Harmony hooks installed for TLDLoader LoadAssets and SaveLoad.");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: fallback TLDLoader Harmony setup failed: " + UnwrapLegacyException(ex));
        }
    }

    private static Type[] GetLoadableTypesForLegacyAssembly(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type is not null).Cast<Type>().ToArray();
        }
    }

    private void ApplyEmbeddedHarmonyPatch(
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
            if (patch is null || _tldLoaderHarmony is null)
                return;

            object? CreateHarmonyMethod(MethodInfo? method) =>
                method is null ? null : Activator.CreateInstance(harmonyMethodType, method);

            var args = new object?[patch.GetParameters().Length];
            args[0] = original;
            args[1] = CreateHarmonyMethod(prefix);
            args[2] = CreateHarmonyMethod(postfix);
            if (args.Length >= 5)
                args[4] = CreateHarmonyMethod(finalizer);
            patch.Invoke(_tldLoaderHarmony, args);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: TLDLoader Harmony patch skipped for " +
                original.DeclaringType?.FullName + "." + original.Name + ": " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static bool IsLegacyConfigPathMethod(MethodInfo method)
    {
        var name = method.Name ?? string.Empty;
        var normalized = NormalizeLegacyFieldName(name);
        if (normalized == "getconfigfolder" ||
            normalized == "getconfigpath" ||
            normalized == "getconfigdirectory" ||
            normalized == "getsettingsfolder" ||
            normalized == "getsettingspath" ||
            normalized == "getsettingsdirectory" ||
            normalized == "getmodconfigfolder" ||
            normalized == "getmodsettingsfolder")
            return true;

        var hasConfigOrSettings =
            normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0;
        var hasPathShape =
            normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0;
        return hasConfigOrSettings && hasPathShape;
    }

    private void PatchEmbeddedMultiToolConfigurationMethods(
        Assembly multiToolAssembly,
        string dllPath)
    {
        var multiToolTypes = GetLoadableTypesForLegacyAssembly(multiToolAssembly);
        LogMultiToolConfigurationMembers(multiToolTypes, dllPath);

        var configDirectory = Path.Combine(
            GetLegacyTldModsDirectory(),
            "Config",
            "Mod Settings",
            "M-ultiTool");
        EnsureMultiToolConfigMirrors(dllPath, null, null);
        EnsureMultiToolBootstrapped(multiToolAssembly);

        var harmonyType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.Harmony", false))
            .FirstOrDefault(type => type is not null);
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);

        if (harmonyType is null || harmonyMethodType is null)
        {
            _logger?.LogWarning(
                "HorizonLoader: Harmony is unavailable; M-ultiTool config path interception could not be installed.");
            return;
        }

        try
        {
            if (_tldLoaderHarmony is null)
            {
                _tldLoaderHarmony = Activator.CreateInstance(
                    harmonyType,
                    "m11735394-beep.horizonloader.multitool-config");
            }

            var pathPostfix = GetType().GetMethod(
                nameof(EmbeddedMultiToolConfigPathPostfix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var operationPrefix = GetType().GetMethod(
                nameof(EmbeddedMultiToolConfigOperationPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var setConfigPathPrefix = GetType().GetMethod(
                nameof(EmbeddedMultiToolSetConfigPathPrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            var loadFromConfigFilePrefix = GetType().GetMethod(
                nameof(EmbeddedMultiToolLoadFromConfigFilePrefix),
                BindingFlags.Static | BindingFlags.NonPublic);
            if (_tldLoaderHarmony is null ||
                pathPostfix is null ||
                operationPrefix is null ||
                setConfigPathPrefix is null ||
                loadFromConfigFilePrefix is null)
                return;

            var pathPatchCount = 0;
            var operationPatchCount = 0;
            var dedicatedPatchCount = 0;
            var candidateCount = 0;
            var configType = multiToolTypes.FirstOrDefault(type =>
                string.Equals(type.FullName, "MultiTool.Modules.Config", StringComparison.Ordinal));

            if (configType is not null)
            {
                foreach (var method in configType.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Static | BindingFlags.Instance))
                {
                    var normalized = NormalizeLegacyFieldName(method.Name);
                    if (normalized == "setconfigpath" &&
                        method.ReturnType == typeof(void) &&
                        method.GetParameters().Length == 1 &&
                        method.GetParameters()[0].ParameterType == typeof(string).MakeByRefType())
                    {
                        ApplyEmbeddedHarmonyPatch(
                            harmonyType,
                            harmonyMethodType,
                            method,
                            setConfigPathPrefix,
                            null);
                        dedicatedPatchCount++;
                        _logger?.LogInfo(
                            "HorizonLoader: M-ultiTool Harmony SetConfigPath prefix installed for " +
                            configType.FullName + "." + method.Name + "(ref string path).");
                    }
                    else if (normalized == "loadfromconfigfile" &&
                             method.GetParameters().Length == 0)
                    {
                        ApplyEmbeddedHarmonyPatch(
                            harmonyType,
                            harmonyMethodType,
                            method,
                            loadFromConfigFilePrefix,
                            null);
                        dedicatedPatchCount++;
                        _logger?.LogInfo(
                            "HorizonLoader: M-ultiTool Harmony loadFromConfigFile prefix installed for " +
                            configType.FullName + "." + method.Name + "().");
                    }
                }
            }

            foreach (var type in multiToolTypes)
            {
                MethodInfo[] methods;
                try
                {
                    methods = type.GetMethods(
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Static | BindingFlags.Instance);
                }
                catch
                {
                    continue;
                }

                foreach (var method in methods)
                {
                    if (method.IsAbstract || method.IsGenericMethodDefinition ||
                        method.ContainsGenericParameters)
                        continue;

                    var isPathGetter = method.ReturnType == typeof(string) &&
                                       IsMultiToolConfigPathGetter(method);
                    var normalizedMethodName = NormalizeLegacyFieldName(method.Name);
        var isConfigOperation =
            IsMultiToolConfigOperationMethod(method) &&
            normalizedMethodName != "loadfromconfigfile";
                    if (!isPathGetter && !isConfigOperation)
                        continue;

                    candidateCount++;
                    ApplyEmbeddedHarmonyPatch(
                        harmonyType,
                        harmonyMethodType,
                        method,
                        isConfigOperation ? operationPrefix : null,
                        isPathGetter ? pathPostfix : null);

                    if (isPathGetter)
                        pathPatchCount++;
                    if (isConfigOperation)
                        operationPatchCount++;

                    _logger?.LogInfo(
                        "HorizonLoader: M-ultiTool Harmony config hook installed for " +
                        type.FullName + "." + method.Name + "(" +
                        string.Join(", ", method.GetParameters().Select(parameter =>
                            parameter.ParameterType.FullName ?? parameter.ParameterType.Name)) +
                        ") -> " + method.ReturnType.Name + ".");
                }
            }

            var configRoot = Path.Combine(GetLegacyTldModsDirectory(), "Config", "Mod Settings", "M-ultiTool");
            EnsureMultiToolBootstrapped(multiToolAssembly);
            _logger?.LogInfo(
                "HorizonLoader: M-ultiTool runtime config patch summary: candidateMethods=" +
                candidateCount.ToString(CultureInfo.InvariantCulture) +
                "; pathGetters=" + pathPatchCount.ToString(CultureInfo.InvariantCulture) +
                "; loadSaveChecks=" + operationPatchCount.ToString(CultureInfo.InvariantCulture) +
                "; dedicatedConfigHooks=" + dedicatedPatchCount.ToString(CultureInfo.InvariantCulture) +
                "; DLL=" + dllPath + ".");
            PatchEmbeddedMultiToolUiMethods(multiToolAssembly, harmonyType, harmonyMethodType);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "HorizonLoader: M-ultiTool Harmony config patch failed: " +
                UnwrapLegacyException(ex));
        }
    }

    private void LogMultiToolConfigurationMembers(
        IEnumerable<Type> types,
        string dllPath)
    {
        var loggedTypeCount = 0;
        var loggedMethodCount = 0;
        var loggedFieldCount = 0;
        var loggedPropertyCount = 0;

        _logger?.LogInfo(
            "HorizonLoader: M-ultiTool reflection scan started for " + dllPath + ".");

        foreach (var type in types)
        {
            const BindingFlags flags =
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.DeclaredOnly;

            FieldInfo[] fields;
            PropertyInfo[] properties;
            MethodInfo[] methods;
            try
            {
                fields = type.GetFields(flags);
                properties = type.GetProperties(flags);
                methods = type.GetMethods(flags);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(
                    "HorizonLoader: M-ultiTool reflection member enumeration failed for " +
                    type.FullName + ": " + UnwrapLegacyException(ex).Message);
                continue;
            }

            var normalizedTypeName = NormalizeLegacyFieldName(type.FullName ?? type.Name);
            var typeLooksLikeConfiguration =
                normalizedTypeName.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalizedTypeName.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalizedTypeName.IndexOf("preference", StringComparison.OrdinalIgnoreCase) >= 0;

            var hasConfigurationMembers =
                fields.Any(field => IsMultiToolConfigDiagnosticName(field.Name)) ||
                properties.Any(property => IsMultiToolConfigDiagnosticName(property.Name)) ||
                methods.Any(method => IsMultiToolConfigDiagnosticName(method.Name));

            if (!typeLooksLikeConfiguration && !hasConfigurationMembers)
                continue;

            loggedTypeCount++;
            _logger?.LogInfo(
                "HorizonLoader: [M-ultiTool REFLECTION] TYPE " +
                (type.FullName ?? type.Name) + " (assembly=" +
                (type.Assembly.GetName().Name ?? "unknown") + ").");

            foreach (var field in fields)
            {
                loggedFieldCount++;
                _logger?.LogInfo(
                    "HorizonLoader: [M-ultiTool REFLECTION] FIELD " +
                    (field.IsStatic ? "static " : "instance ") +
                    (field.IsInitOnly ? "readonly " : string.Empty) +
                    (field.FieldType.FullName ?? field.FieldType.Name) + " " +
                    type.FullName + "." + field.Name + ".");
            }

            foreach (var property in properties)
            {
                loggedPropertyCount++;
                var getter = property.GetGetMethod(true);
                var setter = property.GetSetMethod(true);
                _logger?.LogInfo(
                    "HorizonLoader: [M-ultiTool REFLECTION] PROPERTY " +
                    (property.PropertyType.FullName ?? property.PropertyType.Name) + " " +
                    type.FullName + "." + property.Name +
                    "; get=" + (getter is null ? "no" : (getter.IsStatic ? "static" : "instance")) +
                    "; set=" + (setter is null ? "no" : (setter.IsStatic ? "static" : "instance")) +
                    "; indexParameters=" + property.GetIndexParameters().Length.ToString(CultureInfo.InvariantCulture) +
                    ".");
            }

            foreach (var method in methods)
            {
                loggedMethodCount++;
                _logger?.LogInfo(
                    "HorizonLoader: [M-ultiTool REFLECTION] METHOD " +
                    (method.IsStatic ? "static " : "instance ") +
                    (method.ReturnType.FullName ?? method.ReturnType.Name) + " " +
                    type.FullName + "." + method.Name + "(" +
                    string.Join(", ", method.GetParameters().Select(parameter =>
                        parameter.ParameterType.FullName ?? parameter.ParameterType.Name)) +
                    ")" + (method.IsSpecialName ? " [special-name]" : string.Empty) + ".");
            }
        }

        _logger?.LogInfo(
            "HorizonLoader: M-ultiTool reflection scan completed: configTypes=" +
            loggedTypeCount.ToString(CultureInfo.InvariantCulture) +
            "; methods=" + loggedMethodCount.ToString(CultureInfo.InvariantCulture) +
            "; fields=" + loggedFieldCount.ToString(CultureInfo.InvariantCulture) +
            "; properties=" + loggedPropertyCount.ToString(CultureInfo.InvariantCulture) +
            ". Full member list is written to BepInEx LogOutput.log.");
    }

    private static bool IsMultiToolConfigDiagnosticName(string name)
    {
        var normalized = NormalizeLegacyFieldName(name);
        return normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("preference", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool IsMultiToolConfigPathGetter(MethodInfo method)
    {
        var normalized = NormalizeLegacyFieldName(method.Name);
        var declaringType = NormalizeLegacyFieldName(method.DeclaringType?.FullName ?? string.Empty);
        var hasConfigContext =
            normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
            declaringType.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            declaringType.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0;
        var hasPathShape =
            normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0;
        var explicitConfigGetter =
            normalized == "getconfig" ||
            normalized == "getsettings" ||
            normalized == "getconfiguration" ||
            normalized == "getsettingspath" ||
            normalized == "getconfigfile";
        return hasConfigContext &&
               (hasPathShape || explicitConfigGetter) &&
               method.ReturnType == typeof(string);
    }

    private static bool IsMultiToolConfigOperationMethod(MethodInfo method)
    {
        var normalized = NormalizeLegacyFieldName(method.Name);
        var declaringType = NormalizeLegacyFieldName(method.DeclaringType?.FullName ?? string.Empty);
        var hasConfigContext =
            normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            normalized.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
            declaringType.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0 ||
            declaringType.IndexOf("settings", StringComparison.OrdinalIgnoreCase) >= 0;
        if (!hasConfigContext)
            return false;

        return normalized.IndexOf("load", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("save", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("read", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("write", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("check", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("ensure", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("exists", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("resolve", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("initialize", StringComparison.OrdinalIgnoreCase) >= 0 ||
               normalized.IndexOf("initialise", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void EmbeddedMultiToolConfigPathPostfix(
        MethodBase __originalMethod,
        object __instance,
        object[] __args,
        ref string __result)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var assembly = __originalMethod.DeclaringType?.Assembly;
            var dllPath = assembly?.Location;
            overlay.EnsureMultiToolConfigMirrors(dllPath, null, null);

            var configDirectory = Path.Combine(
                GetLegacyTldModsDirectory(),
                "Config",
                "Mod Settings",
                "M-ultiTool");
            var configFile = Path.Combine(configDirectory, "Config.json");
            var normalized = NormalizeLegacyFieldName(__originalMethod.Name);
            var returnsDirectory =
                normalized.IndexOf("folder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized.IndexOf("directory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                normalized == "getsettings" ||
                normalized == "getconfigpath";
            var returnsFilePath =
                !returnsDirectory &&
                (normalized.IndexOf("file", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 normalized.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 normalized.IndexOf("config", StringComparison.OrdinalIgnoreCase) >= 0);

            __result = returnsFilePath ? configFile : configDirectory;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool config path postfix skipped for " +
                __originalMethod.DeclaringType?.FullName + "." + __originalMethod.Name +
                ": " + UnwrapLegacyException(ex).Message);
        }
    }

    private static string GetMultiToolConfigDirectory()
    {
        return Path.Combine(
            GetLegacyTldModsDirectory(),
            "Config",
            "Mod Settings",
            "M-ultiTool");
    }

    private static void ForceMultiToolConfigPathField(
        Assembly assembly,
        object? instance,
        string configDirectory)
    {
        try
        {
            var configType = assembly.GetType(
                "MultiTool.Modules.Config",
                throwOnError: false);

            if (configType is null)
                return;

            var field = configType.GetField(
                "configPath",
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);

            if (field is null || field.FieldType != typeof(string))
                return;

            var target = field.IsStatic
                ? null
                : (instance is not null && configType.IsInstanceOfType(instance) ? instance : null);

            if (!field.IsStatic && target is null)
                return;

            field.SetValue(target, configDirectory);
            _activeLegacyOverlay?._logger?.LogInfo(
                "HorizonLoader: M-ultiTool configPath forced to directory: " +
                configDirectory);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool configPath field force skipped: " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static void EmbeddedMultiToolSetConfigPathPrefix(
        object __instance,
        ref string path)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var assembly = __instance?.GetType().Assembly;
            var configDirectory = GetMultiToolConfigDirectory();
            Directory.CreateDirectory(configDirectory);

            path = configDirectory;
            if (assembly is not null)
                ForceMultiToolConfigPathField(assembly, __instance, configDirectory);

            overlay.EnsureMultiToolConfigMirrors(
                assembly?.Location,
                null,
                null);
            overlay._logger?.LogInfo(
                "HorizonLoader: M-ultiTool SetConfigPath normalized to directory: " +
                configDirectory);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool SetConfigPath prefix skipped: " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static void EmbeddedMultiToolLoadFromConfigFilePrefix(
        object __instance)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var assembly = __instance?.GetType().Assembly;
            var configDirectory = GetMultiToolConfigDirectory();
            Directory.CreateDirectory(configDirectory);

            if (assembly is not null)
                ForceMultiToolConfigPathField(assembly, __instance, configDirectory);

            overlay.EnsureMultiToolConfigMirrors(
                assembly?.Location,
                null,
                null);
            overlay._logger?.LogInfo(
                "HorizonLoader: M-ultiTool loadFromConfigFile pre-hook forced config directory: " +
                configDirectory);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool loadFromConfigFile prefix skipped: " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static bool EmbeddedMultiToolOnLoadPrefix(object __instance)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            var assembly = __instance?.GetType().Assembly;
            return overlay is null || assembly is null || overlay.EnsureMultiToolBootstrapped(assembly, __instance);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool OnLoad prerequisite prefix failed: " +
                UnwrapLegacyException(ex).Message);
            return true;
        }
    }

    private static bool EmbeddedMultiToolGuiRendererUpdatePrefix(object __instance)
    {
        try
        {
            var assembly = __instance?.GetType().Assembly;
            if (assembly is not null)
            {
                _activeLegacyOverlay?.EnsureMultiToolBootstrapped(assembly, null);
            }
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool GUIRenderer.Update() prerequisite prefix failed: " +
                UnwrapLegacyException(ex).Message);
        }

        return true;
    }

    private static bool EmbeddedMultiToolToggleMenuPrefix(object __instance)
    {
        try
        {
            var assembly = __instance?.GetType().Assembly;
            if (assembly is not null)
                _activeLegacyOverlay?.EnsureMultiToolBootstrapped(assembly, null);

            var mainType = FindLegacyType("mainscript");
            var mainField = mainType?.GetField(
                "M",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            var main = mainField?.GetValue(null);
            if (main is null)
                return false;

            var menu = GetMemberValue(mainType!, main, "menu");
            if (menu is null)
                return false;

            return GetMemberValue(menu.GetType(), menu, "gameObject") is UnityEngine.GameObject gameObject &&
                   gameObject != null;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool ToggleMenu prerequisite check failed: " +
                UnwrapLegacyException(ex).Message);
            return false;
        }
    }

    private static Exception? EmbeddedMultiToolGuiRendererUpdateFinalizer(Exception? __exception)
    {
        if (__exception is null || !(__exception is NullReferenceException))
            return __exception;

        LogMultiToolHarmonyErrorOnce("GUIRenderer.Update.NullReferenceException", __exception);
        return null;
    }

    private static Exception? EmbeddedMultiToolToggleMenuFinalizer(Exception? __exception)
    {
        if (__exception is null || !(__exception is NullReferenceException))
            return __exception;

        LogMultiToolHarmonyErrorOnce("GUIRenderer.ToggleMenu.NullReferenceException", __exception);
        return null;
    }

    private static void LogMultiToolHarmonyErrorOnce(string key, Exception exception)
    {
        var overlay = _activeLegacyOverlay;
        if (overlay is null || !overlay._multiToolHarmonyErrorKeys.Add(key))
            return;

        overlay._logger?.LogWarning(
            "HorizonLoader: swallowed one M-ultiTool Harmony " + key +
            " to keep the legacy callback alive: " +
            UnwrapLegacyException(exception));
    }

    private void PatchEmbeddedMultiToolUiMethods(
        Assembly multiToolAssembly,
        Type harmonyType,
        Type harmonyMethodType)
    {
        if (_multiToolUiHarmonyInstalled)
            return;

        var guiRendererType = multiToolAssembly.GetType("MultiTool.Modules.GUIRenderer", false);
        var multiToolType = multiToolAssembly.GetType("MultiTool.MultiTool", false);
        var updatePrefix = GetType().GetMethod(nameof(EmbeddedMultiToolGuiRendererUpdatePrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var updateFinalizer = GetType().GetMethod(nameof(EmbeddedMultiToolGuiRendererUpdateFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
        var togglePrefix = GetType().GetMethod(nameof(EmbeddedMultiToolToggleMenuPrefix), BindingFlags.Static | BindingFlags.NonPublic);
        var toggleFinalizer = GetType().GetMethod(nameof(EmbeddedMultiToolToggleMenuFinalizer), BindingFlags.Static | BindingFlags.NonPublic);
        var onLoadPrefix = GetType().GetMethod(nameof(EmbeddedMultiToolOnLoadPrefix), BindingFlags.Static | BindingFlags.NonPublic);

        if (guiRendererType is null || multiToolType is null ||
            updatePrefix is null || updateFinalizer is null ||
            togglePrefix is null || toggleFinalizer is null || onLoadPrefix is null)
        {
            _logger?.LogWarning("HorizonLoader: M-ultiTool UI Harmony prerequisites are incomplete.");
            return;
        }

        var patched = 0;
        var update = guiRendererType.GetMethod("Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (update is not null && update.ReturnType == typeof(void) && update.GetParameters().Length == 0)
        {
            ApplyEmbeddedHarmonyPatch(harmonyType, harmonyMethodType, update, updatePrefix, null, updateFinalizer);
            patched++;
        }

        var toggleMenu = guiRendererType.GetMethod("ToggleMenu", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (toggleMenu is not null && toggleMenu.ReturnType == typeof(void) && toggleMenu.GetParameters().Length == 1)
        {
            ApplyEmbeddedHarmonyPatch(harmonyType, harmonyMethodType, toggleMenu, togglePrefix, null, toggleFinalizer);
            patched++;
        }

        var onLoad = multiToolType.GetMethod("OnLoad", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (onLoad is not null && onLoad.ReturnType == typeof(void) && onLoad.GetParameters().Length == 0)
        {
            ApplyEmbeddedHarmonyPatch(harmonyType, harmonyMethodType, onLoad, onLoadPrefix, null);
            patched++;
        }

        if (patched > 0)
        {
            _multiToolUiHarmonyInstalled = true;
            _logger?.LogInfo(
                "HorizonLoader: M-ultiTool UI Harmony patches installed: GUIRenderer.Update Prefix/Finalizer, ToggleMenu Prefix/Finalizer, MultiTool.OnLoad Prefix.");
        }
    }

    private static bool EnsureMultiToolOnLoadPrerequisites(Assembly assembly, object? modInstance)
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

            var loadingReady = EnsureMultiToolLoadingObject(assembly);
            var stylingReady = BootstrapMultiToolStyling(assembly);

            var checks = new[]
            {
                ("MultiTool.MultiTool.Renderer", GetMemberValue(multiToolType, null, "Renderer") ?? GetMemberValue(multiToolType, modInstance, "Renderer")),
                ("MultiTool.MultiTool.Configuration", GetMemberValue(multiToolType, null, "Configuration") ?? GetMemberValue(multiToolType, modInstance, "Configuration")),
                ("MultiTool.MultiTool.Binds", GetMemberValue(multiToolType, null, "Binds") ?? GetMemberValue(multiToolType, modInstance, "Binds")),
                ("MultiTool.MultiTool.mod", GetMemberValue(multiToolType, null, "mod")),
                ("TLDLoader.ModLoader.loading", loadingReady ? GetMultiToolLoadingObject(assembly) : null),
                ("MultiTool.Modules.GUIRenderer.Tabs", rendererType is null ? null : GetMemberValue(rendererType, renderer, "Tabs")),
                ("MultiTool.Utilities.UI.Styling._hasInitialised", stylingReady ? true : null)
            };

            var allReady = true;
            foreach (var check in checks)
            {
                var ready = check.Item2 is not null;
                if (!ready)
                    allReady = false;
                _activeLegacyOverlay?._logger?.LogInfo(
                    "HorizonLoader: M-ultiTool prerequisite " + check.Item1 +
                    "=" + (ready ? "ready" : "NULL") + ".");
            }

            return allReady;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogWarning(
                "HorizonLoader: M-ultiTool OnLoad prerequisite reflection failed: " +
                UnwrapLegacyException(ex));
            return false;
        }
    }

    private static Type? FindLegacyType(string fullName)
    {
        return AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(fullName, false))
            .FirstOrDefault(type => type is not null);
    }

    private static UnityEngine.GameObject? GetMultiToolLoadingObject(Assembly assembly)
    {
        try
        {
            var modLoaderType = FindLegacyType("TLDLoader.ModLoader");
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

    private static bool EnsureMultiToolLoadingObject(Assembly assembly)
    {
        try
        {
            var modLoaderType = FindLegacyType("TLDLoader.ModLoader");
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
            _activeLegacyOverlay?._logger?.LogWarning(
                "HorizonLoader: created fallback TLDLoader.ModLoader.loading GameObject for M-ultiTool.");
            return field.GetValue(null) is UnityEngine.GameObject assigned && assigned != null;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool loading GameObject initialization skipped: " +
                UnwrapLegacyException(ex).Message);
            return false;
        }
    }

    private static bool BootstrapMultiToolStyling(Assembly assembly)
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
            _activeLegacyOverlay?._logger?.LogInfo(
                "HorizonLoader: M-ultiTool Utilities.UI.Styling.Bootstrap() " +
                (ready ? "completed." : "returned without _hasInitialised=true."));
            return ready;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogWarning(
                "HorizonLoader: M-ultiTool Styling.Bootstrap() failed: " +
                UnwrapLegacyException(ex));
            return false;
        }
    }

    private bool EnsureMultiToolBootstrapped(Assembly assembly, object? modInstance = null)
    {
        if (_multiToolBootstrapped)
            return true;

        _multiToolBootstrapped = true;
        try
        {
            EnsureMultiToolConfigMirrors(
                assembly.Location,
                null,
                GetMultiToolConfigDirectory());
            SeedMultiToolConfigurationPathMembers(
                assembly,
                GetMultiToolConfigDirectory(),
                modInstance);
            EnsureMultiToolOnLoadPrerequisites(assembly, modInstance);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: M-ultiTool one-time bootstrap failed: " +
                UnwrapLegacyException(ex).Message);
            return false;
        }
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

            object? value = CreateCollectionForMember(memberType);
            if (value is null && typeof(ScriptableObject).IsAssignableFrom(memberType))
            {
                try { value = ScriptableObject.CreateInstance(memberType); } catch { }
            }

            if (value is null && !memberType.IsAbstract && !memberType.IsInterface)
            {
                try { value = Activator.CreateInstance(memberType, true); } catch { }
            }

            return value is not null && TrySetMember(ownerType, owner, memberName, value);
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureMultiToolF1MenuState(Assembly assembly, object? modInstance = null)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var multiToolType = assembly.GetType(
                "MultiTool.MultiTool",
                throwOnError: false);
            if (multiToolType is not null)
            {
                var mainMenuField = multiToolType.GetField(
                    "isOnMainMenu",
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic);

                if (mainMenuField is not null && mainMenuField.FieldType == typeof(bool))
                {
                    if (mainMenuField.IsStatic)
                    {
                        mainMenuField.SetValue(null, false);
                    }
                    else if (modInstance is not null && multiToolType.IsInstanceOfType(modInstance))
                    {
                        mainMenuField.SetValue(modInstance, false);
                    }
                }

                var loadedField = multiToolType.GetField(
                    "loaded",
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic);
                if (loadedField is not null && loadedField.FieldType == typeof(bool))
                {
                    if (loadedField.IsStatic)
                    {
                        loadedField.SetValue(null, true);
                    }
                    else if (modInstance is not null && multiToolType.IsInstanceOfType(modInstance))
                    {
                        loadedField.SetValue(modInstance, true);
                    }
                }

                var rendererObject = GetMemberValue(multiToolType, modInstance, "Renderer") ??
                                     GetMemberValue(multiToolType, null, "Renderer");
                if (rendererObject is Behaviour rendererBehaviour)
                    rendererBehaviour.enabled = true;
                else if (rendererObject is not null)
                    TrySetMember(rendererObject.GetType(), rendererObject, "enabled", true);
            }

            var rendererTypes = GetLoadableTypesForLegacyAssembly(assembly)
                .Where(type =>
                    string.Equals(type.FullName, "MultiTool.Modules.GUIRenderer", StringComparison.Ordinal) ||
                    string.Equals(type.Name, "GUIRenderer", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            var enabledCount = 0;
            foreach (var rendererType in rendererTypes)
            {
                var field = rendererType.GetField(
                    "enabled",
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic);

                if (field is null || field.FieldType != typeof(bool))
                    continue;

                if (field.IsStatic)
                {
                    field.SetValue(null, true);
                    enabledCount++;
                    continue;
                }

                foreach (var candidate in UnityEngine.Object.FindObjectsOfType(rendererType))
                {
                    if (candidate is null)
                        continue;

                    field.SetValue(candidate, true);
                    enabledCount++;
                }

                if (modInstance is not null && rendererType.IsInstanceOfType(modInstance))
                {
                    field.SetValue(modInstance, true);
                    enabledCount++;
                }
            }

            overlay._logger?.LogInfo(
                "HorizonLoader: M-ultiTool F1 state forced: isOnMainMenu=false; loaded=true; GUIRenderer.enabled=true; rendererFields=" +
                enabledCount.ToString(CultureInfo.InvariantCulture) + ".");
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool F1 state force skipped: " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static void EmbeddedMultiToolConfigOperationPrefix(
        MethodBase __originalMethod,
        object __instance)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var assembly = __originalMethod.DeclaringType?.Assembly;
            if (assembly is null)
                return;

            overlay.EnsureMultiToolConfigMirrors(assembly.Location, null, null);
            var configDirectory = GetMultiToolConfigDirectory();
            overlay.EnsureMultiToolBootstrapped(assembly, __instance);
            ForceMultiToolConfigPathField(assembly, __instance, configDirectory);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: M-ultiTool config operation pre-hook skipped for " +
                __originalMethod.DeclaringType?.FullName + "." + __originalMethod.Name +
                ": " + UnwrapLegacyException(ex).Message);
        }
    }

    private static void EmbeddedLegacyModConfigPathPostfix(
        MethodBase __originalMethod,
        object __instance,
        object[] __args,
        ref string __result)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            object? mod = null;
            if (__instance is not null && IsLegacyTldModType(__instance.GetType()))
                mod = __instance;

            if (mod is null)
                mod = (__args ?? Array.Empty<object>())
                    .FirstOrDefault(argument =>
                        argument is not null && IsLegacyTldModType(argument.GetType()));

            if (mod is null)
                return;

            var isSettingsFolder =
                __originalMethod.Name.IndexOf("Settings", StringComparison.OrdinalIgnoreCase) >= 0 ||
                __originalMethod.Name.IndexOf("ModConfig", StringComparison.OrdinalIgnoreCase) >= 0;

            var resolved = overlay.ResolveEmbeddedLegacyModConfigFolder(
                mod,
                isSettingsFolder,
                (__args ?? Array.Empty<object>())
                    .OfType<string>()
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)));

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                var normalizedName = NormalizeLegacyFieldName(__originalMethod.Name);
                if (normalizedName.IndexOf("configpath", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    normalizedName.IndexOf("path", StringComparison.OrdinalIgnoreCase) >= 0)
                    __result = Path.Combine(resolved, "Config.json");
                else
                    __result = resolved;
            }
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: generic TLDLoader config-path postfix skipped for " +
                __originalMethod.DeclaringType?.FullName + "." + __originalMethod.Name + ": " +
                UnwrapLegacyException(ex).Message);
        }
    }

    private static void EmbeddedModConfigFolderPostfix(
        MethodBase __originalMethod,
        object[] __args,
        ref string __result)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return;

            var isSettingsFolder = __originalMethod.Name.IndexOf(
                "Settings",
                StringComparison.OrdinalIgnoreCase) >= 0;
            var mod = (__args ?? Array.Empty<object>())
                .FirstOrDefault(argument =>
                    argument is not null && IsLegacyTldModType(argument.GetType()));

            string? requestedIdentifier = null;
            if (mod is null)
                requestedIdentifier = (__args ?? Array.Empty<object>())
                    .OfType<string>()
                    .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

            if (mod is null)
            {
                if (string.IsNullOrWhiteSpace(requestedIdentifier))
                    return;

                var root = Path.Combine(
                    GetLegacyTldModsDirectory(),
                    "Config",
                    "Mod Settings");
                Directory.CreateDirectory(root);
                var folderName = ResolveLegacyModSettingsFolderName(
                    root,
                    new[] { requestedIdentifier! });
                __result = Path.Combine(
                    root,
                    SanitizeLegacyAssetFolderName(folderName));
                Directory.CreateDirectory(__result);
                return;
            }

            __result = overlay.ResolveEmbeddedLegacyModConfigFolder(
                mod,
                isSettingsFolder,
                requestedIdentifier);
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogError(
                "HorizonLoader: TLDLoader." + __originalMethod.Name +
                " config-folder postfix failed.\n" +
                UnwrapLegacyException(ex));
        }
    }

    private static bool EmbeddedLoadBundlePrefix(object[] __args, ref AssetBundle __result)
    {
        try
        {
            var overlay = _activeLegacyOverlay;
            if (overlay is null)
                return true;

            var bundleName = __args.OfType<string>().FirstOrDefault();
            if (string.IsNullOrWhiteSpace(bundleName))
                return true;

            var mod = __args.FirstOrDefault(argument =>
                argument is not null && IsLegacyTldModType(argument.GetType()));
            var modId = mod is null
                ? string.Empty
                : GetMemberValue(mod.GetType(), mod, "ID")?.ToString() ?? string.Empty;

            var path = overlay.FindEmbeddedLegacyBundlePath(modId, bundleName);
            if (string.IsNullOrWhiteSpace(path))
                return true;

            var bundle = AssetBundle.LoadFromFile(path);
            if (bundle is null)
                return true;

            __result = bundle;
            overlay._logger?.LogInfo(
                "HorizonLoader: resolved LoadAssets.LoadBundle('" + bundleName + "') to " + path);
            return false;
        }
        catch (Exception ex)
        {
            _activeLegacyOverlay?._logger?.LogDebug(
                "HorizonLoader: fallback LoadBundle resolver failed: " + UnwrapLegacyException(ex).Message);
            return true;
        }
    }

    private string? FindEmbeddedLegacyBundlePath(string modId, string bundleName)
    {
        var cacheKey = (modId ?? string.Empty) + "|" + bundleName;
        lock (_embeddedLegacyBundleCacheLock)
        {
            if (_embeddedLegacyBundlePathCache.TryGetValue(cacheKey, out var cached) && File.Exists(cached))
                return cached;
        }

        var modsRoot = GetLegacyTldModsDirectory();
        var roots = new[]
        {
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Core"),
            Path.Combine(Application.dataPath, "Managed", "TLDLoader_Settings"),
            Path.Combine(modsRoot, "Assets", SanitizeLegacyAssetFolderName(
                string.IsNullOrWhiteSpace(modId) ? "UnknownMod" : (modId ?? "UnknownMod"))),
            Path.Combine(modsRoot, "Assets"),
            modsRoot,
            Path.Combine(Directory.GetParent(Paths.PluginPath)?.Parent?.FullName ?? string.Empty, "BepInEx", "plugins")
        };
        var normalized = bundleName.Trim().Replace('/', Path.DirectorySeparatorChar)
            .Replace('\\', Path.DirectorySeparatorChar);
        var fileName = Path.GetFileName(normalized);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            fileName,
            Path.GetFileNameWithoutExtension(fileName)
        };

        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(root))
                continue;

            foreach (var candidate in new[]
            {
                Path.Combine(root, normalized),
                Path.Combine(root, fileName),
                Path.Combine(root, fileName + ".unity3d"),
                Path.Combine(root, fileName + ".bundle"),
                Path.Combine(root, fileName + ".assetbundle")
            }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(candidate))
                    continue;
                lock (_embeddedLegacyBundleCacheLock)
                    _embeddedLegacyBundlePathCache[cacheKey] = candidate;
                return candidate;
            }

            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    var name = Path.GetFileName(file);
                    if (!names.Contains(name) &&
                        !names.Contains(Path.GetFileNameWithoutExtension(name)))
                        continue;
                    lock (_embeddedLegacyBundleCacheLock)
                        _embeddedLegacyBundlePathCache[cacheKey] = file;
                    return file;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogDebug("HorizonLoader: fallback AssetBundle scan skipped " + root + ": " + ex.Message);
            }
        }

        return null;
    }

    private static void EmbeddedSaveLoadPostfix() =>
        _activeLegacyOverlay?.DispatchEmbeddedLegacySaveCallbacks();

    private void DispatchEmbeddedLegacySaveCallbacks()
    {
        if (_lastEmbeddedLegacySaveFrame == Time.frameCount)
            return;
        _lastEmbeddedLegacySaveFrame = Time.frameCount;
        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var mod = _embeddedLegacyMods[i];
            if (IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod))
                InvokeLegacyActions(mod, mod.OnSaveActions, "OnSave");
        }
    }

    private static bool IsLegacyTldModType(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
            if (current.FullName == "TLDLoader.Mod")
                return true;
        return false;
    }

    private void LoadTldLoaderAssetBundles()
    {
        var corePath = Path.Combine(
            Application.dataPath,
            "Managed",
            "TLDLoader_Core",
            "core.unity3d");
        var settingsPath = Path.Combine(
            Application.dataPath,
            "Managed",
            "TLDLoader_Settings",
            "settingsui.unity3d");

        try
        {
            if (_tldLoaderCoreAssetBundle is null && File.Exists(corePath))
            {
                _tldLoaderCoreAssetBundle = AssetBundle.LoadFromFile(corePath);
                _logger?.LogInfo(
                    "HorizonLoader: loaded TLDLoader_Core/core.unity3d: " +
                    (_tldLoaderCoreAssetBundle is null ? "failed" : "ok"));
            }
        }
        catch (Exception ex)
        {
            LogLegacyException("TLDLoader_Core/core.unity3d preload failed.", ex);
        }

        try
        {
            if (_tldLoaderSettingsAssetBundle is null && File.Exists(settingsPath))
            {
                _tldLoaderSettingsAssetBundle = AssetBundle.LoadFromFile(settingsPath);
                _logger?.LogInfo(
                    "HorizonLoader: loaded TLDLoader_Settings/settingsui.unity3d: " +
                    (_tldLoaderSettingsAssetBundle is null ? "failed" : "ok"));
            }
        }
        catch (Exception ex)
        {
            LogLegacyException("TLDLoader_Settings/settingsui.unity3d preload failed.", ex);
        }
    }

    private object? CreateLegacyLoaderHost(Type loaderType, string modsRoot, string coreAssetBundlePath)
    {
        if (_tldLoaderBootstrapped)
            return _tldLoaderLoaderInstance;

        // A TLDLoader loader should be a Unity component whenever possible so
        // its own Awake/Start lifecycle and Core asset initialization run under
        // the real Unity engine instead of being manually simulated.
        if (typeof(MonoBehaviour).IsAssignableFrom(loaderType))
        {
            GameObject? existingHost = null;
            Component? component = null;

            try
            {
                component = UnityEngine.Object.FindObjectOfType(loaderType) as Component;
            }
            catch
            {
                component = null;
            }

            if (component is not null)
            {
                existingHost = component.gameObject;
                _logger?.LogInfo("HorizonLoader: existing TLDLoader component found on " + existingHost.name + ".");
            }
            else
            {
                existingHost = new GameObject("TLDLoaderHost");
                existingHost.hideFlags = HideFlags.HideAndDontSave;
                existingHost.SetActive(false);
                UnityEngine.Object.DontDestroyOnLoad(existingHost);
                component = existingHost.AddComponent(loaderType);

                _logger?.LogInfo(
                    "HorizonLoader: created TLDLoaderHost with " +
                    loaderType.FullName + ".");
            }

            if (component is null)
                return null;

            // Populate state while the new host is inactive, before SetActive
            // dispatches Unity's Awake/OnEnable callbacks.
            PrepareLegacyLoaderConfiguration(loaderType, modsRoot, coreAssetBundlePath, component);
            _tldLoaderLoaderType = loaderType;
            _tldLoaderLoaderInstance = component;
            _tldLoaderLoaderHost = component.gameObject;
            _tldLoaderBootstrapped = true;
            SetEmbeddedLegacyModLoaderBasePaths();
            UnityEngine.Object.DontDestroyOnLoad(component.gameObject);
            InitializeTldLoaderModCollections();

            _logger?.LogInfo(
                "HorizonLoader: TLDLoader.Instance=" +
                (GetMemberValue(loaderType, null, "Instance") is null ? "null" : "set") +
                "; TLDLoader.Mods=" +
                (GetMemberValue(loaderType, null, "Mods") is null ? "null" : "set"));

            // Do not invoke Awake/Start manually on a MonoBehaviour: Unity's
            // lifecycle owns those calls. Prefer an explicit Init/Initialize
            // method when the loader exposes one.
            return component;
        }

        try
        {
            var instance = Activator.CreateInstance(loaderType);
            if (instance is null)
                return null;

            PrepareLegacyLoaderConfiguration(loaderType, modsRoot, coreAssetBundlePath, instance);
            _tldLoaderLoaderType = loaderType;
            _tldLoaderLoaderInstance = instance;
            _tldLoaderBootstrapped = true;
            SetEmbeddedLegacyModLoaderBasePaths();
            InitializeTldLoaderModCollections();
            return instance;
        }
        catch (Exception ex)
        {
            LogLegacyException("failed to create non-MonoBehaviour TLDLoader.ModLoader.", ex);
            return null;
        }
    }

    private void InvokeExplicitLoaderInitializer(Type loaderType, object instance)
    {
        // The inspected 2023 TLDLoader build has no ModLoader.Init()/Initialize().
        // Its native entry point is InitMainMenu(), which reuses modloaderinit,
        // assigns Instance and then synchronously runs Bootstrap().
        foreach (var methodName in new[] { "InitMainMenu", "Bootstrap" })
        {
            var method = loaderType.GetMethods(
                    BindingFlags.Static | BindingFlags.Instance |
                    BindingFlags.Public | BindingFlags.NonPublic)
                .FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, methodName, StringComparison.Ordinal) &&
                    candidate.GetParameters().Length == 0 &&
                    candidate.ReturnType == typeof(void));

            if (method is null)
                continue;

            try
            {
                if (method.IsStatic)
                    method.Invoke(null, null);
                else
                    method.Invoke(instance, null);

                SyncTldLoaderNativeInstance(loaderType, instance);
                InitializeTldLoaderModCollections();
                EnsureTldLoaderNativeGuiSkin();

                _logger?.LogInfo(
                    "HorizonLoader: called native TLDLoader.ModLoader." +
                    methodName + "() and synchronized native loader state.");
                return;
            }
            catch (Exception ex)
            {
                LogLegacyException(
                    "TLDLoader.ModLoader." + methodName + "() failed.",
                    ex);

                // InitMainMenu is authoritative for this 2023 build. If it
                // fails, do not immediately call Bootstrap as a second partial
                // initializer unless InitMainMenu does not exist at all.
                if (string.Equals(methodName, "InitMainMenu", StringComparison.Ordinal))
                    continue;

                return;
            }
        }

        // Compatibility fallback for older/newer TLDLoader releases that
        // actually expose Init()/Initialize()/Setup().
        foreach (var methodName in new[] { "Init", "Initialize", "Setup" })
        {
            var method = GetLegacyModMethod(loaderType, methodName);
            if (method is null)
                continue;

            try
            {
                method.Invoke(method.IsStatic ? null : instance, null);
                _logger?.LogInfo("HorizonLoader: called TLDLoader." + methodName + "().");
            }
            catch (Exception ex)
            {
                LogLegacyException("TLDLoader." + methodName + "() failed.", ex);
                throw;
            }

            return;
        }
    }

    private void SyncTldLoaderNativeInstance(Type loaderType, object fallbackInstance)
    {
        try
        {
            var current = GetMemberValue(loaderType, null, "Instance");
            if (current is UnityEngine.Object unityObject && unityObject == null)
                current = null;

            if (current is not null)
                _tldLoaderLoaderInstance = current;
            else if (_tldLoaderLoaderInstance is null)
                _tldLoaderLoaderInstance = fallbackInstance;

            if (_tldLoaderLoaderInstance is Component component)
            {
                _tldLoaderLoaderHost = component.gameObject;
                UnityEngine.Object.DontDestroyOnLoad(component.gameObject);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: could not synchronize TLDLoader.Instance after native initialization: " +
                ex.Message);
        }
    }

    private void EnsureTldLoaderNativeGuiSkin()
    {
        if (_tldLoaderGuiSkin != null || Time.unscaledTime < _nextTldLoaderGuiSkinRetryAt)
            return;
        _nextTldLoaderGuiSkinRetryAt = Time.unscaledTime + 1.5f;

        var loaderType = _tldLoaderLoaderType;
        if (loaderType is null)
            return;

        object? skin = GetMemberValue(loaderType, null, "guiskin");
        if (skin is not GUISkin)
            skin = ResolveTldLoaderGuiSkin();

        if (skin is not GUISkin)
        {
            try { skin = GUI.skin; }
            catch { skin = null; }
        }

        if (skin is not GUISkin usableSkin)
            return;

        TrySetMember(loaderType, null, "guiskin", usableSkin);
        TrySetMember(loaderType, null, "GUISkin", usableSkin);
        TrySetMember(loaderType, _tldLoaderLoaderInstance, "guiskin", usableSkin);
        TrySetMember(loaderType, _tldLoaderLoaderInstance, "GUISkin", usableSkin);
        _tldLoaderGuiSkin = usableSkin;
    }

    private void LoadEmbeddedLegacyMods()
    {
        _logger?.LogInfo(
            "HorizonLoader: ENTER LoadEmbeddedLegacyMods() " +
            "legacyGameModeConfigured=" + _legacyGameModeConfigured +
            "; loaderStarted=" + _embeddedLegacyLoaderStarted +
            "; scanRunning=" + _embeddedLegacyAssemblyScanRunning +
            "; ownerClaimed=" + _embeddedLegacyRuntimeOwnerClaimed +
            "; bootstrapComplete=" + _embeddedLegacyLoaderBootstrapComplete +
            "; subsystemsInitialized=" + _embeddedLegacySubsystemsInitialized + ".");

        if (!_legacyGameModeConfigured)
        {
            _logger?.LogInfo("HorizonLoader: LoadEmbeddedLegacyMods() returning: 2023 Legacy mode is not configured.");
            return;
        }

        if (_embeddedLegacyLoaderStarted ||
            _embeddedLegacyAssemblyScanRunning)
        {
            _logger?.LogInfo(
                "HorizonLoader: LoadEmbeddedLegacyMods() returning because " +
                (_embeddedLegacyLoaderStarted
                    ? "_embeddedLegacyLoaderStarted=true"
                    : "_embeddedLegacyAssemblyScanRunning=true") + ".");
            return;
        }

        // Ownership is claimed during the first bootstrap frame. Once the
        // persistent host has been created, the next frame must continue into
        // subsystem setup and the actual DLL scan.
        if (_embeddedLegacyRuntimeOwnerClaimed &&
            !_embeddedLegacyLoaderBootstrapComplete)
        {
            _logger?.LogInfo(
                "HorizonLoader: LoadEmbeddedLegacyMods() returning because legacy runtime ownership is claimed " +
                "but the persistent TLDLoader host bootstrap is not complete yet.");
            return;
        }

        var coreStatus = GetHorizonCoreLegacyRuntimeStatus();
        if (string.Equals(coreStatus, "Succeeded", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(coreStatus, "DelegatedToOverlay", StringComparison.OrdinalIgnoreCase))
        {
            _horizonCoreRuntimeDetected = true;
            _embeddedLegacyLoaderStarted = true;
            return;
        }

        _embeddedLegacyRuntimeOwnerClaimed = true;
        _logger?.LogInfo("HorizonLoader: claiming embedded 2023 Legacy TLDLoader runtime ownership.");

        // Do not block classic DLL discovery on the game's menu object graph.
        // Some 2023 builds create mainscript/menu/language after post-chain startup.
        if (!IsLegacyModStartupContextReady())
        {
            _logger?.LogInfo(
                "HorizonLoader: legacy startup context is not ready; continuing embedded TLDLoader startup without blocking classic DLL discovery.");
        }

        try
        {
            var loaderPath = Path.Combine(Application.dataPath, "Managed", "TLDLoader.dll");
            if (!File.Exists(loaderPath))
            {
                _logger?.LogInfo("HorizonLoader: TLDLoader.dll not found at " + loaderPath + "; classic TLDLoader mods will not be started.");
                _embeddedLegacyLoaderStarted = true;
                return;
            }

            _tldLoaderAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly =>
                {
                    try
                    {
                        return string.Equals(
                            assembly.GetName().Name,
                            "TLDLoader",
                            StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });

            if (_tldLoaderAssembly is null)
                _tldLoaderAssembly = Assembly.LoadFrom(loaderPath);

            _tldLoaderModType = _tldLoaderAssembly.GetType("TLDLoader.Mod", throwOnError: false);
            if (_tldLoaderModType is null)
            {
                _logger?.LogWarning("HorizonLoader: TLDLoader.dll was loaded but TLDLoader.Mod was not found.");
                _embeddedLegacyLoaderStarted = true;
                return;
            }

            var modsRoot = GetLegacyTldModsDirectory();
            _logger?.LogInfo("HorizonLoader: classic Mods folder: " + modsRoot);

            if (!Directory.Exists(modsRoot))
            {
                _logger?.LogInfo("HorizonLoader: legacy Mods directory does not exist: " + modsRoot);
                _embeddedLegacyLoaderStarted = true;
                return;
            }

            if (!_embeddedLegacyLoaderBootstrapComplete)
            {
                var coreAssetBundlePath = Path.Combine(
                    Application.dataPath,
                    "Managed",
                    "TLDLoader_Core",
                    "core.unity3d");

                var loaderType = FindLegacyLoaderType(_tldLoaderAssembly);
                if (loaderType is null)
                {
                    _logger?.LogWarning(
                        "HorizonLoader: TLDLoader.dll loaded, but no TLDLoader.ModLoader " +
                        "MonoBehaviour/loader type was found.");
                    _embeddedLegacyLoaderStarted = true;
                    return;
                }

                try
                {
                    LoadTldLoaderAssetBundles();
                    var loaderInstance = CreateLegacyLoaderHost(loaderType, modsRoot, coreAssetBundlePath);
                    if (loaderInstance is null)
                    {
                        _embeddedLegacyLoaderStarted = true;
                        return;
                    }

                    if (loaderInstance is Component loaderComponent)
                        UnityEngine.Object.DontDestroyOnLoad(loaderComponent.gameObject);

                    _embeddedLegacyLoaderBootstrapComplete = true;
                    _pendingLegacyModStart = true;
                    _pendingLegacyModStartFrame = Time.frameCount;
                    _logger?.LogInfo(
                        "HorizonLoader: TLDLoader host created. Legacy mod startup queued for the next persistent Update() frame " +
                        "(host frame " + Time.frameCount.ToString(CultureInfo.InvariantCulture) + ").");
                    return;
                }
                catch (Exception ex)
                {
                    var realEx = UnwrapLegacyException(ex);
                    LogLegacyException("TLDLoader bootstrap failed.", realEx);
                    QueueModFailure("TLDLoader", "Bootstrap: " + GetLegacyExceptionHeadline(realEx));
                    _embeddedLegacyLoaderStarted = true;
                    return;
                }
            }

            if (!_embeddedLegacySubsystemsInitialized && _tldLoaderAssembly is not null)
            {
                _logger?.LogInfo("HorizonLoader: legacy stage: InitializeEmbeddedTldLoaderSubsystems() starting.");
                InitializeEmbeddedTldLoaderSubsystems(_tldLoaderAssembly);
                _logger?.LogInfo("HorizonLoader: legacy stage: InitializeEmbeddedTldLoaderSubsystems() completed.");

                _logger?.LogInfo("HorizonLoader: legacy stage: PatchEmbeddedTldLoaderMethods() starting.");
                PatchEmbeddedTldLoaderMethods(_tldLoaderAssembly);
                _logger?.LogInfo("HorizonLoader: legacy stage: PatchEmbeddedTldLoaderMethods() completed.");

                if (_tldLoaderLoaderType is not null && _tldLoaderLoaderInstance is not null)
                {
                    _logger?.LogInfo("HorizonLoader: legacy stage: InvokeExplicitLoaderInitializer() starting.");
                    InvokeExplicitLoaderInitializer(_tldLoaderLoaderType, _tldLoaderLoaderInstance);
                    _logger?.LogInfo("HorizonLoader: legacy stage: InvokeExplicitLoaderInitializer() completed.");
                }

                if (_tldLoaderLoaderHost is not null && !_tldLoaderLoaderHost.activeSelf)
                {
                    _logger?.LogInfo("HorizonLoader: activating persistent TLDLoader host GameObject.");
                    _tldLoaderLoaderHost.SetActive(true);
                }

                InitializeTldLoaderModCollections();
                _embeddedLegacySubsystemsInitialized = true;
                _logger?.LogInfo(
                    "HorizonLoader: persistent Update() frame reached after TLDLoader host creation; continuing classic mod scan.");
            }

            string[] dllPaths;
            try
            {
                _logger?.LogInfo(
                    "HorizonLoader: starting full classic ModsFolder enumeration with Directory.GetFiles: " +
                    GetLegacyTldModsDirectory());

                _logger?.LogInfo("HorizonLoader: repairing duplicate .disabled suffixes before classic DLL scan.");
                RepairDuplicateDisabledSuffixesInClassicModsFolder(GetLegacyTldModsDirectory());
                _logger?.LogInfo("HorizonLoader: duplicate .disabled suffix repair completed.");

                var classicActiveDlls = ScanClassicModsFolder(
                    GetLegacyTldModsDirectory(),
                    out var allFileCount,
                    out var disabledFileCount,
                    out var skippedNonDllCount);

                _logger?.LogInfo(
                    "HorizonLoader: classic Mods folder enumeration completed. " +
                    "allFiles=" + allFileCount.ToString(CultureInfo.InvariantCulture) +
                    "; activeDlls=" + classicActiveDlls.Length.ToString(CultureInfo.InvariantCulture) +
                    "; disabledOrQuarantined=" + disabledFileCount.ToString(CultureInfo.InvariantCulture) +
                    "; nonDllSkipped=" + skippedNonDllCount.ToString(CultureInfo.InvariantCulture) + ".");

                var scanRoots = new[]
                {
                    GetLegacyTldModsDirectory(),
                    Paths.PluginPath,
                    Path.Combine(Paths.GameRootPath, "HorizonMods", "plugins")
                };

                var discoveredSet = new HashSet<string>(classicActiveDlls, StringComparer.OrdinalIgnoreCase);

                foreach (var root in scanRoots.Skip(1))
                {
                    if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                    {
                        _logger?.LogInfo("HorizonLoader: secondary legacy scan root unavailable: " + root);
                        continue;
                    }

                    try
                    {
                        var rootFiles = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
                        var rootDlls = rootFiles
                            .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                            .Where(path => !path.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase))
                            .Where(path => !string.Equals(Path.GetFileName(path), "HorizonInGameMenu.dll", StringComparison.OrdinalIgnoreCase))
                            .Where(path => !string.Equals(Path.GetFileName(path), "TLDLoader.dll", StringComparison.OrdinalIgnoreCase))
                            .ToArray();

                        _logger?.LogInfo(
                            "HorizonLoader: secondary legacy scan root " + root +
                            " contains allFiles=" + rootFiles.Length.ToString(CultureInfo.InvariantCulture) +
                            "; activeDlls=" + rootDlls.Length.ToString(CultureInfo.InvariantCulture) + ".");

                        foreach (var path in rootDlls)
                            discoveredSet.Add(path);
                    }
                    catch (Exception ex)
                    {
                        var rootEx = UnwrapLegacyException(ex);
                        _logger?.LogError(
                            "HorizonLoader: secondary legacy scan root failed: " + root + "\n" +
                            rootEx.ToString());
                    }
                }

                var discovered = discoveredSet
                    .Where(path => path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    .Where(path => !path.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                _logger?.LogInfo(
                    "HorizonLoader: legacy discovery produced " +
                    discovered.Length.ToString(CultureInfo.InvariantCulture) +
                    " candidate DLL(s) before dependency ordering.");

                dllPaths = LegacyAssemblyDependencyOrder.Sort(
                    discovered,
                    message => _logger?.LogInfo("HorizonLoader: " + message));

                _logger?.LogInfo(
                    "HorizonLoader: active classic DLL load queue contains " +
                    dllPaths.Length.ToString(CultureInfo.InvariantCulture) + " DLL(s).");

                foreach (var path in dllPaths)
                    _logger?.LogInfo("HorizonLoader: queued classic DLL: " + path);
            }
            catch (Exception ex)
            {
                var realEx = UnwrapLegacyException(ex);
                _logger?.LogError(
                    "HorizonLoader: classic DLL discovery failed.\n" + realEx.ToString());
                QueueModFailure("TLDLoader", "Перелік модів: " + GetLegacyExceptionHeadline(realEx));
                _embeddedLegacyLoaderStarted = true;
                return;
            }

            _embeddedLegacyAssemblyScanRunning = true;
            StartCoroutine(LoadEmbeddedLegacyAssemblies(dllPaths));
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            LogLegacyException("embedded TLDLoader initialization failed.", realEx);
            QueueModFailure("TLDLoader", "Bootstrap: " + GetLegacyExceptionHeadline(realEx));
            _embeddedLegacyLoaderStarted = true;
            _embeddedLegacyAssemblyScanRunning = false;
        }
    }

    private IEnumerator LoadEmbeddedLegacyAssemblies(string[] dllPaths)
    {
        IEnumerator? inner = null;
        try
        {
            inner = LoadEmbeddedLegacyAssembliesCore(dllPaths);
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogError("HorizonLoader: classic DLL coroutine could not be created.\n" + realEx.ToString());
            QueueModFailure("TLDLoader", "Coroutine: " + GetLegacyExceptionHeadline(realEx));
        }

        if (inner is null)
        {
            _embeddedLegacyLoaderStarted = true;
            _embeddedLegacyAssemblyScanRunning = false;
            yield break;
        }

        while (true)
        {
            bool hasNext;
            object? current = null;
            try
            {
                hasNext = inner.MoveNext();
                if (hasNext)
                    current = inner.Current;
            }
            catch (Exception ex)
            {
                var realEx = UnwrapLegacyException(ex);
                _logger?.LogError(
                    "HorizonLoader: unhandled exception while scanning/starting classic DLL mods.\n" +
                    realEx.ToString());
                QueueModFailure("TLDLoader", "Сканування/запуск: " + GetLegacyExceptionHeadline(realEx));
                break;
            }

            if (!hasNext)
                break;

            yield return current;
        }

        _embeddedLegacyLoaderStarted = true;
        _embeddedLegacyAssemblyScanRunning = false;
    }

    private string[] ScanClassicModsFolder(
        string modsRoot,
        out int allFileCount,
        out int disabledOrQuarantinedCount,
        out int skippedNonDllCount)
    {
        allFileCount = 0;
        disabledOrQuarantinedCount = 0;
        skippedNonDllCount = 0;

        _logger?.LogInfo("HorizonLoader: ENTER ScanClassicModsFolder(): " + modsRoot);

        try
        {
            if (!Directory.Exists(modsRoot))
            {
                _logger?.LogInfo("HorizonLoader: ScanClassicModsFolder() returning: directory does not exist: " + modsRoot);
                return Array.Empty<string>();
            }

            _logger?.LogInfo("HorizonLoader: ScanClassicModsFolder() calling Directory.GetFiles()...");
            var allFiles = Directory.GetFiles(modsRoot, "*", SearchOption.AllDirectories);
            allFileCount = allFiles.Length;

            _logger?.LogInfo(
                "HorizonLoader: Directory.GetFiles returned " +
                allFileCount.ToString(CultureInfo.InvariantCulture) +
                " file(s) from ModsFolder.");

            var activeDlls = new List<string>();
            foreach (var path in allFiles.OrderBy(value => value, StringComparer.OrdinalIgnoreCase))
            {
                _logger?.LogInfo("HorizonLoader: scanning classic file entry: " + path);

                try
                {
                    var fileName = Path.GetFileName(path);

                    if (fileName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                    {
                        disabledOrQuarantinedCount++;
                        _logger?.LogInfo(
                            "HorizonLoader: skipping disabled/quarantined classic file: " +
                            path + " (ends with .disabled).");
                        continue;
                    }

                    if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        skippedNonDllCount++;
                        _logger?.LogInfo("HorizonLoader: skipping non-DLL classic file: " + path);
                        continue;
                    }

                    if (string.Equals(fileName, "TLDLoader.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        _logger?.LogInfo("HorizonLoader: skipping TLDLoader loader binary: " + path);
                        continue;
                    }

                    activeDlls.Add(path);
                    _logger?.LogInfo("HorizonLoader: active classic .dll candidate: " + path);
                }
                catch (Exception ex)
                {
                    var realEx = UnwrapLegacyException(ex);
                    _logger?.LogError(
                        "HorizonLoader: exception while processing classic scan entry: " + path + "\n" +
                        realEx.ToString());
                }
            }

            _logger?.LogInfo(
                "HorizonLoader: EXIT ScanClassicModsFolder(): activeDlls=" +
                activeDlls.Count.ToString(CultureInfo.InvariantCulture) + ".");

            return activeDlls.ToArray();
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogError(
                "HorizonLoader: ScanClassicModsFolder() FAILED for " + modsRoot + "\n" +
                realEx.ToString());
            throw;
        }
    }

    private void RepairDuplicateDisabledSuffixesInClassicModsFolder(string modsRoot)
    {
        _logger?.LogInfo("HorizonLoader: ENTER RepairDuplicateDisabledSuffixesInClassicModsFolder(): " + modsRoot);

        try
        {
            if (!Directory.Exists(modsRoot))
            {
                _logger?.LogInfo(
                    "HorizonLoader: duplicate .disabled repair skipped because Mods directory does not exist: " +
                    modsRoot);
                return;
            }

            var allFiles = Directory.GetFiles(modsRoot, "*", SearchOption.AllDirectories);
            _logger?.LogInfo(
                "HorizonLoader: duplicate .disabled repair inspecting " +
                allFiles.Length.ToString(CultureInfo.InvariantCulture) + " file(s).");

            var configuredEnabledPaths = LoadLauncherEnabledLegacyModPaths();
            var repaired = 0;

            foreach (var sourcePath in allFiles)
            {
                if (CountTrailingDisabledSuffixes(sourcePath) < 2)
                    continue;

                try
                {
                    var activePath = RemoveTrailingDisabledSuffixes(sourcePath);
                    var canonicalDisabledPath = activePath + ".disabled";
                    var configuredEnabled = configuredEnabledPaths.Contains(
                        Path.GetFullPath(activePath));

                    _logger?.LogInfo(
                        "HorizonLoader: repairing duplicated .disabled file: " +
                        sourcePath + "; canonical=" + canonicalDisabledPath +
                        "; configEnabled=" + configuredEnabled + ".");

                    if (configuredEnabled)
                    {
                        if (File.Exists(activePath))
                        {
                            _logger?.LogWarning(
                                "HorizonLoader: cannot remove duplicated .disabled suffix automatically because active file already exists: " +
                                activePath);
                            continue;
                        }

                        File.Move(sourcePath, activePath);
                        repaired++;
                        _logger?.LogInfo(
                            "HorizonLoader: restored active legacy DLL from config-enabled duplicate: " +
                            activePath);
                    }
                    else
                    {
                        if (File.Exists(canonicalDisabledPath))
                        {
                            _logger?.LogWarning(
                                "HorizonLoader: canonical disabled file already exists; leaving duplicate untouched: " +
                                sourcePath);
                            continue;
                        }

                        File.Move(sourcePath, canonicalDisabledPath);
                        repaired++;
                        _logger?.LogInfo(
                            "HorizonLoader: collapsed duplicate disabled suffixes to: " +
                            canonicalDisabledPath);
                    }
                }
                catch (Exception ex)
                {
                    var realEx = UnwrapLegacyException(ex);
                    _logger?.LogError(
                        "HorizonLoader: failed to repair duplicated .disabled file: " +
                        sourcePath + "\n" + realEx.ToString());
                }
            }

            _logger?.LogInfo(
                "HorizonLoader: EXIT RepairDuplicateDisabledSuffixesInClassicModsFolder(); repaired=" +
                repaired.ToString(CultureInfo.InvariantCulture) + ".");
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogError(
                "HorizonLoader: duplicate .disabled repair scan failed for " + modsRoot + "\n" +
                realEx.ToString());
        }
    }

    private HashSet<string> LoadLauncherEnabledLegacyModPaths()
    {
        var enabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var configPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HorizonLoader",
                "config.json");

            if (!File.Exists(configPath))
            {
                _logger?.LogInfo("HorizonLoader: launcher config.json not found for duplicate .disabled state repair: " + configPath);
                return enabled;
            }

            using var stream = new FileStream(
                configPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            var serializer = new DataContractJsonSerializer(typeof(LegacyLauncherConfigSnapshot));
            if (serializer.ReadObject(stream) is not LegacyLauncherConfigSnapshot config ||
                config.InstalledModsMeta is null)
            {
                return enabled;
            }

            foreach (var entry in config.InstalledModsMeta)
            {
                var meta = entry.Value;
                if (meta is null || !meta.IsEnabled || string.IsNullOrWhiteSpace(meta.InstallPath))
                    continue;

                enabled.Add(Path.GetFullPath(RemoveTrailingDisabledSuffixes(meta.InstallPath)));

                var key = entry.Key ?? string.Empty;
                if (key.StartsWith("local:", StringComparison.OrdinalIgnoreCase))
                {
                    var localPath = key.Substring("local:".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(localPath))
                        enabled.Add(Path.GetFullPath(RemoveTrailingDisabledSuffixes(localPath)));
                }
            }

            _logger?.LogInfo(
                "HorizonLoader: loaded " +
                enabled.Count.ToString(CultureInfo.InvariantCulture) +
                " config-enabled legacy mod path(s) for duplicate .disabled repair.");
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogError(
                "HorizonLoader: failed to read launcher config.json for duplicate .disabled repair.\n" +
                realEx.ToString());
        }

        return enabled;
    }

    private static int CountTrailingDisabledSuffixes(string? value)
    {
        var count = 0;
        var current = value ?? string.Empty;
        while (current.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
        {
            count++;
            current = current.Remove(current.Length - ".disabled".Length);
        }

        return count;
    }

    private static string RemoveTrailingDisabledSuffixes(string? value)
    {
        var result = value ?? string.Empty;
        while (result.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
            result = result.Remove(result.Length - ".disabled".Length);

        return result;
    }

    [DataContract]
    private sealed class LegacyLauncherConfigSnapshot
    {
        [DataMember(Name = "InstalledModsMeta")]
        public Dictionary<string, LegacyLauncherModMetaSnapshot>? InstalledModsMeta { get; set; }
    }

    [DataContract]
    private sealed class LegacyLauncherModMetaSnapshot
    {
        [DataMember(Name = "InstallPath")]
        public string? InstallPath { get; set; }

        [DataMember(Name = "IsEnabled")]
        public bool IsEnabled { get; set; }
    }

    private IEnumerator LoadEmbeddedLegacyAssembliesCore(string[] dllPaths)
    {
        var loadedAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = dllPaths ?? Array.Empty<string>();
        var total = paths.Length;
        var processed = 0;
        if (total > 0)
            UpdateModProgressToast("Завантаження модів", 0, total, "Підготовка списку модів...");

        for (var i = 0; i < total; i++)
        {
            var dllPath = paths[i];
            UpdateModProgressToast(
                "Завантаження модів",
                processed,
                total,
                Path.GetFileNameWithoutExtension(dllPath));

            ProcessEmbeddedLegacyAssembly(dllPath, loadedAssemblies);

            processed++;
            UpdateModProgressToast(
                "Завантаження модів",
                processed,
                total,
                "Ініціалізовано: " + Path.GetFileNameWithoutExtension(dllPath));

            // Allow the active game frame and toast to render between modules.
            yield return null;
        }

        if (total > 0)
            UpdateModProgressToast(
                "Завантаження модів",
                processed,
                total,
                "Завантаження завершено; формування зведення...");

        try
        {
            InitializeTldLoaderModCollections();
            _logger?.LogInfo(
                "HorizonLoader: embedded TLDLoader runtime started " +
                _embeddedLegacyMods.Count.ToString(CultureInfo.InvariantCulture) +
                " classic mod instance(s).");
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            LogLegacyException("embedded TLDLoader finalization failed.", realEx);
            QueueModFailure("TLDLoader", "Фіналізація: " + GetLegacyExceptionHeadline(realEx));
        }

        _embeddedLegacyLoaderStarted = true;
        _embeddedLegacyAssemblyScanRunning = false;

        var activeScene = SceneManager.GetActiveScene();
        if (activeScene.IsValid() && activeScene.isLoaded &&
            _embeddedLegacySceneHandles.Add(activeScene.handle))
            InvokeEmbeddedLegacySceneCallbacks(activeScene.buildIndex, activeScene.name);
    }

    private void ProcessEmbeddedLegacyAssembly(
        string dllPath,
        HashSet<string> loadedAssemblies)
    {
        try
        {
            var fullPath = Path.GetFullPath(dllPath);
            if (!_embeddedLegacyModDlls.Add(fullPath))
                return;

            if (string.Equals(
                Path.GetFileName(dllPath),
                "TLDLoader.dll",
                StringComparison.OrdinalIgnoreCase))
            {
                _embeddedLegacyModDlls.Remove(fullPath);
                return;
            }

            _logger?.LogInfo("HorizonLoader: loading classic mod assembly: " + fullPath);

            Assembly assembly;
            var loadedThroughEmulator = ShouldUseLegacyCompatibilityEmulator();
            var rewrittenReferenceCount = 0;
            RegisterLegacyModDependencyDirectory(fullPath);
            try
            {
                if (loadedThroughEmulator)
                {
                    var sourceBytes = File.ReadAllBytes(fullPath);
                    var translatedBytes = LegacyEmulator.RewriteAssembly(
                        sourceBytes,
                        fullPath,
                        out rewrittenReferenceCount,
                        message => _logger?.LogInfo(message));
                    assembly = Assembly.Load(translatedBytes);
                    _logger?.LogInfo(
                        "HorizonLoader: compatibility emulator loaded " +
                        Path.GetFileName(fullPath) +
                        "; rewritten IL references=" +
                        rewrittenReferenceCount.ToString(CultureInfo.InvariantCulture) + ".");
                }
                else
                {
                    _logger?.LogInfo("HorizonLoader: Assembly.LoadFrom(" + fullPath + ") starting.");
                    assembly = Assembly.LoadFrom(fullPath);
                    _logger?.LogInfo("HorizonLoader: Assembly.LoadFrom(" + fullPath + ") completed.");
                }
            }
            catch (Exception ex)
            {
                _embeddedLegacyModDlls.Remove(fullPath);
                var realEx = UnwrapLegacyException(ex);
                LogLegacyException(
                    "failed to load classic mod assembly " +
                    Path.GetFileName(dllPath) + ".",
                    realEx);
                QueueModFailure(
                    Path.GetFileNameWithoutExtension(dllPath),
                    "Load: " + GetLegacyExceptionHeadline(realEx));
                return;
            }

            var assemblyIdentity = assembly.FullName ?? fullPath;
            if (!loadedAssemblies.Add(assemblyIdentity))
                return;

            if (IsMultiToolAssemblyIdentity(Path.GetFileNameWithoutExtension(fullPath), assembly.GetName().Name))
            {
                EnsureMultiToolConfigMirrors(fullPath, null, null);
                PatchEmbeddedMultiToolConfigurationMethods(assembly, fullPath);
                EnsureMultiToolF1MenuState(assembly);
            }

            Type[] types;
            try
            {
                types = assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types
                    .Where(type => type is not null)
                    .Cast<Type>()
                    .ToArray();

                foreach (var loaderError in ex.LoaderExceptions ?? Array.Empty<Exception>())
                {
                    if (loaderError is null)
                        continue;

                    _logger?.LogWarning(
                        "HorizonLoader: type load warning from " +
                        Path.GetFileName(dllPath) + ": " + loaderError.Message);
                    QueueModFailure(
                        Path.GetFileNameWithoutExtension(dllPath),
                        "Завантаження типів: " + GetLegacyExceptionHeadline(UnwrapLegacyException(loaderError)));
                }
            }

            foreach (var type in types
                .Where(type =>
                    type is not null &&
                    !type.IsAbstract &&
                    _tldLoaderModType is not null &&
                    _tldLoaderModType.IsAssignableFrom(type)))
            {
                try
                {
                    _logger?.LogInfo(
                        "HorizonLoader: creating TLDLoader.Mod instance " +
                        type.FullName + " from " + Path.GetFileName(dllPath) + ".");
                    var instance = Activator.CreateInstance(type);
                    if (instance is null)
                        throw new InvalidOperationException("Activator.CreateInstance returned null.");
                    _logger?.LogInfo("HorizonLoader: TLDLoader.Mod instance created: " + type.FullName + ".");
                    LogLegacyModLifecycleReflection(type, instance, Path.GetFileName(dllPath));

                    PrepareLegacyModInstance(type, instance, fullPath);
                    _logger?.LogInfo("HorizonLoader: adding " + type.FullName + " to TLDLoader.ModLoader.Mods/LoadedMods.");
                    AddLegacyModToLoader(instance);

                    var runtime = new LegacyTldModRuntime(
                        Path.GetFileNameWithoutExtension(dllPath),
                        fullPath,
                        type.FullName ?? type.Name,
                        instance,
                        CreateLegacyActions(
                            GetLegacyModMethods(type, "dbLoad", Type.EmptyTypes)
                                .Concat(GetLegacyModMethods(type, "DbLoad", Type.EmptyTypes))
                                .Concat(GetLegacyModMethods(type, "DBLoad", Type.EmptyTypes)),
                            instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnLoad", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "Update", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnUpdate", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "FixedUpdate", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "LateUpdate", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnGUI", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnSceneLoaded", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnMenuLoad", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnNewGame", Type.EmptyTypes), instance),
                        CreateLegacyActions(GetLegacyModMethods(type, "OnSave", Type.EmptyTypes), instance),
                        CreateLegacyIntActions(GetLegacyModMethods(type, "OnLevelWasLoaded", typeof(int)), instance));

                    _logger?.LogInfo(
                        "HorizonLoader: lifecycle hooks for " + type.FullName +
                        ": dbLoad=" + runtime.DbLoadActions.Length.ToString(CultureInfo.InvariantCulture) +
                        "; OnMenuLoad=" + runtime.OnMenuLoadActions.Length.ToString(CultureInfo.InvariantCulture) +
                        "; OnLoad=" + runtime.OnLoadActions.Length.ToString(CultureInfo.InvariantCulture) + ".");

                    PatchEmbeddedLegacyModLifecycleMethods(type);

                    var startupSucceeded = InvokeLegacyStartupHooks(
                        type,
                        instance,
                        Path.GetFileNameWithoutExtension(dllPath));

                    if (startupSucceeded)
                    {
                        _embeddedLegacyMods.Add(runtime);
                        _logger?.LogInfo(
                            "HorizonLoader: started TLDLoader.Mod " +
                            type.FullName + " from " + Path.GetFileName(dllPath));
                    }
                    else
                    {
                        RemoveLegacyModFromLoader(instance);
                    }
                }
                catch (Exception ex)
                {
                    var realEx = UnwrapLegacyException(ex);
                    LogLegacyModError(
                        Path.GetFileNameWithoutExtension(dllPath),
                        type.FullName ?? type.Name,
                        "OnLoad",
                        realEx);
                }
            }
        }
        catch (Exception ex)
        {
            var realEx = UnwrapLegacyException(ex);
            _logger?.LogWarning(
                "HorizonLoader: classic mod scan failed for " +
                Path.GetFileName(dllPath) + ": " + realEx.Message);
            QueueModFailure(
                Path.GetFileNameWithoutExtension(dllPath),
                "Завантаження: " + GetLegacyExceptionHeadline(realEx));
        }
    }

    private static MethodInfo? GetLegacyModMethod(Type type, string methodName) =>
        GetLegacyModMethods(type, methodName, Type.EmptyTypes).FirstOrDefault();

    private static MethodInfo[] GetLegacyModMethods(Type type, string methodName, params Type[] parameterTypes)
    {
        var methods = new List<MethodInfo>();
        var seenSignatures = new HashSet<string>(StringComparer.Ordinal);

        // Include private base-class hooks, while choosing derived overrides first.
        for (Type? current = type; current is not null && current != typeof(object); current = current.BaseType)
        {
            foreach (var method in current.GetMethods(LegacyModMethodBindingFlags | BindingFlags.DeclaredOnly))
            {
                if (!string.Equals(method.Name, methodName, StringComparison.Ordinal) ||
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

    private bool InvokeLegacyStartupHooks(Type type, object instance, string assemblyName)
    {
        var succeeded = true;
        foreach (var methodName in new[] { "SetupSettings", "Start", "Awake" })
        {
            foreach (var method in GetLegacyModMethods(type, methodName, Type.EmptyTypes))
            {
                try
                {
                    _logger?.LogInfo(
                        "HorizonLoader: invoking " + methodName + "() for TLDLoader.Mod " +
                        type.FullName + ".");
                    method.Invoke(instance, null);
                    if (instance.GetType().Assembly.GetName().Name?.IndexOf("MultiTool", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        EnsureMultiToolF1MenuState(instance.GetType().Assembly, instance);
                        EnsureMultiToolBootstrapped(
                            instance.GetType().Assembly,
                            instance);
                    }
                    _logger?.LogInfo(
                        "HorizonLoader: " + methodName + "() completed for TLDLoader.Mod " +
                        type.FullName + ".");
                }
                catch (Exception ex)
                {
                    succeeded = false;
                    LogLegacyModError(
                        assemblyName,
                        type.FullName ?? type.Name,
                        methodName,
                        UnwrapLegacyException(ex));
                    return false;
                }
            }
        }
        return succeeded;
    }

    private void RemoveLegacyModFromLoader(object instance)
    {
        if (_tldLoaderLoaderType is null)
            return;

        foreach (var name in new[] { "Mods", "LoadedMods" })
        {
            var staticCollection = GetMemberValue(_tldLoaderLoaderType, null, name);
            var instanceCollection = GetMemberValue(_tldLoaderLoaderType, _tldLoaderLoaderInstance, name);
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

    private bool InvokeLegacyActions(LegacyTldModRuntime mod, IEnumerable<Action> actions, string methodName)
    {
        if (mod.RuntimePaused || mod.IsCallbackPaused(methodName))
            return false;

        foreach (var action in actions)
        {
            try
            {
                _legacyExplicitCallbackDepth++;
                action();
                mod.RecordCallbackSuccess(methodName + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            }
            catch (Exception ex)
            {
                var streak = mod.RecordCallbackFailure(methodName + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
                LogLegacyModError(mod.AssemblyName, mod.TypeName, methodName, UnwrapLegacyException(ex));
                if (IsRecurringLegacyCallback(methodName) && streak >= 5)
                {
                    mod.PauseCallback(methodName);
                    _logger?.LogWarning(
                        "HorizonLoader: paused only " + methodName + " callback(s) for TLDLoader.Mod " +
                        mod.TypeName + " from " + mod.AssemblyName + " after 5 consecutive failures.");
                }
                else if (!IsRecurringLegacyCallback(methodName) && streak > 10)
                {
                    mod.RuntimePaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: paused TLDLoader.Mod " + mod.TypeName +
                        " from " + mod.AssemblyName + " after more than 10 consecutive " + methodName + " failures.");
                }
                return false;
            }
            finally
            {
                _legacyExplicitCallbackDepth = Math.Max(0, _legacyExplicitCallbackDepth - 1);
            }
        }

        return true;
    }

    private void InvokeLegacyIntActions(
        LegacyTldModRuntime mod,
        IEnumerable<Action<int>> actions,
        int value,
        string methodName)
    {
        if (mod.RuntimePaused)
            return;

        foreach (var action in actions)
        {
            try
            {
                action(value);
                mod.RecordCallbackSuccess(methodName + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
            }
            catch (Exception ex)
            {
                var streak = mod.RecordCallbackFailure(methodName + "|" + action.Method.Name + "|" + action.Method.MetadataToken);
                LogLegacyModError(mod.AssemblyName, mod.TypeName, methodName, UnwrapLegacyException(ex));
                if (streak > 10)
                {
                    mod.RuntimePaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: paused TLDLoader.Mod " + mod.TypeName +
                        " from " + mod.AssemblyName + " after more than 10 consecutive " + methodName + " failures.");
                }
                return;
            }
        }
    }

    private static bool IsRecurringLegacyCallback(string methodName) =>
        string.Equals(methodName, "Update", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(methodName, "OnUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(methodName, "FixedUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(methodName, "LateUpdate", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(methodName, "OnGUI", StringComparison.OrdinalIgnoreCase);

    private void LogLegacyModError(string assemblyName, string typeName, string methodName, Exception ex)
    {
        var key = assemblyName + "|" + typeName + "|" + methodName;
        var realEx = UnwrapLegacyException(ex);
        if (string.Equals(methodName, "OnGUI", StringComparison.OrdinalIgnoreCase))
            _legacyGuiErrorKeys.Add(key);
        var firstOccurrence = _legacyModErrorKeys.Add(key);
        if (!firstOccurrence)
            return;

        QueueModFailure(
            assemblyName,
            methodName + ": " + GetLegacyExceptionHeadline(realEx));
        if (firstOccurrence)
        {
            _logger?.LogError(
                "HorizonLoader: TLDLoader.Mod " + typeName +
                " from " + assemblyName +
                " threw from " + methodName + ".\n" +
                realEx.ToString());
        }
    }

    private void EnsureEmbeddedLegacyModConfigReady(LegacyTldModRuntime mod)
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
            _logger?.LogError(
                "HorizonLoader: config folder preparation failed for " +
                mod.TypeName + " from " + mod.DllPath + ".\n" +
                UnwrapLegacyException(ex));
        }
    }

    private void DispatchEmbeddedLegacyDatabaseLoadCallbacks()
    {
        var hasPending = false;
        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var candidate = _embeddedLegacyMods[i];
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
            if (Time.unscaledTime >= _nextEmbeddedLegacyDatabaseWaitLogAt)
            {
                _logger?.LogDebug(
                    "HorizonLoader: waiting to dispatch TLDLoader dbLoad() callbacks: " + waitReason);
                _nextEmbeddedLegacyDatabaseWaitLogAt = Time.unscaledTime + 10f;
            }
            return;
        }

        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var mod = _embeddedLegacyMods[i];
            if (mod.DatabaseLoadInvoked || mod.DbLoadActions.Length == 0)
                continue;
            EnsureEmbeddedLegacyModConfigReady(mod);

            // A database callback is a one-shot lifecycle stage. Do not retry a
            // partially executed callback every frame after a mod exception.
            mod.DatabaseLoadInvoked = true;
            _logger?.LogInfo(
                "HorizonLoader: TLDLoader.Mod dbLoad() readiness reached for " +
                mod.TypeName + " from " + mod.AssemblyName + ".");
            if (!LegacyTldDatabaseBridge.ShouldLoadInDatabase(
                mod.Instance.GetType(),
                mod.Instance,
                out var reason))
            {
                // Explicit LoadInDB=false is a successful opt-out. A broken
                // getter is not and must not expose the mod to Update callbacks.
                mod.DatabaseLoadSucceeded = !reason.StartsWith(
                    "LoadInDB getter failed",
                    StringComparison.OrdinalIgnoreCase);
                _logger?.LogDebug(
                    "HorizonLoader: skipped " + mod.TypeName +
                    " database callback because LoadInDB is disabled or unavailable: " + reason);
                continue;
            }

            _logger?.LogInfo(
                "HorizonLoader: invoking TLDLoader dbLoad() for " +
                mod.TypeName + " from " + mod.AssemblyName + ".");
            mod.DatabaseLoadSucceeded = InvokeLegacyActions(mod, mod.DbLoadActions, "dbLoad");
            if (!mod.DatabaseLoadSucceeded)
                continue;

            var compatibilityReport = LegacyTldDatabaseBridge.EnsureKuriAttachEverythingComponents(
                mod.Instance.GetType());
            if (!string.IsNullOrWhiteSpace(compatibilityReport))
                _logger?.LogInfo("HorizonLoader: " + compatibilityReport);
        }
    }

    private static bool IsEmbeddedLegacyModReadyForRuntimeCallbacks(LegacyTldModRuntime mod) =>
        !mod.RuntimePaused &&
        (mod.DbLoadActions.Length == 0 ||
         (mod.DatabaseLoadInvoked && mod.DatabaseLoadSucceeded));

    private bool HasPendingEmbeddedLegacyDatabaseCallbacks() =>
        _embeddedLegacyMods.Any(mod => mod.DbLoadActions.Length > 0 && !mod.DatabaseLoadInvoked);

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
                _logger?.LogDebug("HorizonLoader: player-controller type lookup failed: " +
                    UnwrapLegacyException(ex).Message);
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
            _logger?.LogDebug("HorizonLoader: player-controller probe failed: " +
                UnwrapLegacyException(ex).Message);
            _cachedLegacyPlayerControllerPresent = false;
        }

        return _cachedLegacyPlayerControllerPresent;
    }

    private bool EnsureEmbeddedLegacyMenuLoadBeforeWorldLoad(LegacyTldModRuntime mod)
    {
        if (mod.OnMenuLoadInvoked || mod.OnMenuLoadActions.Length == 0)
        {
            mod.OnMenuLoadInvoked = true;
            return true;
        }

        mod.OnMenuLoadInvoked = true;
        EnsureEmbeddedLegacyModConfigReady(mod);
        _logger?.LogInfo(
            "HorizonLoader: invoking TLDLoader.Mod OnMenuLoad() before OnLoad() for " +
            mod.TypeName + " from " + mod.AssemblyName + ".");
        return InvokeLegacyActions(mod, mod.OnMenuLoadActions, "OnMenuLoad");
    }

    private void UpdateEmbeddedLegacyWorldOnLoadCallbacks()
    {
        if (!ShouldDriveEmbeddedLegacyCallbacks() || _embeddedLegacyMods.Count == 0)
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
            for (var i = 0; i < _embeddedLegacyMods.Count; i++)
                _embeddedLegacyMods[i].OnLoadInvoked = false;
            return;
        }

        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var mod = _embeddedLegacyMods[i];
            if (!IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod) ||
                mod.OnLoadInvoked || mod.OnLoadActions.Length == 0)
                continue;

            EnsureEmbeddedLegacyMenuLoadBeforeWorldLoad(mod);
            mod.OnLoadInvoked = true;
            EnsureEmbeddedLegacyModConfigReady(mod);
            if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                EnsureMultiToolBootstrapped(mod.Instance.GetType().Assembly, mod.Instance);
            _logger?.LogInfo(
                "HorizonLoader: invoking TLDLoader.Mod OnLoad() for " +
                mod.TypeName + " from " + mod.AssemblyName +
                " (world Update() guarantee).");
            InvokeLegacyActions(mod, mod.OnLoadActions, "OnLoad");

            if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                EnsureMultiToolF1MenuState(mod.Instance.GetType().Assembly, mod.Instance);
        }
    }

    private void UpdateEmbeddedLegacyMods()
    {
        if (!ShouldDriveEmbeddedLegacyCallbacks())
            return;

        EnsureEmbeddedLegacyTldLoaderHostsActive();
        DispatchEmbeddedLegacyDatabaseLoadCallbacks();
        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var mod = _embeddedLegacyMods[i];
            if (!IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod))
                continue;

            InvokeLegacyActions(mod, mod.UpdateActions, "Update");
            InvokeLegacyActions(mod, mod.OnUpdateActions, "OnUpdate");
        }
    }

    private void FixedUpdateEmbeddedLegacyMods()
    {
        if (!ShouldDriveEmbeddedLegacyCallbacks())
            return;

        for (var i = 0; i < _embeddedLegacyMods.Count; i++)
        {
            var mod = _embeddedLegacyMods[i];
            if (IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod))
                InvokeLegacyActions(mod, mod.FixedUpdateActions, "FixedUpdate");
        }
    }

    private void OnGUIEmbeddedLegacyMods()
    {
        if (_creatorHideHud || !ShouldDriveEmbeddedLegacyCallbacks() || Event.current is null)
            return;

        EnsureEmbeddedLegacyTldLoaderHostsActive();
        DispatchEmbeddedTldLoaderModUiOnGui();

        GUISkin? previousSkin = null;
        var skinCaptured = false;
        try
        {
            EnsureTldLoaderNativeGuiSkin();
            previousSkin = GUI.skin;
            skinCaptured = true;
            if (!HasUsableLegacyGuiSkin(previousSkin) && HasUsableLegacyGuiSkin(_tldLoaderGuiSkin))
                GUI.skin = _tldLoaderGuiSkin;
        }
        catch
        {
            // A skin can be unavailable during the first IMGUI event.
        }

        try
        {
            for (var i = 0; i < _embeddedLegacyMods.Count; i++)
            {
                var mod = _embeddedLegacyMods[i];
                if (IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod))
                    InvokeLegacyActions(mod, mod.OnGUIActions, "OnGUI");
            }
        }
        finally
        {
            if (skinCaptured)
            {
                try { GUI.skin = previousSkin; }
                catch { }
            }
        }
    }

    private void DispatchEmbeddedTldLoaderModUiOnGui()
    {
        if (_tldLoaderAssembly is null || Event.current is null || _tldLoaderModUiPaused)
            return;

        if (_tldLoaderModUiActions.Length == 0)
        {
            ResolveEmbeddedTldLoaderModUiActions();
            if (_tldLoaderModUiActions.Length == 0)
                return;
        }

        var callbackFailed = false;
        foreach (var action in _tldLoaderModUiActions)
        {
            try
            {
                _legacyExplicitCallbackDepth++;
                action();
            }
            catch (Exception ex)
            {
                callbackFailed = true;
                _tldLoaderModUiFailureStreak++;
                if (_tldLoaderModUiFailureStreak == 1)
                {
                    _logger?.LogError(
                        "HorizonLoader: cached TLDLoader ModUI callback failed.\n" +
                        UnwrapLegacyException(ex));
                }

                if (_tldLoaderModUiFailureStreak > 10)
                {
                    _tldLoaderModUiPaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: TLDLoader ModUI callbacks paused after more than 10 consecutive failures.");
                }
                break;
            }
            finally
            {
                _legacyExplicitCallbackDepth = Math.Max(0, _legacyExplicitCallbackDepth - 1);
            }
        }

        if (!callbackFailed)
            _tldLoaderModUiFailureStreak = 0;
    }

    private void ResolveEmbeddedTldLoaderModUiActions()
    {
        if (Time.unscaledTime < _nextTldLoaderModUiResolveAt || _tldLoaderAssembly is null)
            return;

        _nextTldLoaderModUiResolveAt = Time.unscaledTime + 2f;
        try
        {
            var modUiType = GetLoadableTypesForLegacyAssembly(_tldLoaderAssembly)
                .FirstOrDefault(type =>
                    string.Equals(type.Name, "ModUI", StringComparison.OrdinalIgnoreCase) ||
                    (type.FullName ?? string.Empty).EndsWith(".ModUI", StringComparison.OrdinalIgnoreCase));

            if (modUiType is null)
                return;

            var instance = _tldLoaderSubsystemHost != null
                ? _tldLoaderSubsystemHost.GetComponent(modUiType)
                : null;
            var actions = new List<Action>();
            foreach (var method in modUiType.GetMethods(
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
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
                    if (action != null)
                        actions.Add(action);
                }
                catch (Exception ex)
                {
                    _logger?.LogDebug("HorizonLoader: could not cache ModUI." + method.Name + ": " + ex.Message);
                }
            }

            if (actions.Count > 0)
                _tldLoaderModUiActions = actions.ToArray();
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: TLDLoader ModUI reflection cache failed: " +
                UnwrapLegacyException(ex).Message);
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

    private bool IsLegacyModStartupContextReady()
    {
        if (_legacyStartupProbeFrame == Time.frameCount)
            return _legacyStartupProbeReady;

        _legacyStartupProbeFrame = Time.frameCount;
        _legacyStartupProbeReady = false;

        try
        {
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
            {
                try
                {
                    return string.Equals(
                        assembly.GetName().Name,
                        "Assembly-CSharp",
                        StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });
            var mainType = gameAssembly?.GetType("mainscript", throwOnError: false);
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

            var distanceRead = mainType.GetMethod(
                "DistanceRead",
                BindingFlags.Static | BindingFlags.Instance |
                BindingFlags.Public | BindingFlags.NonPublic);
            if (distanceRead is not null)
                distanceRead.Invoke(distanceRead.IsStatic ? null : mainInstance, null);

            _legacyStartupProbeReady = true;
            return true;
        }
        catch (Exception ex)
        {
            if (Time.unscaledTime >= _nextLegacyStartupProbeLogAt)
            {
                _logger?.LogDebug(
                    "HorizonLoader: waiting for the legacy game startup context: " +
                    UnwrapLegacyException(ex).Message);
                _nextLegacyStartupProbeLogAt = Time.unscaledTime + 10f;
            }
            return false;
        }
    }

    private static bool IsSpawnerLegacyGuiReady()
    {
        try
        {
            var gameAssembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
            {
                try
                {
                    return string.Equals(assembly.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase);
                }
                catch
                {
                    return false;
                }
            });
            var mainType = gameAssembly?.GetType("mainscript", throwOnError: false);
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

            var menuObject = GetMemberValue(menu.GetType(), menu, "Menu");
            if (menuObject is null)
                return false;

            if (menuObject is UnityEngine.Object unityMenuObject && unityMenuObject == null)
                return false;

            return HasUsableLegacyGuiSkin(GUI.skin);
        }
        catch
        {
            return false;
        }
    }

    private void InvokeEmbeddedLegacySceneCallbacks(int buildIndex, string? sceneName)
    {
        var isMenu = buildIndex == 0 ||
                     (sceneName ?? string.Empty).IndexOf("menu", StringComparison.OrdinalIgnoreCase) >= 0;
        var enteringGameWorld = !isMenu && !_embeddedLegacyWorldStarted;
        if (isMenu)
        {
            _embeddedLegacyWorldStarted = false;
            for (var i = 0; i < _embeddedLegacyMods.Count; i++)
                _embeddedLegacyMods[i].OnLoadInvoked = false;
        }
        else
        {
            _embeddedLegacyWorldStarted = true;
        }

        StartCoroutine(InvokeEmbeddedLegacySceneCallbacksRoutine(
            buildIndex,
            sceneName,
            isMenu,
            enteringGameWorld));
    }

    private IEnumerator InvokeEmbeddedLegacySceneCallbacksRoutine(
        int buildIndex,
        string? sceneName,
        bool isMenu,
        bool enteringGameWorld)
    {
        // Match the core runtime: never send scene callbacks while a mod is
        // still waiting for itemdatabase/dbLoad initialization.
        while (HasPendingEmbeddedLegacyDatabaseCallbacks())
        {
            DispatchEmbeddedLegacyDatabaseLoadCallbacks();
            if (HasPendingEmbeddedLegacyDatabaseCallbacks())
                yield return null;
        }

        var activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
            yield break;

        var readyMods = _embeddedLegacyMods
            .Where(IsEmbeddedLegacyModReadyForRuntimeCallbacks)
            .ToArray();
        var total = readyMods.Length;
        var phase = isMenu
            ? "Ініціалізація модів у меню"
            : "Ініціалізація модів у світі";
        var successful = 0;
        if (total > 0)
            UpdateModProgressToast(phase, 0, total, "Підготовка callback-ів...");

        for (var i = 0; i < total; i++)
        {
            var mod = readyMods[i];
            EnsureEmbeddedLegacyModConfigReady(mod);
            if (isMenu)
            {
                EnsureEmbeddedLegacyMenuLoadBeforeWorldLoad(mod);
            }
            else if (enteringGameWorld && !mod.OnLoadInvoked)
            {
                EnsureEmbeddedLegacyMenuLoadBeforeWorldLoad(mod);
                mod.OnLoadInvoked = true;
                if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                    EnsureMultiToolBootstrapped(mod.Instance.GetType().Assembly, mod.Instance);
                _logger?.LogInfo(
                    "HorizonLoader: invoking TLDLoader.Mod OnLoad() for " +
                    mod.TypeName + " from " + mod.AssemblyName + ".");
                InvokeLegacyActions(mod, mod.OnLoadActions, "OnLoad");
                if (IsMultiToolAssemblyIdentity(mod.AssemblyName, mod.TypeName))
                    EnsureMultiToolF1MenuState(mod.Instance.GetType().Assembly, mod.Instance);
            }

            InvokeLegacyIntActions(mod, mod.OnLevelWasLoadedActions, buildIndex, "OnLevelWasLoaded");
            InvokeLegacyActions(mod, mod.OnSceneLoadedActions, "OnSceneLoaded");
            if (enteringGameWorld)
                InvokeLegacyActions(mod, mod.OnNewGameActions, "OnNewGame");

            var errorPrefix = mod.AssemblyName + "|" + mod.TypeName + "|";
            var modFailed = _legacyModErrorKeys.Any(key =>
                key.StartsWith(errorPrefix, StringComparison.OrdinalIgnoreCase));
            if (!modFailed)
                successful++;

            UpdateModProgressToast(phase, i + 1, total, mod.AssemblyName);
            yield return null;
        }

        if (total > 0)
            CompleteModProgressToast(
                successful,
                total,
                null,
                "Помилки callback-ів доступні в меню модів (M).");
    }

    private List<string> ReadLegacyLoaderLogLines()
    {
        var result = new List<string>();
        try
        {
            var bepinExDirectory = Directory.GetParent(Paths.PluginPath)?.FullName;
            var root = string.IsNullOrWhiteSpace(bepinExDirectory)
                ? null
                : Directory.GetParent(bepinExDirectory)?.FullName;
            var logPaths = new List<string>();

            if (!string.IsNullOrWhiteSpace(root))
            {
                logPaths.Add(Path.Combine(root, "output_log.txt"));
                logPaths.Add(Path.Combine(root, "TheLongDrive_Data", "output_log.txt"));
                logPaths.Add(Path.Combine(root, "Player.log"));
            }

            // The primary HorizonCore legacy bridge writes lifecycle messages to BepInEx.
            if (!string.IsNullOrWhiteSpace(bepinExDirectory))
                logPaths.Add(Path.Combine(bepinExDirectory, "LogOutput.log"));

            foreach (var logPath in logPaths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(logPath)) continue;
                using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                const int maxBytes = 4 * 1024 * 1024;
                var count = (int)Math.Min(stream.Length, maxBytes);
                stream.Position = Math.Max(0L, stream.Length - count);
                var buffer = new byte[count];
                var readTotal = 0;
                while (readTotal < buffer.Length)
                {
                    var read = stream.Read(buffer, readTotal, buffer.Length - readTotal);
                    if (read <= 0) break;
                    readTotal += read;
                }
                result.AddRange(Encoding.UTF8.GetString(buffer, 0, readTotal)
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            }
        }
        catch (Exception ex) { _logger?.LogDebug("HorizonLoader: legacy log read failed: " + ex.Message); }
        return result;
    }

    private static bool IsBepInExInfoLine(string line) =>
        !string.IsNullOrWhiteSpace(line) &&
        line.IndexOf("[Info", StringComparison.OrdinalIgnoreCase) >= 0;

    private static bool IsLegacyModStartedInfoLine(string line) =>
        IsBepInExInfoLine(line) &&
        (line.IndexOf("started TLDLoader.Mod", StringComparison.OrdinalIgnoreCase) >= 0 ||
         line.IndexOf("Legacy TLDLoader.Mod started", StringComparison.OrdinalIgnoreCase) >= 0);

    private static bool IsLegacyModFailureLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line) || IsBepInExInfoLine(line))
            return false;

        return line.IndexOf("[Error", StringComparison.OrdinalIgnoreCase) >= 0 ||
               line.IndexOf("[Fatal", StringComparison.OrdinalIgnoreCase) >= 0 ||
               ContainsAny(line, "exception", "failed", "could not", "unable", "missing", "not loaded");
    }

    private static bool ContainsAny(string value, params string[] tokens)
    {
        foreach (var token in tokens)
            if (value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

private static string? FindPluginFailure(object pluginInfo, List<string> errors)
    {
        var identity = new List<string>();
        object? instance = null;
        try
        {
            var metadata = pluginInfo.GetType().GetProperty("Metadata")?.GetValue(pluginInfo);
            if (metadata is not null)
            {
                AddIdentity(identity, metadata.GetType().GetProperty("GUID")?.GetValue(metadata)?.ToString());
                AddIdentity(identity, metadata.GetType().GetProperty("Name")?.GetValue(metadata)?.ToString());
            }

            instance = pluginInfo.GetType().GetProperty("Instance")?.GetValue(pluginInfo);
            if (instance is not null)
            {
                AddIdentity(identity, instance.GetType().FullName);
                AddIdentity(identity, instance.GetType().Assembly.GetName().Name);
            }
        }
        catch
        {
            // Metadata matching is a best-effort compatibility path across BepInEx 5 builds.
        }

        if (instance is null)
            return "BepInEx не створив екземпляр плагіна — ініціалізація не завершилася.";

        foreach (var error in errors)
        {
            foreach (var token in identity)
            {
                if (token.Length >= 3 && ErrorReferencesPlugin(error, token))
                    return error;
            }
        }

        return null;
    }

    private static void AddIdentity(List<string> values, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) &&
            !values.Contains(value, StringComparer.OrdinalIgnoreCase))
            values.Add(value!);
    }

    private static bool ErrorReferencesPlugin(string error, string pluginName)
    {
        if (string.IsNullOrWhiteSpace(error) || string.IsNullOrWhiteSpace(pluginName))
            return false;

        if (error.IndexOf(pluginName, StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        static string Normalize(string value) =>
            new string(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        var normalizedName = Normalize(pluginName);
        return normalizedName.Length >= 4 &&
               Normalize(error).IndexOf(normalizedName, StringComparison.Ordinal) >= 0;
    }

    private static string FitToastDetail(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Плагін завершив ініціалізацію з помилкою.";

        var normalized = value.Replace("\r", " ").Replace("\n", " ").Trim();
        return normalized.Length <= 110 ? normalized : normalized.Substring(0, 107) + "...";
    }

    private static string FormatLegacyModFailureDetail(List<string> lines, int lineIndex)
    {
        if (lineIndex < 0 || lineIndex >= lines.Count)
            return "Мод викинув виняток. Перевір LogOutput.log.";

        var header = lines[lineIndex] ?? string.Empty;
        var threwAt = header.IndexOf("threw from ", StringComparison.OrdinalIgnoreCase);
        if (threwAt < 0)
            return FitToastDetail(header);

        var methodStart = threwAt + "threw from ".Length;
        var methodEnd = header.Length;
        for (var i = methodStart; i < header.Length; i++)
        {
            if (header[i] == '.' || header[i] == ':')
            {
                methodEnd = i;
                break;
            }
        }

        var methodName = header.Substring(methodStart, Math.Max(0, methodEnd - methodStart)).Trim();
        if (string.IsNullOrWhiteSpace(methodName))
            methodName = "Lifecycle";

        var exceptionLine = methodEnd < header.Length
            ? header.Substring(methodEnd + 1).Trim()
            : string.Empty;
        string? firstStackFrame = null;
        string? firstAnyStackFrame = null;

        var end = Math.Min(lines.Count, lineIndex + 12);
        for (var i = lineIndex + 1; i < end; i++)
        {
            var candidate = (lines[i] ?? string.Empty).Trim();
            if (candidate.Length == 0)
                continue;

            if (candidate.IndexOf("[Error", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("[Fatal", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("[Info", StringComparison.OrdinalIgnoreCase) >= 0 ||
                candidate.IndexOf("[Warning", StringComparison.OrdinalIgnoreCase) >= 0)
                break;

            if (exceptionLine.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) < 0 &&
                candidate.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0)
                exceptionLine = candidate;

            var frame = ExtractLegacyStackFrame(candidate);
            if (frame is null)
                continue;

            if (firstAnyStackFrame is null)
                firstAnyStackFrame = frame;

            if (frame.IndexOf("HorizonLoader", StringComparison.OrdinalIgnoreCase) < 0 &&
                frame.IndexOf("HorizonCore", StringComparison.OrdinalIgnoreCase) < 0 &&
                frame.IndexOf("TLDLoader", StringComparison.OrdinalIgnoreCase) < 0)
            {
                firstStackFrame = frame;
                break;
            }
        }

        var exceptionType = ExtractLegacyExceptionType(exceptionLine);
        var stackLocation = firstStackFrame ?? firstAnyStackFrame;
        if (!string.IsNullOrWhiteSpace(stackLocation))
            return FitToastDetail(methodName + ": " + exceptionType + " у " + stackLocation);

        var messageStart = exceptionLine.IndexOf(':');
        var exceptionMessage = messageStart >= 0
            ? exceptionLine.Substring(messageStart + 1).Trim()
            : string.Empty;
        if (exceptionMessage.Length > 0)
            return FitToastDetail(methodName + ": " + exceptionType + " — " + exceptionMessage);

        return FitToastDetail(methodName + ": " + exceptionType);
    }

    private static string ExtractLegacyExceptionType(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "Exception";

        var trimmed = value.Trim();
        var separator = trimmed.IndexOfAny(new[] { ':', ' ', '\t' });
        var token = separator >= 0 ? trimmed.Substring(0, separator) : trimmed;
        var lastDot = token.LastIndexOf('.');
        var shortName = lastDot >= 0 ? token.Substring(lastDot + 1) : token;
        return shortName.IndexOf("Exception", StringComparison.OrdinalIgnoreCase) >= 0
            ? shortName
            : "Exception";
    }

    private static string? ExtractLegacyStackFrame(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var at = value.IndexOf("at ", StringComparison.Ordinal);
        if (at < 0)
            return null;

        var frame = value.Substring(at + 3).Trim();
        var parenthesis = frame.IndexOf('(');
        if (parenthesis >= 0)
            frame = frame.Substring(0, parenthesis);

        frame = frame.Trim().TrimEnd(',', ';');
        return frame.Length == 0 ? null : frame;
    }

    private void QueueModFailure(string modName, string reason)
    {
        var normalizedName = GetModStatusKey(modName);
        if (string.IsNullOrWhiteSpace(normalizedName))
            normalizedName = "Unknown mod";

        var detail = string.IsNullOrWhiteSpace(reason)
            ? "Причину не вдалося визначити."
            : reason.Trim();
        RecordModFailure(normalizedName, detail);

        // One detailed toast per broken mod prevents repeated OnLoad/Update
        // exceptions from creating another wall of identical notifications.
        if (!_reportedModFailures.Add(normalizedName))
            return;

        _pendingPluginToasts.Enqueue(new PluginStatusToast(
            "✕ Помилка: " + normalizedName,
            FitToastDetail(detail) + " • Детальніше в лозі / Меню (M)",
            false));
    }

    private void RecordModFailure(string modName, string detail)
    {
        var key = GetModStatusKey(modName);
        if (string.IsNullOrWhiteSpace(key))
            return;

        if (_modFailureDetails.TryGetValue(key, out var previous) &&
            !string.IsNullOrWhiteSpace(previous) &&
            previous.IndexOf(detail, StringComparison.OrdinalIgnoreCase) < 0)
        {
            detail = previous + "\n" + detail;
        }

        if (detail.Length > 900)
            detail = detail.Substring(0, 897) + "...";

        _modFailureDetails[key] = detail;
        foreach (var mod in _mods)
        {
            if (string.Equals(mod.StatusKey, key, StringComparison.OrdinalIgnoreCase))
                mod.FailureDetail = detail;
        }

        RebuildFilteredMods();
    }

    private static string GetModStatusKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var name = value!.Trim();
        try
        {
            name = Path.GetFileName(name);
            if (name.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - ".disabled".Length);
            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                name = Path.GetFileNameWithoutExtension(name);
        }
        catch
        {
            // Preserve the original display identifier if it is not a filesystem path.
        }

        return name.Trim();
    }

    private void UpdateModProgressToast(string phase, int completed, int total, string currentMod)
    {
        if (total <= 0)
            return;

        if (_modProgressToast is null || !_activePluginToasts.Contains(_modProgressToast))
        {
            _modProgressToast = new PluginStatusToast(
                phase,
                string.Empty,
                false,
                true)
            {
                IsProgress = true,
                Lifetime = float.PositiveInfinity,
                StartedAt = Time.unscaledTime
            };
            _activePluginToasts.Add(_modProgressToast);
        }

        var safeCompleted = Mathf.Clamp(completed, 0, total);
        _modProgressToast.Message = phase + ": [" +
            safeCompleted.ToString(CultureInfo.InvariantCulture) + " / " +
            total.ToString(CultureInfo.InvariantCulture) + "]";
        _modProgressToast.Detail = string.IsNullOrWhiteSpace(currentMod)
            ? "Підготовка модів..."
            : "Ініціалізація: " + currentMod;
        _modProgressToast.Progress = Mathf.Clamp01((float)safeCompleted / total);
        _modProgressToast.IsProgress = true;
        _modProgressToast.IsSuccess = false;
        _modProgressToast.IsWarning = true;
        _modProgressToast.Lifetime = float.PositiveInfinity;
    }

    private void CompleteModProgressToast(
        int successfulCount,
        int totalCount,
        IEnumerable<string>? successfulNames = null,
        string? note = null)
    {
        if (totalCount <= 0)
        {
            if (_modProgressToast is not null)
                _activePluginToasts.Remove(_modProgressToast);
            _modProgressToast = null;
            return;
        }

        var toast = _modProgressToast;
        if (toast is null || !_activePluginToasts.Contains(toast))
        {
            toast = new PluginStatusToast(string.Empty, string.Empty, true);
            _modProgressToast = toast;
            _activePluginToasts.Add(toast);
        }

        var safeSuccess = Mathf.Clamp(successfulCount, 0, totalCount);
        var names = (successfulNames ?? Enumerable.Empty<string>())
            .OfType<string>()
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();
        var detailParts = new List<string>();
        if (names.Length > 0)
            detailParts.Add("Успішні: " + string.Join(", ", names));
        if (totalCount - safeSuccess > 0)
            detailParts.Add("Помилок: " + (totalCount - safeSuccess).ToString(CultureInfo.InvariantCulture) +
                            " • Деталі в меню (M)");
        if (!string.IsNullOrWhiteSpace(note))
            detailParts.Add(note!);
        if (detailParts.Count == 0)
            detailParts.Add("Детальніше в меню (M).");

        toast.Message = "Успішно завантажено: " +
            safeSuccess.ToString(CultureInfo.InvariantCulture) + " з " +
            totalCount.ToString(CultureInfo.InvariantCulture) + " модів";
        toast.Detail = FitToastDetail(string.Join(" • ", detailParts));
        toast.Progress = (float)safeSuccess / totalCount;
        toast.IsProgress = false;
        toast.IsSuccess = safeSuccess == totalCount;
        toast.IsWarning = safeSuccess != totalCount;
        toast.Lifetime = 4.7f;
        toast.StartedAt = Time.unscaledTime;
    }

    private void PollHorizonCoreProgress()
    {
        if (Time.unscaledTime < _nextCoreProgressPollAt)
            return;
        _nextCoreProgressPollAt = Time.unscaledTime + 0.5f;

        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrWhiteSpace(gameRoot))
            return;

        var path = Path.Combine(gameRoot, "HorizonCore", "progress.json");
        if (!File.Exists(path))
            return;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var serializer = new DataContractJsonSerializer(typeof(HorizonCoreProgressEntry));
            var progress = serializer.ReadObject(stream) as HorizonCoreProgressEntry;
            if (progress is null || progress.Total <= 0)
                return;

            if (progress.TimestampUtc < _coreStatusPollStartedUtc.AddMinutes(-1))
                return;

            var signature = string.Join("|",
                progress.Phase,
                progress.Completed.ToString(CultureInfo.InvariantCulture),
                progress.Total.ToString(CultureInfo.InvariantCulture),
                progress.Current,
                progress.IsComplete.ToString(),
                progress.TimestampUtc.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            if (string.Equals(signature, _lastCoreProgressSignature, StringComparison.Ordinal))
                return;
            _lastCoreProgressSignature = signature;

            var phase = string.IsNullOrWhiteSpace(progress.Phase)
                ? "Завантаження модів"
                : progress.Phase;
            if (progress.IsComplete &&
                phase.IndexOf("Ініціалізація", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                CompleteModProgressToast(
                    progress.SuccessCount,
                    progress.Total,
                    null,
                    progress.FailureCount > 0
                        ? "Помилок: " + progress.FailureCount.ToString(CultureInfo.InvariantCulture) + " • Деталі в меню (M)"
                        : "Ініціалізацію завершено.");
            }
            else
            {
                // Keep the single startup progress toast alive until the final
                // aggregated status scan completes; do not show a second DLL summary.
                UpdateModProgressToast(
                    phase,
                    progress.Completed,
                    progress.Total,
                    progress.IsComplete ? "Завантаження завершено; перевірка статусу..." : progress.Current);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: HorizonCore progress read failed: " + ex.Message);
        }
    }

    private void PollHorizonCoreStatusFailures()
    {
        if (Time.unscaledTime < _nextCoreStatusPollAt)
            return;
        _nextCoreStatusPollAt = Time.unscaledTime + 1.0f;

        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName;
        if (string.IsNullOrWhiteSpace(gameRoot))
            return;

        var path = Path.Combine(gameRoot, "HorizonCore", "status.json");
        if (!File.Exists(path))
            return;

        try
        {
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var serializer = new DataContractJsonSerializer(typeof(List<HorizonCoreStatusEntry>));
            var entries = serializer.ReadObject(stream) as List<HorizonCoreStatusEntry>;
            if (entries is null)
                return;

            var recentCutoff = DateTimeOffset.UtcNow.AddMinutes(-3);
            foreach (var entry in entries)
            {
                if (entry.Success || entry.TimestampUtc < recentCutoff)
                    continue;
                QueueModFailure(entry.Id, entry.Message);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("HorizonLoader: HorizonCore runtime errors read failed: " + ex.Message);
        }
    }

    private void UpdatePluginToastQueue()
    {
        for (var i = _activePluginToasts.Count - 1; i >= 0; i--)
        {
            var toast = _activePluginToasts[i];
            if (toast.IsProgress || Time.unscaledTime - toast.StartedAt < toast.Lifetime)
                continue;

            if (ReferenceEquals(_modProgressToast, toast))
                _modProgressToast = null;
            _activePluginToasts.RemoveAt(i);
        }

        if (_pendingPluginToasts.Count == 0 ||
            _activePluginToasts.Count >= 4 ||
            Time.unscaledTime < _nextPluginToastAt)
            return;

        var next = _pendingPluginToasts.Dequeue();
        next.StartedAt = Time.unscaledTime;
        _activePluginToasts.Add(next);
        _nextPluginToastAt = Time.unscaledTime + 0.85f;
    }

    private void DrawPluginToasts()
    {
        if (_creatorHideHud || _overlayRenderPaused || _toastRenderPaused || _activePluginToasts.Count == 0)
            return;

        try
        {
            EnsureStyles();
            var previousColor = GUI.color;
            var previousDepth = GUI.depth;
            GUI.depth = -1100;

            try
            {
                const float width = 440f;
                const float height = 82f;
                const float gap = 9f;
                var safeWidth = Mathf.Min(width, Mathf.Max(220f, Screen.width - 24f));

                for (var i = 0; i < _activePluginToasts.Count; i++)
                {
                    var toast = _activePluginToasts[i];
                    var elapsed = Time.unscaledTime - toast.StartedAt;
                    var fadeIn = Mathf.Clamp01(elapsed / 0.28f);
                    var fadeOut = toast.IsProgress
                        ? 1f
                        : Mathf.Clamp01((toast.Lifetime - elapsed) / 0.65f);
                    var alpha = Mathf.Min(fadeIn, fadeOut);
                    var slide = (1f - fadeIn) * 18f;
                    var rect = new Rect(
                        Screen.width - safeWidth - 18f + slide,
                        18f + i * (height + gap),
                        safeWidth,
                        height);

                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    GUI.DrawTexture(rect, _cardTexture!, ScaleMode.StretchToFill, false);

                    var statusColor = toast.IsProgress
                        ? AccentColor
                        : (toast.IsWarning ? YellowColor : (toast.IsSuccess ? GreenColor : RedColor));
                    GUI.color = new Color(statusColor.r, statusColor.g, statusColor.b, alpha);
                    GUI.DrawTexture(new Rect(rect.x, rect.y, 4f, rect.height), Texture2D.whiteTexture);

                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    OverlayGUILabel(
                        new Rect(rect.x + 16f, rect.y + 7f, safeWidth - 62f, 27f),
                        toast.Message,
                        _bodyStyle!);
                    OverlayGUILabel(
                        new Rect(rect.x + 16f, rect.y + 34f, safeWidth - 32f, toast.IsProgress ? 22f : 39f),
                        toast.Detail,
                        _mutedStyle!);

                    if (toast.IsProgress)
                    {
                        var progressRect = new Rect(rect.x + 16f, rect.yMax - 14f, safeWidth - 32f, 6f);
                        GUI.color = new Color(0.18f, 0.21f, 0.27f, alpha);
                        GUI.DrawTexture(progressRect, Texture2D.whiteTexture);
                        GUI.color = new Color(AccentColor.r, AccentColor.g, AccentColor.b, alpha);
                        GUI.DrawTexture(
                            new Rect(progressRect.x, progressRect.y, progressRect.width * toast.Progress, progressRect.height),
                            Texture2D.whiteTexture);
                    }

                    if (OverlayGUIButton(
                        new Rect(rect.xMax - 35f, rect.y + 10f, 26f, 26f),
                        "×",
                        _closeStyle!))
                    {
                        _activePluginToasts.RemoveAt(i);
                        var current = Event.current;
                        if (current != null) current.Use();
                        i--;
                        continue;
                    }

                    var evt = Event.current;
                    if (evt != null && rect.Contains(evt.mousePosition) &&
                        (evt.type == EventType.MouseDown || evt.type == EventType.MouseUp ||
                         evt.type == EventType.MouseDrag || evt.type == EventType.ScrollWheel))
                        evt.Use();
                }
            }
            finally
            {
                GUI.color = previousColor;
                GUI.depth = previousDepth;
            }

            _toastRenderFailureStreak = 0;
            _toastRenderFailureLogged = false;
        }
        catch (Exception ex)
        {
            _toastRenderFailureStreak++;
            if (!_toastRenderFailureLogged)
            {
                _toastRenderFailureLogged = true;
                _logger?.LogWarning(
                    "HorizonLoader: plugin toast OnGUI render failed: " +
                    ex.GetType().Name + ": " + ex.Message);
            }

            if (_toastRenderFailureStreak > 10)
            {
                _toastRenderPaused = true;
                _logger?.LogWarning(
                    "HorizonLoader: toast drawing paused after more than 10 consecutive failures.");
            }
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("HorizonLoader-InGameOverlay/1.1");
        return client;
    }

    private bool ShouldDriveEmbeddedLegacyCallbacks()
    {
        if (!_embeddedLegacyRuntimeOwnerClaimed || !_embeddedLegacyLoaderStarted)
            return false;

        var status = GetHorizonCoreLegacyRuntimeStatus();
        return !string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase);
    }

    private void EnsureEmbeddedLegacyTldLoaderHostsActive()
    {
        if (_embeddedHostMaintenancePaused)
            return;

        try
        {
            if (_tldLoaderLoaderHost is not null && !_tldLoaderLoaderHost.activeSelf)
            {
                _tldLoaderLoaderHost.SetActive(true);
                _logger?.LogInfo("HorizonLoader: reactivated TLDLoader host GameObject for legacy callbacks.");
            }

            if (_tldLoaderLoaderInstance is Behaviour loaderBehaviour &&
                !loaderBehaviour.enabled)
            {
                loaderBehaviour.enabled = true;
                _logger?.LogInfo("HorizonLoader: re-enabled TLDLoader ModLoader component for legacy callbacks.");
            }

            if (_tldLoaderSubsystemHost is not null && !_tldLoaderSubsystemHost.activeSelf)
            {
                _tldLoaderSubsystemHost.SetActive(true);
                _logger?.LogInfo("HorizonLoader: reactivated TLDLoader Keybind/ModSettings/ModUI subsystem host.");
            }

            if (_tldLoaderLoaderType is not null &&
                _legacySubsystemDiagnosticKeys.Add("loader-state"))
            {
                LogLegacyLoaderLifecycleDiagnostics();
            }
            _embeddedHostMaintenanceFailureStreak = 0;
            _embeddedHostMaintenanceFailureLogged = false;
        }
        catch (Exception ex)
        {
            _embeddedHostMaintenanceFailureStreak++;
            if (!_embeddedHostMaintenanceFailureLogged)
            {
                _embeddedHostMaintenanceFailureLogged = true;
                _logger?.LogWarning("HorizonLoader: failed to maintain TLDLoader callback hosts: " + UnwrapLegacyException(ex));
            }
            if (_embeddedHostMaintenanceFailureStreak > 10)
            {
                _embeddedHostMaintenancePaused = true;
                _logger?.LogWarning("HorizonLoader: TLDLoader host maintenance paused after more than 10 consecutive failures.");
            }
        }
    }

    private void PatchEmbeddedLegacyModLifecycleMethods(Type modType)
    {
        if (_tldLoaderHarmony is null)
            return;

        var harmonyType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.Harmony", false))
            .FirstOrDefault(type => type is not null);
        var harmonyMethodType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType("HarmonyLib.HarmonyMethod", false))
            .FirstOrDefault(type => type is not null);
        var prefix = GetType().GetMethod(
            nameof(EmbeddedLegacyModLifecyclePrefix),
            BindingFlags.Static | BindingFlags.NonPublic);

        if (harmonyType is null || harmonyMethodType is null || prefix is null)
            return;

        var patched = 0;
        foreach (var methodName in new[]
        {
            "Update", "OnUpdate", "FixedUpdate", "LateUpdate", "OnGUI"
        })
        {
            foreach (var method in GetLegacyModMethods(
                modType,
                methodName,
                Type.EmptyTypes))
            {
                if (!_legacyLifecyclePatchMethods.Add(method))
                    continue;

                ApplyEmbeddedHarmonyPatch(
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
            _logger?.LogInfo(
                "HorizonLoader: lifecycle ownership patch installed for " +
                modType.FullName + ": " +
                patched.ToString(CultureInfo.InvariantCulture) +
                " recurring method(s). Native TLDLoader callback calls are suppressed; Horizon callback pump is the single owner.");
        }
    }

    private static bool EmbeddedLegacyModLifecyclePrefix(
        object __instance,
        MethodBase __originalMethod)
    {
        var overlay = _activeLegacyOverlay;
        if (overlay is null)
            return true;

        return overlay._legacyExplicitCallbackDepth > 0;
    }

    private void LogLegacyLoaderLifecycleDiagnostics()
    {
        try
        {
            if (_tldLoaderLoaderType is not null)
            {
                var loaderComponent = _tldLoaderLoaderInstance as Behaviour;
                _logger?.LogInfo(
                    "HorizonLoader: TLDLoader ModLoader lifecycle state: " +
                    "type=" + _tldLoaderLoaderType.FullName +
                    "; hostActive=" + (_tldLoaderLoaderHost?.activeSelf.ToString() ?? "null") +
                    "; enabled=" + (loaderComponent?.enabled.ToString() ?? "n/a") + ".");

                foreach (var methodName in new[] { "Update", "FixedUpdate", "LateUpdate", "OnGUI" })
                {
                    var method = _tldLoaderLoaderType.GetMethods(
                            BindingFlags.Instance | BindingFlags.Static |
                            BindingFlags.Public | BindingFlags.NonPublic)
                        .FirstOrDefault(candidate =>
                            string.Equals(candidate.Name, methodName, StringComparison.Ordinal) &&
                            candidate.GetParameters().Length == 0);

                    _logger?.LogInfo(
                        "HorizonLoader: TLDLoader.ModLoader." + methodName +
                        " declaration=" + (method?.DeclaringType?.FullName ?? "none") +
                        "; virtual=" + (method?.IsVirtual.ToString() ?? "n/a") + ".");
                }
            }

            var subsystemTypes = _tldLoaderAssembly?.GetTypes()
                .Where(type =>
                    type.Name.Equals("Keybind", StringComparison.OrdinalIgnoreCase) ||
                    type.Name.Equals("ModSettings", StringComparison.OrdinalIgnoreCase) ||
                    type.Name.Equals("ModUI", StringComparison.OrdinalIgnoreCase) ||
                    type.Name.Equals("SettingsUI", StringComparison.OrdinalIgnoreCase))
                .ToArray() ?? Array.Empty<Type>();

            foreach (var type in subsystemTypes)
            {
                var component = _tldLoaderSubsystemHost?.GetComponent(type);
                var methods = type.GetMethods(
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.Public | BindingFlags.NonPublic)
                    .Where(method =>
                        (method.Name == "Update" || method.Name == "OnGUI") &&
                        method.GetParameters().Length == 0)
                    .Select(method =>
                        (method.DeclaringType?.FullName ?? type.FullName ?? type.Name) +
                        "." + method.Name)
                    .Distinct()
                    .ToArray();

                _logger?.LogInfo(
                    "HorizonLoader: TLDLoader UI subsystem " + type.FullName +
                    ": MonoBehaviour=" + typeof(MonoBehaviour).IsAssignableFrom(type) +
                    "; hostActive=" + (_tldLoaderSubsystemHost?.activeSelf.ToString() ?? "null") +
                    "; componentEnabled=" + ((component as Behaviour)?.enabled.ToString() ?? "n/a") +
                    "; Update/OnGUI=" + (methods.Length == 0 ? "none" : string.Join(" | ", methods)) + ".");
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "HorizonLoader: TLDLoader lifecycle reflection diagnostics failed: " +
                UnwrapLegacyException(ex));
        }
    }

    private void LogLegacyModLifecycleReflection(
        Type modType,
        object instance,
        string assemblyFileName)
    {
        try
        {
            var interesting =
                assemblyFileName.IndexOf("ultiTool", StringComparison.OrdinalIgnoreCase) >= 0 ||
                (modType.FullName ?? string.Empty).IndexOf(
                    "MultiTool",
                    StringComparison.OrdinalIgnoreCase) >= 0;

            if (!interesting)
                return;

            _logger?.LogInfo(
                "HorizonLoader: reflection diagnostics for suspected M-ultiTool type " +
                modType.FullName + " from " + assemblyFileName + ".");

            foreach (var name in new[]
            {
                "OnLoad", "OnMenuLoad", "Update", "FixedUpdate", "LateUpdate", "OnGUI"
            })
            {
                var methods = GetLegacyModMethods(modType, name, Type.EmptyTypes)
                    .Select(method =>
                        (method.DeclaringType?.FullName ?? "<unknown>") + "." +
                        method.Name +
                        "; virtual=" + method.IsVirtual +
                        "; override=" + (method.GetBaseDefinition() != method))
                    .Distinct()
                    .ToArray();

                _logger?.LogInfo(
                    "HorizonLoader: M-ultiTool " + name +
                    " methods=" +
                    (methods.Length == 0 ? "none" : string.Join(" | ", methods)) + ".");
            }

            if (instance is Component component)
            {
                _logger?.LogInfo(
                    "HorizonLoader: M-ultiTool is a Unity Component; " +
                    "enabled=" + ((component as Behaviour)?.enabled.ToString() ?? "n/a") +
                    "; gameObjectActive=" + component.gameObject.activeSelf +
                    "; objectName=" + component.gameObject.name + ".");
            }
            else
            {
                _logger?.LogInfo("HorizonLoader: M-ultiTool instance is not a Unity Component.");
            }

            var nestedObjects = modType.GetNestedTypes(
                    BindingFlags.Public | BindingFlags.NonPublic)
                .Where(type => typeof(MonoBehaviour).IsAssignableFrom(type))
                .Select(type => type.FullName ?? type.Name)
                .ToArray();

            _logger?.LogInfo(
                "HorizonLoader: M-ultiTool nested MonoBehaviours=" +
                (nestedObjects.Length == 0
                    ? "none"
                    : string.Join(", ", nestedObjects)) + ".");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(
                "HorizonLoader: M-ultiTool reflection diagnostics failed: " +
                UnwrapLegacyException(ex));
        }
    }

    private void Update()
    {
        if (!_creatorStudioRuntimePaused)
        {
            try
            {
                UpdateCreatorStudioRuntime();
                _creatorStudioUpdateFailureStreak = 0;
                _creatorStudioUpdateFailureLogged = false;
            }
            catch (Exception ex)
            {
                _creatorStudioUpdateFailureStreak++;
                if (!_creatorStudioUpdateFailureLogged)
                {
                    _creatorStudioUpdateFailureLogged = true;
                    _logger?.LogWarning("HorizonLoader: Creator Studio Update failed: " + UnwrapLegacyException(ex));
                }
                if (_creatorStudioUpdateFailureStreak > 10)
                {
                    _creatorStudioRuntimePaused = true;
                    ResetCreatorStudioRuntimeState();
                    _logger?.LogWarning("HorizonLoader: Creator Studio runtime paused after more than 10 consecutive Update failures.");
                }
            }
        }

        if (_optimizer != null)
        {
            try { _optimizer.Tick(); }
            catch (Exception ex)
            {
                _logger?.LogWarning("HorizonLoader: optimizer tick failed and was stopped: " + UnwrapLegacyException(ex));
                _optimizer.Dispose();
                _optimizer = null;
            }
        }

        if (_legacyCoreBootstrapProbePending &&
            Time.frameCount > _legacyCoreBootstrapProbeFrame)
        {
            var status = GetHorizonCoreLegacyRuntimeStatus();
            var coreSucceeded =
                string.Equals(status, "Succeeded", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "DelegatedToOverlay", StringComparison.OrdinalIgnoreCase);
            var coreUnavailable =
                string.Equals(status, "Failed", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Unavailable", StringComparison.OrdinalIgnoreCase);

            if (coreSucceeded)
            {
                _legacyCoreBootstrapProbePending = false;
                _horizonCoreRuntimeDetected = true;
                _embeddedLegacyLoaderStarted = true;
            }
            else if (coreUnavailable || Time.unscaledTime >= _legacyCoreBootstrapDeadline)
            {
                _legacyCoreBootstrapProbePending = false;
                _logger?.LogInfo(
                    "HorizonLoader: HorizonCore legacy bootstrap did not complete; falling back to embedded TLDLoader in persistent Update().");
                LoadEmbeddedLegacyMods();
            }
        }

        if (_pendingLegacyModStart &&
            Time.frameCount > _pendingLegacyModStartFrame)
        {
            _pendingLegacyModStart = false;
            _pendingLegacyModStartFrame = -1;
            _logger?.LogInfo(
                "HorizonLoader: persistent Update() frame reached after TLDLoader host creation; starting classic DLL scan now.");
            LoadEmbeddedLegacyMods();
        }

        if (!_horizonCoreRuntimeDetected && IsHorizonCoreRuntimeLoaded())
            _horizonCoreRuntimeDetected = true;

        if (_horizonCoreRuntimeDetected)
        {
            PollHorizonCoreProgress();
            PollHorizonCoreStatusFailures();
        }

        if (!_horizonCoreRuntimeDetected && !_embeddedLegacyLoaderStarted)
            LoadEmbeddedLegacyMods();

        if (!_embeddedRuntimeUpdatePaused)
        {
            try
            {
                UpdateEmbeddedLegacyWorldOnLoadCallbacks();
                UpdateEmbeddedLegacyMods();
                _embeddedRuntimeUpdateFailureStreak = 0;
                _embeddedRuntimeUpdateFailureLogged = false;
            }
            catch (Exception ex)
            {
                _embeddedRuntimeUpdateFailureStreak++;
                if (!_embeddedRuntimeUpdateFailureLogged)
                {
                    _embeddedRuntimeUpdateFailureLogged = true;
                    _logger?.LogWarning("HorizonLoader: embedded legacy runtime Update failed: " + UnwrapLegacyException(ex));
                }
                if (_embeddedRuntimeUpdateFailureStreak > 10)
                {
                    _embeddedRuntimeUpdatePaused = true;
                    _logger?.LogWarning("HorizonLoader: embedded legacy runtime Update paused after more than 10 consecutive internal failures.");
                }
            }
        }

        if (!_isOpen)
        {
            if (Input.GetKeyDown(KeyCode.M))
                ToggleOverlay();

            if (!_pluginStatusCheckStarted && Time.unscaledTime >= _statusFallbackAt)
                StartPluginStatusCheck();

            if (_activePluginToasts.Count > 0 || _pendingPluginToasts.Count > 0)
                UpdatePluginToastQueue();

            return;
        }

        var delta = Time.unscaledDeltaTime;
        if (delta > 0.0001f)
        {
            var instantFps = 1f / delta;
            _fps = Mathf.Lerp(_fps, instantFps, 1f - Mathf.Exp(-delta * 6f));
            _sessionSeconds += delta;
        }

        RefreshOverlayCaches();

        if (!_pluginStatusCheckStarted && Time.unscaledTime >= _statusFallbackAt)
            StartPluginStatusCheck();

        UpdatePluginToastQueue();

        if (Input.GetKeyDown(KeyCode.M))
            ToggleOverlay();

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        if (Input.GetKeyDown(KeyCode.Escape))
            SetOverlayVisible(false);
    }

    private void RefreshOverlayCaches()
    {
        var now = Time.unscaledTime;
        if (now >= _nextOverlaySnapshotAt)
        {
            _nextOverlaySnapshotAt = now + 0.75f;
            _horizonOnline?.Refresh();
            _cachedOnlineStatus = _horizonOnline?.Status;
            _legacyBugfixes?.Refresh();
            _cachedLegacyBugfixesStatus = _legacyBugfixes?.Status;
            _cachedPresenceConfigured = _onlinePresence?.IsConfigured ?? false;
            _cachedPresenceOnline = _onlinePresence?.LastHeartbeatSucceeded ?? false;
            _cachedPresenceCount = _onlinePresence?.OnlineCount ?? 0;
            _cachedInGameCount = _onlinePresence?.InGameCount ?? 0;
            UpdateHorizonOnlineDisplayCache();

            _renderScaler ??= HorizonRenderScaler.Ensure();
            if (_renderScaler != null)
            {
                _cachedRenderScalePercent = _renderScaler.Percent;
                _cachedRenderResolutionText = _renderScaler.ResolutionText;
                _renderScaleSliderValue = _cachedRenderScalePercent;
            }

            _cachedRenderScaleText = string.Format(
                CultureInfo.InvariantCulture,
                "Масштаб: {0}% • {1}",
                _cachedRenderScalePercent,
                _cachedRenderResolutionText);
        }

        if (now >= _nextOverlayTextRefreshAt)
        {
            _nextOverlayTextRefreshAt = now + 0.5f;
            var fps = _optimizer?.FramesPerSecond ?? _fps;
            var frameMs = _optimizer?.FrameTimeMilliseconds ?? 0f;
            var ramMb = ReadGameRamMegabytes();
            var ram = ramMb >= 1024f
                ? (ramMb / 1024f).ToString("0.0", CultureInfo.InvariantCulture) + " GB"
                : ramMb.ToString("0", CultureInfo.InvariantCulture) + " MB";

            _cachedTelemetryText = string.Format(
                CultureInfo.InvariantCulture,
                "FPS {0:0} • {1:0.0} ms • RAM {2}",
                fps,
                frameMs,
                ram);
            if (_fpsStyle != null)
                _fpsStyle.normal.textColor = GetFpsColor(Mathf.RoundToInt(fps));
        }

        if (now >= _nextOverlayClockRefreshAt)
        {
            _nextOverlayClockRefreshAt = now + 1f;
            _cachedClockText = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
            var session = TimeSpan.FromSeconds(_sessionSeconds);
            var sessionText = session.TotalHours >= 1
                ? string.Format(CultureInfo.InvariantCulture, "{0}h {1:00}m", (int)session.TotalHours, session.Minutes)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}m", session.Minutes);
            _cachedSessionText = "Сесія " + sessionText;
        }
    }

    private void UpdateHorizonOnlineDisplayCache()
    {
        _cachedPresenceSummary = _cachedPresenceConfigured && _cachedPresenceOnline
            ? string.Format(
                CultureInfo.CurrentCulture,
                "● Онлайн у Horizon: {0:N0} гравців",
                _cachedPresenceCount)
            : "● Онлайн у Horizon: локальний режим / офлайн";

        _cachedInGameSummary = _cachedPresenceConfigured && _cachedPresenceOnline
            ? string.Format(CultureInfo.CurrentCulture, "У грі зараз: {0:N0}", _cachedInGameCount)
            : "Presence endpoint не налаштований";

        var status = _cachedOnlineStatus;
        var multiplayer = status?.IsMultiplayerSession == true;
        _cachedMultiplayerSummary = multiplayer
            ? string.Format(
                CultureInfo.CurrentCulture,
                "Мультиплеєр: активний • гравців у сесії: {0}",
                Mathf.Max(1, status!.PlayerCount))
            : "Мультиплеєр: очікування мережевих об'єктів / віддалених гравців";
        _cachedProtectionSummary = status?.ProtectionStatus ?? "Захист: очікування";

        var modeIndex = Array.IndexOf(HorizonOnlineModes, status?.SmoothingMode ?? "Medium");
        if (modeIndex < 0)
            modeIndex = 2;

        _cachedOnlineModeSummary =
            "Режим " + HorizonOnlineLabels[modeIndex] +
            " • адаптивний Vector3.Lerp / Quaternion.Slerp • критичний телепорт > 18 м — миттєвий snap.";

        var remoteVehicles = status?.RemoteVehicleCount ?? 0;
        var protectedBodies = status?.ProtectedRigidbodyCount ?? 0;
        _cachedRemoteTransportSummary = string.Format(
            CultureInfo.CurrentCulture,
            "Зовнішній транспорт: {0} • захищених Rigidbody: {1}",
            remoteVehicles,
            protectedBodies);

        var protectionActive = multiplayer &&
                               status?.Enabled == true &&
                               modeIndex > 0;
        var protectionText = protectionActive ? "АКТИВНИЙ" : "очікування";
        _cachedAntiJitterSummary = "Anti-Jitter / Anti-Teleport: " + protectionText;
        _cachedAntiExplodeSummary = "Anti-Explode / Attachment Guard: " + protectionText;
    }

    private void ApplyHorizonOnlineSettings(bool enabled, string smoothingMode)
    {
        _horizonOnline?.SetSettings(enabled, smoothingMode);
        _cachedOnlineStatus = _horizonOnline?.Status;
        UpdateHorizonOnlineDisplayCache();
        _nextOverlaySnapshotAt = Time.unscaledTime + 0.75f;
    }

    private void SetRenderScalePercent(int percent)
    {
        _renderScaler ??= HorizonRenderScaler.Ensure();
        _renderScaler?.SetPercent(percent);
        _cachedRenderScalePercent = Mathf.Clamp(percent, HorizonRenderScaler.MinimumPercent, HorizonRenderScaler.MaximumPercent);
        _renderScaleSliderValue = _cachedRenderScalePercent;

        if (_renderScaler != null)
            _cachedRenderResolutionText = _renderScaler.ResolutionText;

        _cachedRenderScaleText = string.Format(
            CultureInfo.InvariantCulture,
            "Масштаб: {0}% • {1}",
            _cachedRenderScalePercent,
            _cachedRenderResolutionText);
        _nextOverlaySnapshotAt = Time.unscaledTime + 0.75f;
    }

    private void FixedUpdate()
    {
        FixedUpdateEmbeddedLegacyMods();
    }

    private void LateUpdate()
    {
        if (ShouldDriveEmbeddedLegacyCallbacks())
        {
            EnsureEmbeddedLegacyTldLoaderHostsActive();
            for (var i = 0; i < _embeddedLegacyMods.Count; i++)
            {
                var mod = _embeddedLegacyMods[i];
                if (IsEmbeddedLegacyModReadyForRuntimeCallbacks(mod))
                    InvokeLegacyActions(mod, mod.LateUpdateActions, "LateUpdate");
            }
        }

        if (!_isOpen)
            return;

        // The player camera controller may relock the cursor during Update.
        // LateUpdate runs after regular gameplay scripts and reasserts UI input.
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    private void ToggleOverlay()
    {
        if (_lastToggleFrame == Time.frameCount)
            return;

        _lastToggleFrame = Time.frameCount;
        SetOverlayVisible(!_isOpen);

        if (_isOpen)
        {
            EnsureWindowPosition();
            _nextOverlaySnapshotAt = 0f;
            _nextOverlayTextRefreshAt = 0f;
            _nextOverlayClockRefreshAt = 0f;
            RefreshMods();
            _ = LoadCatalogInBackground(false);
        }
    }

    private void SetOverlayVisible(bool visible)
    {
        if (_isOpen == visible)
            return;

        if (visible)
        {
            _overlayRenderPaused = false;
            _overlayRenderFailureStreak = 0;
            _overlayRenderFailureLogged = false;
            _toastRenderFailureStreak = 0;
            _toastRenderFailureLogged = false;
            _toastRenderPaused = false;
            _embeddedOnGuiBridgePaused = false;
            _embeddedOnGuiBridgeFailureStreak = 0;
            _embeddedOnGuiBridgeFailureLogged = false;
            _wasCursorVisible = Cursor.visible;
            _prevLockState = Cursor.lockState;
            _isOpen = true;
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }
        else
        {
            _isOpen = false;
            Cursor.visible = _wasCursorVisible;
            Cursor.lockState = _prevLockState;
        }
    }

    private void EnsureWindowPosition()
    {
        var availableWidth = Mathf.Max(320f, Screen.width - 24f);
        var availableHeight = Mathf.Max(240f, Screen.height - 24f);
        var desiredWidth = Mathf.Clamp(Screen.width * 0.78f, 760f, 1180f);
        var desiredHeight = Mathf.Clamp(Screen.height * 0.80f, 520f, 820f);
        var width = Mathf.Min(availableWidth, desiredWidth);
        var height = Mathf.Min(availableHeight, desiredHeight);

        // Resolution changes are handled without preserving stale coordinates.
        // Keeping the panel centered also gives every tab identical safe margins.
        _window = new Rect(
            (Screen.width - width) * 0.5f,
            (Screen.height - height) * 0.5f,
            width,
            height);
    }

    private void OnGUI()
    {
        var overlayDrawnAtFront = false;

        if (_overlayRenderPaused)
        {
            DrawPluginToasts();
            return;
        }

        // The Horizon overlay must never depend on the game camera, scene state,
        // TLDLoader initialization, or any legacy mod. Draw it first and isolate
        // Unity IMGUI state so a legacy mod cannot block the M overlay.
        if (_isOpen)
        {
            try
            {
                var previousDepth = GUI.depth;
                var previousMatrix = GUI.matrix;
                var previousColor = GUI.color;
                var previousBackground = GUI.backgroundColor;
                var previousContent = GUI.contentColor;
                var previousSkin = GUI.skin;

                try
                {
                    GUI.depth = -1000;
                    GUI.matrix = Matrix4x4.identity;
                    GUI.color = Color.white;
                    GUI.backgroundColor = Color.white;
                    GUI.contentColor = Color.white;

                    EnsureStyles();
                    EnsureWindowPosition();
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;

                    GUI.color = OverlayColor;
                    GUI.DrawTexture(
                        new Rect(0f, 0f, Screen.width, Screen.height),
                        Texture2D.whiteTexture);

                    GUI.color = Color.white;
                    _window = GUI.Window(
                        WindowId,
                        _window,
                        DrawWindow,
                        GUIContent.none,
                        _windowStyle!);

                    var e = Event.current;
                    if (e != null)
                    {
                        if (e.type != EventType.Used &&
                            (e.type == EventType.MouseDown ||
                             e.type == EventType.MouseUp ||
                             e.type == EventType.MouseDrag ||
                             e.type == EventType.ScrollWheel))
                            e.Use();

                        if (e.type == EventType.KeyDown || e.type == EventType.KeyUp)
                            e.Use();
                    }

                    overlayDrawnAtFront = true;
                    _overlayRenderFailureStreak = 0;
                    _overlayRenderFailureLogged = false;
                }
                finally
                {
                    GUI.skin = previousSkin;
                    GUI.depth = previousDepth;
                    GUI.matrix = previousMatrix;
                    GUI.color = previousColor;
                    GUI.backgroundColor = previousBackground;
                    GUI.contentColor = previousContent;
                }
            }
            catch (Exception ex)
            {
                _overlayRenderFailureStreak++;
                if (!_overlayRenderFailureLogged)
                {
                    _overlayRenderFailureLogged = true;
                    _logger?.LogWarning(
                        "HorizonLoader: front overlay OnGUI render failed: " +
                        ex.GetType().Name + ": " + ex.Message);
                }

                if (_overlayRenderFailureStreak > 10)
                {
                    _overlayRenderPaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: front overlay drawing paused after more than 10 consecutive render failures.");
                }
            }
        }

        // Only legacy-mod rendering depends on the game scene. Never let those
        // checks suppress the already-rendered Horizon M overlay.
        var activeScene = SceneManager.GetActiveScene();
        if (Time.unscaledTime < _legacyGuiReadyAt ||
            !activeScene.IsValid() ||
            !activeScene.isLoaded ||
            Event.current is null)
        {
            DrawPluginToasts();
            return;
        }

        if (!_embeddedOnGuiBridgePaused && ShouldDriveEmbeddedLegacyCallbacks())
        {
            try
            {
                // GUI.skin becomes available during IMGUI. Retry the native
                // TLDLoader skin before each legacy OnGUI pass.
                // Legacy skin discovery can touch asset bundles and reflection.
                // It is irrelevant while the modal Horizon overlay owns IMGUI.
                if (!_isOpen)
                {
                    if (_tldLoaderLoaderType is not null && _tldLoaderGuiSkin is null)
                        EnsureTldLoaderNativeGuiSkin();

                    OnGUIEmbeddedLegacyMods();
                }
                _embeddedOnGuiBridgeFailureStreak = 0;
                _embeddedOnGuiBridgeFailureLogged = false;
            }
            catch (Exception ex)
            {
                _embeddedOnGuiBridgeFailureStreak++;
                if (!_embeddedOnGuiBridgeFailureLogged)
                {
                    _embeddedOnGuiBridgeFailureLogged = true;
                    _logger?.LogWarning(
                        "HorizonLoader: embedded legacy OnGUI pass failed: " +
                        UnwrapLegacyException(ex));
                }
                if (_embeddedOnGuiBridgeFailureStreak > 10)
                {
                    _embeddedOnGuiBridgePaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: embedded legacy OnGUI bridge paused after more than 10 consecutive failures.");
                }
            }
        }

        if (!_isOpen && _activePluginToasts.Count == 0)
            return;

        // A legacy mod can alter GUI.matrix/depth/skin. Re-assert the front
        // overlay state on the same IMGUI event after legacy rendering as well.
        // This second pass is only needed when legacy rendering was allowed.
        if (_isOpen && !overlayDrawnAtFront)
        {
            try
            {
                var previousDepth = GUI.depth;
                var previousMatrix = GUI.matrix;
                var previousColor = GUI.color;
                var previousBackground = GUI.backgroundColor;
                var previousContent = GUI.contentColor;
                var previousSkin = GUI.skin;

                try
                {
                    GUI.depth = -1000;
                    GUI.matrix = Matrix4x4.identity;
                    GUI.color = Color.white;
                    GUI.backgroundColor = Color.white;
                    GUI.contentColor = Color.white;
                    EnsureStyles();
                    EnsureWindowPosition();
                    Cursor.visible = true;
                    Cursor.lockState = CursorLockMode.None;

                    GUI.color = OverlayColor;
                    GUI.DrawTexture(
                        new Rect(0f, 0f, Screen.width, Screen.height),
                        Texture2D.whiteTexture);
                    GUI.color = Color.white;
                    _window = GUI.Window(
                        WindowId,
                        _window,
                        DrawWindow,
                        GUIContent.none,
                        _windowStyle!);
                }
                finally
                {
                    GUI.skin = previousSkin;
                    GUI.depth = previousDepth;
                    GUI.matrix = previousMatrix;
                    GUI.color = previousColor;
                    GUI.backgroundColor = previousBackground;
                    GUI.contentColor = previousContent;
                }
            }
            catch (Exception ex)
            {
                _overlayRenderFailureStreak++;
                if (!_overlayRenderFailureLogged)
                {
                    _overlayRenderFailureLogged = true;
                    _logger?.LogWarning(
                        "HorizonLoader: fallback overlay OnGUI render failed: " +
                        ex.GetType().Name + ": " + ex.Message);
                }
                if (_overlayRenderFailureStreak > 10)
                {
                    _overlayRenderPaused = true;
                    _logger?.LogWarning(
                        "HorizonLoader: overlay render paused after more than 10 consecutive IMGUI failures.");
                }
            }
        }

        DrawPluginToasts();
    }

    private void DrawWindow(int id)
    {
        var panelRect = new Rect(0f, 0f, _window.width, _window.height);
        GUI.DrawTexture(panelRect, _panelBgTex!, ScaleMode.StretchToFill, false);

        DrawHeader();
        DrawSidebar();

        var contentRect = new Rect(
            226f,
            62f,
            Mathf.Max(220f, _window.width - 244f),
            Mathf.Max(180f, _window.height - 112f));
        GUI.DrawTexture(contentRect, _cardTexture!, ScaleMode.StretchToFill, false);

        GUI.BeginGroup(contentRect);
        try
        {
            _contentViewportHeight = contentRect.height;
            var contentWidth = Mathf.Max(180f, contentRect.width - 18f);
            var virtualHeight = GetTabContentHeight(contentRect.height);

            _contentScrollPos = GUILayout.BeginScrollView(
                _contentScrollPos,
                false,
                true,
                GUI.skin.horizontalScrollbar,
                _wideVerticalScrollbarStyle!,
                GUILayout.Width(contentRect.width),
                GUILayout.Height(contentRect.height));

            try
            {
                GUILayout.BeginVertical(
                    GUILayout.Width(contentWidth),
                    GUILayout.Height(virtualHeight));

                try
                {
                    switch (_tab)
                    {
                        case OverlayTab.MyMods:
                            DrawMyMods(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.Catalog:
                            DrawCatalog(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.Optimization:
                            DrawPerformance(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.HorizonOnline:
                            DrawHorizonOnline(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.Notes:
                            DrawNotes(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.LegacyBugfixes:
                            DrawLegacyBugfixes(contentWidth, virtualHeight);
                            break;

                        case OverlayTab.CreatorStudio:
                            DrawCreatorStudio(contentWidth, virtualHeight);
                            break;
                    }
                }
                finally
                {
                    GUILayout.EndVertical();
                }
            }
            finally
            {
                GUILayout.EndScrollView();
            }
        }
        finally
        {
            GUI.EndGroup();
        }

        DrawOverlayFooter(panelRect);
    }

    private float GetTabContentHeight(float viewportHeight)
    {
        switch (_tab)
        {
            case OverlayTab.MyMods:
                return Mathf.Max(
                    viewportHeight,
                    150f + _filteredModsRowsHeight + (_filteredMods.Count == 0 ? 70f : 0f));

            case OverlayTab.Catalog:
                return Mathf.Max(viewportHeight, 190f + (_filteredCatalog.Count * 142f));

            case OverlayTab.Optimization:
                return Mathf.Max(viewportHeight, 980f);

            case OverlayTab.HorizonOnline:
                return Mathf.Max(viewportHeight, 840f);

            case OverlayTab.Notes:
                return Mathf.Max(viewportHeight, 700f);

            case OverlayTab.LegacyBugfixes:
                return Mathf.Max(viewportHeight, 820f);

            case OverlayTab.CreatorStudio:
                return Mathf.Max(viewportHeight, 1050f);

            default:
                return viewportHeight;
        }
    }

    private void DrawHeader()
    {
        OverlayGUILabel(new Rect(18f, 10f, 220f, 40f), "HORIZON OVERLAY", _logoStyle!);
        OverlayGUILabel(new Rect(_window.width - 420f, 14f, 60f, 30f), _cachedClockText, _clockStyle!);
        OverlayGUILabel(new Rect(_window.width - 350f, 14f, 100f, 30f), _cachedSessionText, _sessionStyle!);
        OverlayGUILabel(new Rect(_window.width - 242f, 14f, 190f, 30f), _cachedTelemetryText, _fpsStyle!);
        if (_creatorVerified)
        {
            var previousHeaderColor = GUI.color;
            GUI.color = YellowColor;
            OverlayGUILabel(new Rect(_window.width - 600f, 14f, 120f, 30f), "★ Creator", _bodyStyle!);
            GUI.color = previousHeaderColor;
        }

        if (OverlayGUIButton(
            new Rect(_window.width - 48f, 12f, 32f, 30f),
            "✕",
            _closeStyle!))
        {
            SetOverlayVisible(false);
        }
    }

    private void DrawSidebar()
    {
        const float sidebarX = 16f;
        const float sidebarY = 62f;
        const float sidebarWidth = 198f;
        var sidebarRect = new Rect(
            sidebarX,
            sidebarY,
            sidebarWidth,
            Mathf.Max(180f, _window.height - 112f));

        GUI.DrawTexture(sidebarRect, _cardTexture!, ScaleMode.StretchToFill, false);
        OverlayGUILabel(
            new Rect(sidebarX + 14f, sidebarY + 12f, sidebarWidth - 28f, 24f),
            "НАВІГАЦІЯ",
            _mutedStyle!);

        var buttonX = sidebarX + 10f;
        var buttonWidth = sidebarWidth - 20f;
        var buttonY = sidebarY + 46f;
        const float buttonHeight = 40f;
        const float buttonGap = 8f;

        DrawSidebarTab(new Rect(buttonX, buttonY, buttonWidth, buttonHeight), TranslateOverlayText("InstalledTitle", "Мої моди"), OverlayTab.MyMods);
        DrawSidebarTab(new Rect(buttonX, buttonY + (buttonHeight + buttonGap), buttonWidth, buttonHeight), TranslateOverlayText("NavCatalog", "Каталог"), OverlayTab.Catalog);
        DrawSidebarTab(new Rect(buttonX, buttonY + 2f * (buttonHeight + buttonGap), buttonWidth, buttonHeight), TranslateOverlayText("PerformanceTitle", "Оптимізація / FPS"), OverlayTab.Optimization);
        DrawSidebarTab(new Rect(buttonX, buttonY + 3f * (buttonHeight + buttonGap), buttonWidth, buttonHeight), "HorizonOnline", OverlayTab.HorizonOnline);
        DrawSidebarTab(new Rect(buttonX, buttonY + 4f * (buttonHeight + buttonGap), buttonWidth, buttonHeight), TranslateOverlayText("literal:Нотатки", "Нотатки"), OverlayTab.Notes);
        DrawSidebarTab(new Rect(buttonX, buttonY + 5f * (buttonHeight + buttonGap), buttonWidth, buttonHeight), TranslateOverlayText("literal:Фікси багів 2023", "Фікси багів 2023"), OverlayTab.LegacyBugfixes);
        if (IsCreatorStudioAvailable)
        {
            var creatorLabel = "★ " +
                (string.IsNullOrWhiteSpace(_creatorDisplayName) ? "Creator Studio" : _creatorDisplayName);
            DrawSidebarTab(
                new Rect(buttonX, buttonY + 7f * (buttonHeight + buttonGap), buttonWidth, buttonHeight),
                creatorLabel,
                OverlayTab.CreatorStudio);
        }
    }

    private void DrawSidebarTab(Rect rect, string title, OverlayTab tab)
    {
        if (OverlayGUIButton(rect, title, _tab == tab ? _tabSelectedStyle! : _tabStyle!))
        {
            if (_tab != tab)
            {
                _tab = tab;
                _contentScrollPos = Vector2.zero;
            }

            if (tab == OverlayTab.Catalog)
                _ = LoadCatalogInBackground(false);
        }
    }

    private void DrawOverlayFooter(Rect panelRect)
    {
        const float sidePadding = 18f;
        const float buttonWidth = 235f;
        const float brandWidth = 110f;
        const float gap = 10f;

        var footerY = panelRect.yMax - 28f;
        var backupButtonRect = new Rect(
            panelRect.xMax - sidePadding - buttonWidth,
            footerY - 5f,
            buttonWidth,
            32f);
        var brandRect = new Rect(
            backupButtonRect.xMin - gap - brandWidth,
            footerY,
            brandWidth,
            22f);
        var statusWidth = Mathf.Max(80f, brandRect.xMin - sidePadding - gap);
        var statusRect = new Rect(sidePadding, footerY, statusWidth, 22f);

        var fullStatus = string.IsNullOrWhiteSpace(_operationMessage)
            ? "M — закрити оверлей"
            : _operationMessage;
        _footerStatusContent!.text = fullStatus;
        _footerStatusContent.tooltip = fullStatus;

        OverlayGUILabel(statusRect, _footerStatusContent, _footerStatusStyle!);
        OverlayGUILabel(brandRect, "HorizonLoader", _mutedStyle!);

        if (OverlayGUIButton(
                backupButtonRect,
                _operationBusy ? "Створюю..." : "Зробити швидкий бекап сейву",
                _accentButtonStyle!) && !_operationBusy)
        {
            _ = BackupSavesAsync();
        }
    }

    private static float ReadGameRamMegabytes()
    {
        try
        {
            var allocatedBytes = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            if (allocatedBytes > 0L)
                return allocatedBytes / (1024f * 1024f);
        }
        catch
        {
        }

        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            var workingSetBytes = process.WorkingSet64;
            if (workingSetBytes > 0L)
                return workingSetBytes / (1024f * 1024f);
        }
        catch
        {
        }

        return 0f;
    }

    private static Color GetFpsColor(int fps)
    {
        if (fps >= 60) return GreenColor;
        if (fps >= 30) return YellowColor;
        return RedColor;
    }

    private void DrawMyMods(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("Мої моди", _titleStyle);
        OverlayGUILayoutLabel("BepInEx\\plugins + Documents\\TheLongDrive\\Mods • керування локальними DLL", _mutedStyle);
        GUILayout.Space(5f);
        GUILayout.BeginHorizontal();
        OverlayGUILayoutLabel("Режим сумісності (Емулятор 2023 → 2024)", _mutedStyle, GUILayout.ExpandWidth(true));
        var compatibilityEnabled = DrawCompatibilityToggle();
        GUILayout.EndHorizontal();
        if (compatibilityEnabled != _compatibilityEmulatorEnabled)
        {
            _compatibilityEmulatorEnabled = compatibilityEnabled;
            SaveCompatibilityEmulatorSetting();
            _logger?.LogInfo("HorizonLoader: legacy compatibility emulator " + (_compatibilityEmulatorEnabled ? "enabled" : "disabled") + ".");
        }
        GUILayout.Space(5f);
        GUI.SetNextControlName("HorizonModSearch");
        var searchRect = GUILayoutUtility.GetRect(0f, 34f, GUILayout.ExpandWidth(true));
        var previousSearch = _modSearch;
        _modSearch = GUI.TextField(searchRect, _modSearch, _inputStyle!);
        if (string.IsNullOrEmpty(_modSearch) &&
            GUI.GetNameOfFocusedControl() != "HorizonModSearch")
        {
            OverlayGUILabel(searchRect, "Пошук модів...", _placeholderStyle!);
        }
        if (!string.Equals(previousSearch, _modSearch, StringComparison.Ordinal) ||
            !string.Equals(_filteredModQuery, _modSearch, StringComparison.Ordinal))
            RebuildFilteredMods();
        GUILayout.Space(7f);

        var filtered = _filteredMods;
        var listHeight = Mathf.Max(
            180f,
            _filteredModsRowsHeight + (filtered.Count == 0 ? 70f : 0f));
        var listRect = GUILayoutUtility.GetRect(0f, listHeight, GUILayout.ExpandWidth(true));
        var contentWidth = Mathf.Max(10f, listRect.width - 20f);
        var visibleListTop = Mathf.Max(0f, _contentScrollPos.y - listRect.y);
        var visibleListBottom = visibleListTop + _contentViewportHeight + 120f;

        var modLayoutChanged = false;
        var firstVisibleMod = FindFirstVisibleModIndex(visibleListTop);
        for (var modIndex = firstVisibleMod; modIndex < filtered.Count; modIndex++)
        {
            var mod = filtered[modIndex];
            var y = _filteredModRowOffsets[modIndex];
            if (y > visibleListBottom)
                break;

            var modKey = mod.StatusKey;
            var expanded = mod.HasFailure &&
                           string.Equals(_expandedModErrorKey, modKey, StringComparison.OrdinalIgnoreCase);
            var cardHeight = GetModCardHeight(mod);
            var cardRect = new Rect(0f, listRect.y + y, contentWidth, cardHeight);
            GUI.DrawTexture(cardRect, _cardTexture!, ScaleMode.StretchToFill, false);

            var previousColor = GUI.color;
            if (mod.HasFailure)
            {
                GUI.color = new Color(RedColor.r, RedColor.g, RedColor.b, 0.9f);
                GUI.DrawTexture(new Rect(cardRect.x, cardRect.y, 4f, cardHeight), Texture2D.whiteTexture);
            }

            var buttonWidth = 102f;
            var statusWidth = 92f;
            var nameWidth = Mathf.Clamp(contentWidth * 0.38f, 150f, 330f);
            var centerWidth = Mathf.Max(60f, contentWidth - nameWidth - statusWidth - buttonWidth - 28f);

            GUI.color = mod.HasFailure ? RedColor : previousColor;
            OverlayGUILabel(
                new Rect(12f, listRect.y + y + 8f, nameWidth, 32f),
                mod.Name,
                _bodyStyle!);

            GUI.color = previousColor;
            OverlayGUILabel(
                new Rect(12f + nameWidth + 8f, listRect.y + y + 8f, centerWidth, 34f),
                mod.FileName,
                _mutedStyle!);

            GUI.color = mod.HasFailure ? RedColor : previousColor;
            OverlayGUILabel(
                new Rect(contentWidth - buttonWidth - statusWidth - 10f, listRect.y + y + 8f, statusWidth, 34f),
                mod.HasFailure ? "ПОМИЛКА" : (mod.Enabled ? "Увімкнено" : "Вимкнено"),
                mod.HasFailure ? _bodyStyle! : (mod.Enabled ? _fpsStyle! : _mutedStyle!));
            GUI.color = previousColor;

            var enableButtonRect = new Rect(contentWidth - buttonWidth, listRect.y + y + 11f, buttonWidth, 32f);
            if (OverlayGUIButton(
                    enableButtonRect,
                    mod.Enabled ? "Вимкнути" : "Увімкнути",
                    mod.Enabled ? _dangerButtonStyle! : _accentButtonStyle!))
            {
                ToggleMod(mod);
            }

            if (mod.HasFailure)
            {
                if (expanded)
                {
                    OverlayGUILabel(
                        new Rect(12f, listRect.y + y + 47f, Mathf.Max(40f, contentWidth - 24f), 101f),
                        mod.FailureDetail,
                        _errorStyle!);
                    if (OverlayGUIButton(
                        new Rect(contentWidth - 126f, listRect.y + y + 157f, 114f, 26f),
                        "Згорнути",
                        _buttonStyle!))
                    {
                        _expandedModErrorKey = string.Empty;
                        modLayoutChanged = true;
                    }
                }
                else
                {
                    OverlayGUILabel(
                        new Rect(12f, listRect.y + y + 47f, Mathf.Max(40f, contentWidth - 142f), 52f),
                        mod.FailurePreview,
                        _errorStyle!);
                    if (OverlayGUIButton(
                        new Rect(contentWidth - 126f, listRect.y + y + 61f, 114f, 26f),
                        "Детальніше",
                        _buttonStyle!))
                    {
                        _expandedModErrorKey = modKey;
                        modLayoutChanged = true;
                    }
                }
            }

            GUI.color = previousColor;
        }

        if (modLayoutChanged)
            RebuildFilteredMods();

        if (filtered.Count == 0)
        {
            OverlayGUILabel(
                new Rect(12f, listRect.y + 30f, Mathf.Max(10f, contentWidth - 24f), 34f),
                _mods.Count == 0 ? "У BepInEx\\plugins та Documents\\TheLongDrive\\Mods модів не знайдено." : "Нічого не знайдено.",
                _statusStyle!);
        }

        GUILayout.EndArea();
    }

    private bool DrawCompatibilityToggle()
    {
        EnsureStyles();

        const float toggleWidth = 46f;
        const float toggleHeight = 22f;
        var rect = GUILayoutUtility.GetRect(toggleWidth, toggleHeight, GUILayout.Width(toggleWidth), GUILayout.Height(toggleHeight));

        var target = _compatibilityEmulatorEnabled ? 1f : 0f;
        _compatibilityToggleVisual = Mathf.MoveTowards(
            _compatibilityToggleVisual,
            target,
            Mathf.Max(0.01f, Time.unscaledDeltaTime * 8f));

        if (OverlayGUIButton(rect, GUIContent.none, GUIStyle.none))
            return !_compatibilityEmulatorEnabled;

        var track = _compatibilityToggleVisual >= 0.5f ? _toggleOnTexture : _toggleOffTexture;
        if (track != null)
            GUI.DrawTexture(rect, track, ScaleMode.StretchToFill, false);

        var knobX = Mathf.Lerp(2f, toggleWidth - 20f, _compatibilityToggleVisual);
        var knobRect = new Rect(rect.x + knobX, rect.y + 2f, 18f, 18f);
        if (_toggleKnobTexture != null)
            GUI.DrawTexture(knobRect, _toggleKnobTexture, ScaleMode.StretchToFill, false);

        var labelRect = _compatibilityToggleVisual >= 0.5f
            ? new Rect(rect.x + 2f, rect.y + 1f, 20f, 20f)
            : new Rect(rect.x + 24f, rect.y + 1f, 20f, 20f);
        if (_toggleTextStyle != null)
            OverlayGUILabel(labelRect, _compatibilityToggleVisual >= 0.5f ? "ON" : "OFF", _toggleTextStyle);

        return _compatibilityEmulatorEnabled;
    }

    private void DrawCatalog(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("Каталог", _titleStyle);
        OverlayGUILayoutLabel("Локальний кеш лаунчера або GitHub catalog.json • встановлення прямо в гру", _mutedStyle);
        GUILayout.Space(7f);

        var previousSearch = _catalogSearch;
        _catalogSearch = GUILayout.TextField(_catalogSearch, _inputStyle, GUILayout.Height(34f));
        if (!string.Equals(previousSearch, _catalogSearch, StringComparison.Ordinal) ||
            !string.Equals(_filteredCatalogQuery, _catalogSearch, StringComparison.Ordinal))
            RebuildFilteredCatalog();
        GUILayout.Space(7f);

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.Height(40f));
        OverlayGUILayoutLabel(_catalogLoading ? "Оновлюю каталог..." : _cachedCatalogCountText, _bodyStyle, GUILayout.ExpandWidth(true));
        if (!string.IsNullOrWhiteSpace(_catalogMessage))
            OverlayGUILayoutLabel(_catalogMessage, _statusStyle, GUILayout.Width(220f), GUILayout.Height(30f));
        if (OverlayGUILayoutButton("Оновити", _buttonStyle, GUILayout.Width(105f), GUILayout.Height(30f)) && !_catalogLoading)
            _ = LoadCatalogInBackground(true);
        GUILayout.EndHorizontal();

        var filtered = _filteredCatalog;

        GUILayout.Space(6f);
        var cardHeight = 136f;
        var listHeight = Mathf.Max(
            210f,
            filtered.Count * (cardHeight + 6f) + (filtered.Count == 0 ? 70f : 0f));
        var catalogListRect = GUILayoutUtility.GetRect(0f, listHeight, GUILayout.ExpandWidth(true));
        var contentWidth = Mathf.Max(10f, catalogListRect.width - 20f);
        var visibleListTop = Mathf.Max(0f, _contentScrollPos.y - catalogListRect.y);
        var visibleListBottom = visibleListTop + _contentViewportHeight + 160f;

        var firstVisible = Mathf.Max(0, Mathf.FloorToInt(visibleListTop / (cardHeight + 6f)) - 1);
        var lastVisible = Mathf.Min(
            filtered.Count - 1,
            Mathf.CeilToInt(visibleListBottom / (cardHeight + 6f)) + 1);

        for (var itemIndex = firstVisible; itemIndex <= lastVisible; itemIndex++)
        {
            var item = filtered[itemIndex];
            var y = itemIndex * (cardHeight + 6f);
            var cardRect = new Rect(0f, catalogListRect.y + y, contentWidth, cardHeight);
            GUI.DrawTexture(cardRect, _cardTexture!, ScaleMode.StretchToFill, false);

            var buttonWidth = 152f;
            var textWidth = Mathf.Max(40f, contentWidth - buttonWidth - 30f);
            OverlayGUILabel(
                new Rect(12f, catalogListRect.y + y + 10f, textWidth, 32f),
                item.CachedDisplayName,
                _bodyStyle!);
            OverlayGUILabel(
                new Rect(12f, catalogListRect.y + y + 43f, textWidth, 76f),
                item.CachedDisplayDescription,
                _mutedStyle!);

            var canInstall = item.CanInstall;
            var buttonRect = new Rect(contentWidth - buttonWidth - 10f, catalogListRect.y + y + 37f, buttonWidth, 36f);
            if (OverlayGUIButton(
                    buttonRect,
                    canInstall ? "Завантажити в гру" : "Немає файлу",
                    canInstall ? _accentButtonStyle! : _disabledButtonStyle!))
            {
                if (canInstall && !_operationBusy)
                    _ = DownloadCatalogItemAsync(item);
            }

            y += cardHeight + 6f;
        }

        if (filtered.Count == 0)
        {
            OverlayGUILabel(
                new Rect(12f, catalogListRect.y + 30f, Mathf.Max(10f, contentWidth - 24f), 34f),
                _catalogLoading ? "Завантаження..." : "Каталог порожній.",
                _statusStyle!);
        }

        GUILayout.EndArea();
    }

    private void DrawPerformance(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("Оптимізація / FPS", _titleStyle);
        OverlayGUILayoutLabel(
            "Профілі змінюють Unity Quality, дальність рослинності, дзеркала та GC. Стандарт повертає початкові значення.",
            _mutedStyle);
        var immediateChanged = false;
        if (_optimizer != null)
        {
            GUILayout.Space(6f);
            var enabled = OverlayGUILayoutToggle(_optimizer.Enabled, "Увімкнути FPS Boost та застосовувати профіль");
            if (enabled != _optimizer.Enabled)
            {
                _optimizer.SetEnabled(enabled);
                immediateChanged = true;
            }
        }
        GUILayout.Space(8f);

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.Height(48f));
        OverlayGUILayoutLabel(_cachedTelemetryText, _bodyStyle);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        OverlayGUILayoutLabel("ШВИДКІ ПРОФІЛІ", _mutedStyle);
        var profile = _optimizer?.Profile ?? "Standard";
        GUILayout.BeginHorizontal();
        if (OverlayGUILayoutButton("Стандарт", profile == "Standard" ? _tabSelectedStyle : _tabStyle, GUILayout.Height(38f)))
        {
            _optimizer?.SetProfile("Standard");
            immediateChanged = true;
        }
        if (OverlayGUILayoutButton("Збалансований", profile == "Balanced" ? _tabSelectedStyle : _tabStyle, GUILayout.Height(38f)))
        {
            _optimizer?.SetProfile("Balanced");
            immediateChanged = true;
        }
        if (OverlayGUILayoutButton("Максимальний FPS", profile == "MaxFps" ? _tabSelectedStyle : _tabStyle, GUILayout.Height(38f)))
        {
            _optimizer?.SetProfile("MaxFps");
            immediateChanged = true;
        }
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        OverlayGUILayoutLabel(
            profile == "MaxFps"
                ? "Максимальний: реальні тіні вимкнено, LOD і рослинність знижені, дзеркала оновлюються рідше."
                : profile == "Balanced"
                    ? "Збалансований: коротша дальність тіней, нижча деталізація на горизонті та incremental GC за підтримки."
                    : "Стандарт: оптимізатор не змінює графіку, фізику або пріоритет процесу.",
            _mutedStyle);
        GUILayout.Space(8f);

        OverlayGUILayoutLabel("ЛІМІТ КАДРІВ (VSync вимикається в активних профілях)", _mutedStyle);
        var frameRateIndex = _optimizer?.TargetFrameRateIndex ?? 0;
        var newFrameRateIndex = GUILayout.SelectionGrid(frameRateIndex, FrameRateOptions, 4, _buttonStyle, GUILayout.Height(32f));
        if (newFrameRateIndex != frameRateIndex)
        {
            _optimizer?.SetTargetFrameRateIndex(newFrameRateIndex);
            immediateChanged = true;
        }

        GUILayout.Space(8f);
        OverlayGUILayoutLabel("ДОДАТКОВІ ПЕРЕМИКАЧІ", _mutedStyle);
        if (_optimizer != null)
        {
            var vegetation = OverlayGUILayoutToggle(_optimizer.OptimizeVegetation, "Оптимізація рослинності та каменів");
            if (vegetation != _optimizer.OptimizeVegetation)
            {
                _optimizer.SetOptimizeVegetation(vegetation);
                immediateChanged = true;
            }

            var mirrors = OverlayGUILayoutToggle(_optimizer.OptimizeMirrors, "Економний рендер дзеркал авто");
            if (mirrors != _optimizer.OptimizeMirrors)
            {
                _optimizer.SetOptimizeMirrors(mirrors);
                immediateChanged = true;
            }

            var incrementalGc = OverlayGUILayoutToggle(_optimizer.IncrementalGc, "Incremental GC (якщо Unity runtime дозволяє)");
            if (incrementalGc != _optimizer.IncrementalGc)
            {
                _optimizer.SetIncrementalGc(incrementalGc);
                immediateChanged = true;
            }

            var antiStutter = OverlayGUILayoutToggle(
                _optimizer.AntiStutter,
                "Anti-Stutter / Усунення мікрофризів (Unity GC & Physics)");
            if (antiStutter != _optimizer.AntiStutter)
            {
                _optimizer.SetAntiStutter(antiStutter);
                immediateChanged = true;
            }

            OverlayGUILayoutLabel(
                "2 мс incremental GC у спокійні кадри • maximumDeltaTime 33.3 мс • async upload 4 мс / 32 MB.",
                _mutedStyle);

            var postEffects = OverlayGUILayoutToggle(_optimizer.DisablePostProcessing, "Вимикати додаткові пост-ефекти");
            if (postEffects != _optimizer.DisablePostProcessing)
            {
                _optimizer.SetDisablePostProcessing(postEffects);
                immediateChanged = true;
            }

            var physics = OverlayGUILayoutToggle(_optimizer.DisablePhysicsAutoSync, "Вимкнути Physics.autoSyncTransforms");
            if (physics != _optimizer.DisablePhysicsAutoSync)
            {
                _optimizer.SetDisablePhysicsAutoSync(physics);
                immediateChanged = true;
            }

            var priority = OverlayGUILayoutToggle(_optimizer.HighProcessPriority, "Підвищений пріоритет процесу гри");
            if (priority != _optimizer.HighProcessPriority)
            {
                _optimizer.SetHighProcessPriority(priority);
                immediateChanged = true;
            }
        }

        GUILayout.Space(10f);
        OverlayGUILayoutLabel("NATIVE RENDER SCALE / RESOLUTION SCALING", _mutedStyle);
        OverlayGUILayoutLabel(
            "Нативний Unity-скейл 3D-сцени. OnGUI/IMGUI оверлей залишається у рідній роздільній здатності.",
            _mutedStyle);

        _renderScaler ??= HorizonRenderScaler.Ensure();

        GUILayout.Space(5f);
        GUILayout.BeginHorizontal();
        var renderPercent = _cachedRenderScalePercent;
        if (OverlayGUILayoutButton("100%", renderPercent == 100 ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f)))
            SetRenderScalePercent(100);
        if (OverlayGUILayoutButton("85%", renderPercent == 85 ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f)))
            SetRenderScalePercent(85);
        if (OverlayGUILayoutButton("77%", renderPercent == 77 ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f)))
            SetRenderScalePercent(77);
        if (OverlayGUILayoutButton("67%", renderPercent == 67 ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f)))
            SetRenderScalePercent(67);
        if (OverlayGUILayoutButton("59%", renderPercent == 59 ? _tabSelectedStyle : _tabStyle, GUILayout.Height(34f)))
            SetRenderScalePercent(59);
        GUILayout.EndHorizontal();

        GUILayout.Space(6f);
        OverlayGUILayoutLabel(_cachedRenderScaleText, _bodyStyle);

        GUILayout.Space(4f);
        DrawRenderScaleSlider();
        var displayedScale = _renderScaleSliderDragging ? _renderScaleSliderValue : _cachedRenderScalePercent;
        GUILayout.BeginHorizontal();
        OverlayGUILayoutLabel("50%", _mutedStyle, GUILayout.Width(45f));
        GUILayout.FlexibleSpace();
        OverlayGUILayoutLabel(displayedScale + "%", _bodyStyle, GUILayout.Width(55f));
        GUILayout.FlexibleSpace();
        OverlayGUILayoutLabel("100%", _mutedStyle, GUILayout.Width(55f));
        GUILayout.EndHorizontal();

        GUILayout.Space(4f);
        OverlayGUILayoutLabel(
            _cachedRenderScalePercent < 100
                ? "Працює без сторонніх DXGI/ReShade DLL; масштаб застосовується після відпускання слайдера."
                : "100% — повністю нативний рендер без додаткового RenderTexture.",
            _mutedStyle);

        GUILayout.Space(6f);
        OverlayGUILayoutLabel(
            "Невикористані асети очищуються лише під час паузи. Далекі колізії не вимикаються, щоб зберегти фізику та сумісність модів.",
            _mutedStyle);
        GUILayout.Space(10f);
        OverlayGUILayoutLabel("ПАМ'ЯТЬ", _mutedStyle);
        if (OverlayGUILayoutButton("Очистити невикористані ресурси та пам'ять", _buttonStyle, GUILayout.Height(34f)))
            ApplyImmediateOptimizationSettings(cleanupMemory: true);

        if (immediateChanged)
            ApplyImmediateOptimizationSettings();

        GUILayout.EndArea();
    }


    private void ApplyImmediateOptimizationSettings(bool cleanupMemory = false)
    {
        try
        {
            var optimizer = _optimizer;
            if (optimizer is null)
                return;

            var camera = Camera.main;
            if (camera is not null && !ReferenceEquals(_optimizedCamera, camera))
            {
                _optimizedCamera = camera;
                _optimizedCameraOriginalFarClip = Mathf.Max(1f, camera.farClipPlane);
            }

            if (!_optimizedOriginalTextureLimitCaptured)
            {
                _optimizedOriginalTextureLimit = QualitySettings.masterTextureLimit;
                _optimizedOriginalTextureLimitCaptured = true;
            }

            if (!_optimizedOriginalShadowQualityCaptured)
            {
                _optimizedOriginalShadowQuality = QualitySettings.shadows;
                _optimizedOriginalShadowQualityCaptured = true;
            }

            var enabled = optimizer.Enabled;
            var profile = optimizer.Profile ?? "Standard";
            if (!enabled || string.Equals(profile, "Standard", StringComparison.OrdinalIgnoreCase))
            {
                if (_optimizedCamera != null)
                    _optimizedCamera.farClipPlane = _optimizedCameraOriginalFarClip;
                QualitySettings.masterTextureLimit = _optimizedOriginalTextureLimit;
                QualitySettings.shadows = _optimizedOriginalShadowQuality;
            }
            else
            {
                var maximum = string.Equals(profile, "MaxFps", StringComparison.OrdinalIgnoreCase);
                QualitySettings.masterTextureLimit = maximum ? 2 : 1;
                QualitySettings.shadows = maximum
                    ? ShadowQuality.Disable
                    : ShadowQuality.HardOnly;

                if (_optimizedCamera != null)
                {
                    var targetFarClip = maximum ? 700f : 1100f;
                    _optimizedCamera.farClipPlane = Mathf.Min(
                        _optimizedCameraOriginalFarClip,
                        targetFarClip);
                }
            }

            if (cleanupMemory)
            {
                _ = Resources.UnloadUnusedAssets();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(
                "HorizonLoader: immediate optimization apply skipped: " +
                ex.Message);
        }
    }

    private void DrawRenderScaleSlider()
    {
        var rect = GUILayoutUtility.GetRect(
            0f,
            24f,
            GUILayout.ExpandWidth(true),
            GUILayout.Height(24f));
        var controlId = GUIUtility.GetControlID(0x484F525A, FocusType.Passive, rect);
        var currentEvent = Event.current;
        var value = _renderScaleSliderDragging
            ? _renderScaleSliderValue
            : _cachedRenderScalePercent;

        if (currentEvent != null)
        {
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                rect.Contains(currentEvent.mousePosition))
            {
                GUIUtility.hotControl = controlId;
                _renderScaleSliderDragging = true;
                value = GetRenderScaleValueFromPosition(rect, currentEvent.mousePosition.x);
                _renderScaleSliderValue = value;
                currentEvent.Use();
            }
            else if (GUIUtility.hotControl == controlId &&
                     currentEvent.type == EventType.MouseDrag)
            {
                value = GetRenderScaleValueFromPosition(rect, currentEvent.mousePosition.x);
                _renderScaleSliderValue = value;
                currentEvent.Use();
            }
            else if (GUIUtility.hotControl == controlId &&
                     currentEvent.type == EventType.MouseUp)
            {
                value = GetRenderScaleValueFromPosition(rect, currentEvent.mousePosition.x);
                _renderScaleSliderValue = value;
                GUIUtility.hotControl = 0;
                _renderScaleSliderDragging = false;
                SetRenderScalePercent(value);
                currentEvent.Use();
            }
        }

        var previousColor = GUI.color;
        var normalized = Mathf.InverseLerp(
            HorizonRenderScaler.MinimumPercent,
            HorizonRenderScaler.MaximumPercent,
            value);
        var trackRect = new Rect(rect.x + 7f, rect.center.y - 3f, Mathf.Max(1f, rect.width - 14f), 6f);
        var fillRect = new Rect(trackRect.x, trackRect.y, trackRect.width * normalized, trackRect.height);
        var knobRect = new Rect(
            trackRect.x + trackRect.width * normalized - 8f,
            rect.center.y - 9f,
            16f,
            18f);

        GUI.color = new Color(0.18f, 0.21f, 0.27f, 1f);
        GUI.DrawTexture(trackRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = AccentColor;
        GUI.DrawTexture(fillRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = Color.white;
        GUI.DrawTexture(knobRect, _toggleKnobTexture ?? Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = previousColor;
    }

    private static int GetRenderScaleValueFromPosition(Rect rect, float mouseX)
    {
        var normalized = Mathf.Clamp01((mouseX - rect.x - 7f) / Mathf.Max(1f, rect.width - 14f));
        return Mathf.Clamp(
            Mathf.RoundToInt(Mathf.Lerp(
                HorizonRenderScaler.MinimumPercent,
                HorizonRenderScaler.MaximumPercent,
                normalized)),
            HorizonRenderScaler.MinimumPercent,
            HorizonRenderScaler.MaximumPercent);
    }

    private void DrawHorizonOnline(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("HorizonOnline", _titleStyle);
        OverlayGUILayoutLabel(
            "Мережеве згладжування віддалених гравців і транспорту працює тільки після виявлення реальної мультиплеєрної активності.",
            _mutedStyle);
        GUILayout.Space(7f);

        var status = _cachedOnlineStatus;
        var enabled = status?.Enabled ?? true;
        var modes = HorizonOnlineModes;
        var labels = HorizonOnlineLabels;
        var currentIndex = Array.IndexOf(modes, status?.SmoothingMode ?? "Medium");
        if (currentIndex < 0)
            currentIndex = 2;

        GUILayout.BeginVertical(_cardStyle);
        OverlayGUILayoutLabel(_cachedPresenceSummary, _bodyStyle);
        GUILayout.Space(4f);
        OverlayGUILayoutLabel(_cachedInGameSummary, _mutedStyle);
        OverlayGUILayoutLabel(_cachedMultiplayerSummary, _bodyStyle);
        OverlayGUILayoutLabel(_cachedProtectionSummary, _mutedStyle);
        GUILayout.EndVertical();

        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        OverlayGUILayoutLabel("НАЛАШТУВАННЯ МЕРЕЖІ", _titleStyle);
        GUILayout.BeginHorizontal();
        OverlayGUILayoutLabel("Увімкнути модуль", _bodyStyle, GUILayout.ExpandWidth(true));
        var nextEnabled = DrawHorizonOnlineToggle(enabled);
        GUILayout.EndHorizontal();
        if (nextEnabled != enabled)
            ApplyHorizonOnlineSettings(nextEnabled, modes[currentIndex]);

        GUILayout.Space(8f);
        OverlayGUILayoutLabel("Сила згладжування мережі", _bodyStyle);
        var nextIndex = DrawHorizonOnlineModeSlider(currentIndex);
        GUILayout.BeginHorizontal();
        for (var i = 0; i < labels.Length; i++)
        {
            if (OverlayGUILayoutButton(
                    labels[i],
                    i == nextIndex ? _tabSelectedStyle! : _tabStyle!,
                    GUILayout.ExpandWidth(true),
                    GUILayout.Height(28f)))
            {
                nextIndex = i;
            }
        }
        GUILayout.EndHorizontal();

        if (nextIndex != currentIndex)
            ApplyHorizonOnlineSettings(nextEnabled, modes[nextIndex]);

        GUILayout.Space(8f);
        OverlayGUILayoutLabel(_cachedOnlineModeSummary, _mutedStyle);
        GUILayout.EndVertical();

        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        OverlayGUILayoutLabel(_cachedRemoteTransportSummary, _bodyStyle);
        OverlayGUILayoutLabel(_cachedAntiJitterSummary, _mutedStyle);
        OverlayGUILayoutLabel(_cachedAntiExplodeSummary, _mutedStyle);
        GUILayout.EndVertical();

        GUILayout.Space(8f);
        GUILayout.BeginVertical(_cardStyle);
        OverlayGUILayoutLabel(
            "У мережевому режимі модуль згладжує лише виявлені віддалені об'єкти. В одиночній грі він не змінює фізику гравця.",
            _mutedStyle);
        GUILayout.EndVertical();
        GUILayout.EndArea();
    }

    private int DrawHorizonOnlineModeSlider(int currentIndex)
    {
        var rect = GUILayoutUtility.GetRect(
            0f,
            28f,
            GUILayout.ExpandWidth(true),
            GUILayout.Height(28f));
        var controlId = GUIUtility.GetControlID(0x484F4E4C, FocusType.Passive, rect);
        var currentEvent = Event.current;
        var nextIndex = Mathf.Clamp(currentIndex, 0, 3);

        if (currentEvent != null)
        {
            if (currentEvent.type == EventType.MouseDown &&
                currentEvent.button == 0 &&
                rect.Contains(currentEvent.mousePosition))
            {
                GUIUtility.hotControl = controlId;
                nextIndex = GetHorizonOnlineModeFromPosition(rect, currentEvent.mousePosition.x);
                currentEvent.Use();
            }
            else if (GUIUtility.hotControl == controlId &&
                     currentEvent.type == EventType.MouseDrag)
            {
                nextIndex = GetHorizonOnlineModeFromPosition(rect, currentEvent.mousePosition.x);
                currentEvent.Use();
            }
            else if (GUIUtility.hotControl == controlId &&
                     currentEvent.type == EventType.MouseUp)
            {
                nextIndex = GetHorizonOnlineModeFromPosition(rect, currentEvent.mousePosition.x);
                GUIUtility.hotControl = 0;
                currentEvent.Use();
            }
        }

        var oldColor = GUI.color;
        var trackRect = new Rect(rect.x + 10f, rect.center.y - 3f, Mathf.Max(1f, rect.width - 20f), 6f);
        var normalized = nextIndex / 3f;
        var fillRect = new Rect(trackRect.x, trackRect.y, trackRect.width * normalized, trackRect.height);
        var knobRect = new Rect(
            trackRect.x + trackRect.width * normalized - 8f,
            rect.center.y - 8f,
            16f,
            16f);

        GUI.color = new Color(0.18f, 0.21f, 0.27f, 1f);
        GUI.DrawTexture(trackRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = AccentColor;
        GUI.DrawTexture(fillRect, Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = Color.white;
        GUI.DrawTexture(knobRect, _toggleKnobTexture ?? Texture2D.whiteTexture, ScaleMode.StretchToFill, false);
        GUI.color = oldColor;
        return nextIndex;
    }

    private static int GetHorizonOnlineModeFromPosition(Rect rect, float mouseX)
    {
        var normalized = Mathf.Clamp01((mouseX - rect.x - 10f) / Mathf.Max(1f, rect.width - 20f));
        return Mathf.Clamp(Mathf.RoundToInt(normalized * 3f), 0, 3);
    }

    private bool DrawHorizonOnlineToggle(bool value)
    {
        EnsureStyles();

        const float toggleWidth = 46f;
        const float toggleHeight = 22f;
        var rect = GUILayoutUtility.GetRect(
            toggleWidth,
            toggleHeight,
            GUILayout.Width(toggleWidth),
            GUILayout.Height(toggleHeight));

        var target = value ? 1f : 0f;
        _horizonOnlineToggleVisual = Mathf.MoveTowards(
            _horizonOnlineToggleVisual,
            target,
            Mathf.Max(0.01f, Time.unscaledDeltaTime * 8f));

        if (OverlayGUIButton(rect, GUIContent.none, GUIStyle.none))
            return !value;

        var track = _horizonOnlineToggleVisual >= 0.5f ? _toggleOnTexture : _toggleOffTexture;
        if (track != null)
            GUI.DrawTexture(rect, track, ScaleMode.StretchToFill, false);

        var knobX = Mathf.Lerp(2f, toggleWidth - 20f, _horizonOnlineToggleVisual);
        var knobRect = new Rect(rect.x + knobX, rect.y + 2f, 18f, 18f);
        if (_toggleKnobTexture != null)
            GUI.DrawTexture(knobRect, _toggleKnobTexture, ScaleMode.StretchToFill, false);

        var labelRect = _horizonOnlineToggleVisual >= 0.5f
            ? new Rect(rect.x + 2f, rect.y + 1f, 20f, 20f)
            : new Rect(rect.x + 24f, rect.y + 1f, 20f, 20f);
        if (_toggleTextStyle != null)
            OverlayGUILabel(labelRect, _horizonOnlineToggleVisual >= 0.5f ? "ON" : "OFF", _toggleTextStyle);

        return value;
    }

    private void DrawNotes(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("Нотатки", _titleStyle);
        OverlayGUILayoutLabel("Гарячі клавіші, координати, деталі для пошуку — автозбереження у %LOCALAPPDATA%\\HorizonLoader.", _mutedStyle);
        GUILayout.Space(8f);

        GUI.SetNextControlName("HorizonNotes");
        const float horizontalPadding = 8f;
        const float buttonWidth = 140f;
        var notesRect = new Rect(
            0f,
            54f,
            Mathf.Max(10f, width - horizontalPadding),
            Mathf.Max(120f, height - 105f));
        var updated = GUI.TextArea(notesRect, _notes, _notesStyle!);

        if (!string.Equals(updated, _notes, StringComparison.Ordinal))
        {
            _notes = updated;
            if (Time.unscaledTime % 1f < Time.unscaledDeltaTime)
                _ = SaveNotesAsync(_notes);
        }

        var actionY = notesRect.yMax + 8f;
        var saveWidth = Mathf.Min(buttonWidth, Mathf.Max(96f, notesRect.width - 8f));
        var saveRect = new Rect(notesRect.xMax - saveWidth, actionY, saveWidth, 30f);
        var statusRect = new Rect(
            notesRect.x,
            actionY,
            Mathf.Max(0f, saveRect.xMin - notesRect.x - 8f),
            30f);

        OverlayGUILabel(
            statusRect,
            string.Equals(_notes, _lastPersistedNotes, StringComparison.Ordinal)
                ? "Автозбережено"
                : "Зміни записуються...",
            _mutedStyle!);

        if (OverlayGUIButton(saveRect, "Зберегти зараз", _buttonStyle!))
            _ = SaveNotesAsync(_notes);

        GUILayout.EndArea();
    }

    private void DrawLegacyBugfixes(float width, float height)
    {
        GUILayout.BeginArea(new Rect(0f, 0f, width, height));
        OverlayGUILayoutLabel("Фікси багів 2023", _titleStyle);
        OverlayGUILayoutLabel(
            "Опціональні захисні виправлення для The Long Drive v2023.05.02d. Усі сім перемикачів вимкнені за замовчуванням.",
            _mutedStyle);
        GUILayout.Space(8f);

        // Always render all seven controls from config.json. Runtime reflection is
        // only an optional action bridge and must never suppress the UI.
        var status = _cachedLegacyBugfixesStatus ??
                     HorizonLegacyBugfixesStatus.Disabled;

        DrawLegacyBugfixToggle(
            "Anti-Fall Through Map",
            "AntiFallThroughMap",
            "На завантаженні сцени короткочасно стабілізує локального гравця та найближче авто; при y < -50 повертає їх на останню безпечну позицію або шукає поверхню.",
            status.AntiFallThroughMapEnabled);
        DrawLegacyBugfixToggle(
            "Anti-Part Explosion",
            "AntiPartExplosion",
            "Обмежує аномальну лінійну та кутову швидкість коліс, дверей, капота, радіатора й інших відомих деталей авто.",
            status.AntiPartExplosionEnabled);
        DrawLegacyBugfixToggle(
            "Fuel Weight Calculation Fix",
            "FuelWeightCalculation",
            "Запам'ятовує нормальну масу паливної ємності та відновлює її, якщо після переливання маса аномально падає приблизно до 1 кг.",
            status.FuelWeightCalculationEnabled);
        DrawLegacyBugfixToggle(
            "Custom Radio Error Guard",
            "CustomRadioErrorGuard",
            "Виявляє помилки користувацького радіо та ізолює відповідний AudioSource, щоб не повторювати помилковий аудіовиклик.",
            status.CustomRadioErrorGuardEnabled);
        DrawLegacyBugfixToggle(
            "Steering / Input Lock Recovery",
            "SteeringInputRecovery",
            "За ввімкненого режиму автоматично скидає виявлені прапорці блокування; кнопку нижче можна натиснути вручну.",
            status.SteeringInputRecoveryEnabled);
        DrawLegacyBugfixToggle(
            "Anti-Car Stick",
            "AntiCarStick",
            "Після 0,5 с повільного контакту двох авто застосовує малий імпульс розчеплення вздовж лінії між центрами мас.",
            status.AntiCarStickEnabled);
        DrawLegacyBugfixToggle(
            "Anti-Trailer Whip",
            "AntiTrailerWhip",
            "На високій швидкості приглушує бічну швидкість причепа відносно з'єднаного тягача.",
            status.AntiTrailerWhipEnabled);

        GUILayout.Space(8f);
        GUILayout.BeginHorizontal();
        if (OverlayGUILayoutButton("Розблокувати керування", _accentButtonStyle!, GUILayout.Height(34f)))
            _legacyBugfixes?.RecoverSteeringInput();
        if (OverlayGUILayoutButton("Розчепити авто (Відсунути на 1.5м)", _buttonStyle!, GUILayout.Height(34f)))
            _legacyBugfixes?.SeparateNearbyVehicles();
        GUILayout.EndHorizontal();

        GUILayout.EndArea();
    }

    private void DrawLegacyBugfixToggle(
        string title,
        string key,
        string description,
        bool enabled)
    {
        GUILayout.BeginVertical(_cardStyle);
        GUILayout.BeginHorizontal();
        var nextEnabled = OverlayGUILayoutToggle(
            enabled,
            title,
            enabled ? _tabSelectedStyle! : _tabStyle!,
            GUILayout.MinWidth(250f),
            GUILayout.Height(28f));
        GUILayout.FlexibleSpace();
        OverlayGUILayoutLabel(
            enabled ? "Увімкнено" : "Вимкнено",
            enabled ? _bodyStyle! : _mutedStyle!,
            GUILayout.Width(88f));
        GUILayout.EndHorizontal();
        OverlayGUILayoutLabel(description, _mutedStyle);
        GUILayout.EndVertical();
        GUILayout.Space(5f);

        if (nextEnabled == enabled)
            return;

        _legacyBugfixes?.SetEnabled(key, nextEnabled);
        _legacyBugfixes?.Refresh();
        _cachedLegacyBugfixesStatus = _legacyBugfixes?.Status;
    }

    private void RefreshMods()
    {
        _mods.Clear();

        var directories = new List<string>();
        try
        {
            var pluginDirectory = Paths.PluginPath;
            if (!string.IsNullOrWhiteSpace(pluginDirectory))
                directories.Add(pluginDirectory);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: BepInEx plugin path unavailable: " + ex.Message);
        }

        try
        {
            var documentsMods = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "TheLongDrive",
                "Mods");
            directories.Add(documentsMods);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: legacy Mods path unavailable: " + ex.Message);
        }

        try
        {
            directories.Add(Path.Combine(
                Paths.GameRootPath,
                "HorizonMods",
                "plugins"));
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: HorizonMods plugin path unavailable: " + ex.Message);
        }

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!Directory.Exists(directory))
                continue;

            try
            {
                var files = Directory.EnumerateFiles(directory, "*.dll", SearchOption.AllDirectories)
                    .Select(path => new { Path = path, Enabled = true })
                    .Concat(Directory.EnumerateFiles(directory, "*.dll.disabled", SearchOption.AllDirectories)
                        .Select(path => new { Path = path, Enabled = false }));

                foreach (var file in files)
                {
                    var name = file.Enabled
                        ? Path.GetFileNameWithoutExtension(file.Path)
                        : Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file.Path));

                    if (name.Equals("HorizonInGameMenu", StringComparison.OrdinalIgnoreCase))
                        continue;

                    string fullPath;
                    try { fullPath = Path.GetFullPath(file.Path); }
                    catch { continue; }

                    if (seenPaths.Add(fullPath))
                    {
                        var entry = new ModEntry(name, fullPath, file.Enabled);
                        if (_modFailureDetails.TryGetValue(GetModStatusKey(name), out var failureDetail))
                            entry.FailureDetail = failureDetail;
                        _mods.Add(entry);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("HorizonLoader: mod list refresh failed for " + directory + ": " + ex.Message);
            }
        }

        _mods.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        RebuildFilteredMods();
    }

    private void RebuildFilteredMods()
    {
        _filteredMods.Clear();
        _filteredModRowOffsets.Clear();
        _filteredModsRowsHeight = 0f;
        var query = _modSearch ?? string.Empty;
        for (var i = 0; i < _mods.Count; i++)
        {
            var mod = _mods[i];
            if (query.Length == 0 ||
                mod.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _filteredMods.Add(mod);
                _filteredModRowOffsets.Add(_filteredModsRowsHeight);
                _filteredModsRowsHeight += GetModCardHeight(mod) + 7f;
            }
        }

        _filteredModQuery = query;
    }

    private float GetModCardHeight(ModEntry mod)
    {
        if (!mod.HasFailure)
            return 60f;

        var expanded = string.Equals(
            _expandedModErrorKey,
            mod.StatusKey,
            StringComparison.OrdinalIgnoreCase);
        return expanded ? 194f : 108f;
    }

    private int FindFirstVisibleModIndex(float visibleTop)
    {
        var low = 0;
        var high = _filteredMods.Count - 1;
        var result = _filteredMods.Count;

        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var rowBottom = _filteredModRowOffsets[middle] + GetModCardHeight(_filteredMods[middle]);
            if (rowBottom < visibleTop)
            {
                low = middle + 1;
            }
            else
            {
                result = middle;
                high = middle - 1;
            }
        }

        return result;
    }

    private void ToggleMod(ModEntry mod)
    {
        try
        {
            var isDisabledPath = mod.Path.EndsWith(".dll.disabled", StringComparison.OrdinalIgnoreCase);
            var enabledPath = isDisabledPath
                ? mod.Path.Substring(0, mod.Path.Length - ".disabled".Length)
                : mod.Path;
            var disabledPath = enabledPath + ".disabled";

            var hasEnabled = File.Exists(enabledPath);
            var hasDisabled = File.Exists(disabledPath);
            if (hasEnabled == hasDisabled)
            {
                throw new IOException(hasEnabled
                    ? "Знайдено одночасно активний і вимкнений файл мода."
                    : "Файл мода більше не існує на диску.");
            }

            if (hasEnabled)
                File.Move(enabledPath, disabledPath);
            else
                File.Move(disabledPath, enabledPath);

            RefreshMods();
            var action = hasEnabled ? "Вимкнено: " : "Увімкнено: ";
            _operationMessage = action + mod.Name +
                ". Зміни набудуть чинності після перезапуску гри.";
            _logger?.LogInfo(
                "HorizonLoader: mod file state changed on disk: " +
                (hasEnabled ? enabledPath + " -> " + disabledPath : disabledPath + " -> " + enabledPath));
        }
        catch (Exception ex)
        {
            _operationMessage = "Помилка: " + ex.Message;
            _logger?.LogWarning("HorizonLoader: mod toggle failed: " + ex);
        }
    }

    private async Task BackupSavesAsync()
    {
        if (_operationBusy) return;
        _operationBusy = true;
        _operationMessage = "Створюю бекап сейвів...";

        try
        {
            var result = await Task.Run(CreateSaveBackup);
            _operationMessage = "Бекап готовий: " + result;
        }
        catch (Exception ex)
        {
            _operationMessage = "Бекап не створено: " + ex.Message;
            _logger?.LogWarning("HorizonLoader: save backup failed: " + ex);
        }
        finally
        {
            _operationBusy = false;
        }
    }

    private string CreateSaveBackup()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var source = Path.Combine(documents, "TheLongDrive", "Saves");
        if (!Directory.Exists(source))
            throw new DirectoryNotFoundException("Папку Documents\\TheLongDrive\\Saves не знайдено.");

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var backupRoot = Path.Combine(localAppData, "HorizonLoader", "SaveBackups");
        Directory.CreateDirectory(backupRoot);

        var target = Path.Combine(backupRoot, DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture));
        if (Directory.Exists(target))
            target += "_" + Guid.NewGuid().ToString("N").Substring(0, 6);

        try
        {
            CopyDirectory(source, target);
            return target;
        }
        catch
        {
            try
            {
                if (Directory.Exists(target))
                    Directory.Delete(target, true);
            }
            catch { }

            throw;
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            var relative = directory.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Directory.CreateDirectory(Path.Combine(destination, relative));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = file.Substring(source.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var target = Path.Combine(destination, relative);
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);
            File.Copy(file, target, true);
        }
    }

    private async Task LoadCatalogInBackground(bool forceRefresh)
    {
        if (_catalogLoading) return;

        _catalogLoading = true;
        try
        {
            var local = await ReadLocalCatalogAsync();
            if (local.Count > 0 && !forceRefresh)
            {
                ReplaceCatalog(local);
                _catalogMessage = "Каталог завантажено з локального кешу.";
                return;
            }

            if (local.Count > 0) ReplaceCatalog(local);

            var remote = await DownloadRemoteCatalogAsync();
            if (remote.Count > 0)
            {
                ReplaceCatalog(remote);
                _catalogMessage = "Каталог оновлено з GitHub.";
            }
            else
            {
                _catalogMessage = local.Count > 0 ? "Використовую локальний кеш." : "catalog.json недоступний.";
            }
        }
        catch (Exception ex)
        {
            _catalogMessage = "Каталог недоступний: " + ex.Message;
        }
        finally
        {
            _catalogLoading = false;
        }
    }

    private async Task<List<CatalogItem>> ReadLocalCatalogAsync()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var paths = new[]
        {
            Path.Combine(root, "HorizonLoader", "catalog_cache_v2.json"),
            Path.Combine(root, "HorizonLoader", "catalog.json"),
            Path.Combine(root, "HorizonLoader", "Cache", "catalog_cache_v2.json"),
            Path.Combine(root, "HorizonLoader", "Cache", "catalog.json")
        };

        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(path)) continue;

            try
            {
                var json = await Task.Run(() => File.ReadAllText(path));
                var cache = Deserialize<CatalogCacheV2>(json);
                if (cache?.Items != null && cache.Items.Count > 0 &&
                    cache.FetchedAtUtc.ToUniversalTime() <= DateTime.UtcNow.AddMinutes(5) &&
                    DateTime.UtcNow - cache.FetchedAtUtc.ToUniversalTime() < TimeSpan.FromHours(1))
                    return Sanitize(cache.Items);

                var direct = Deserialize<List<CatalogItem>>(json);
                if (direct != null && direct.Count > 0)
                    return Sanitize(direct);
            }
            catch
            {
            }
        }

        return new List<CatalogItem>();
    }

    private async Task<List<CatalogItem>> DownloadRemoteCatalogAsync()
    {
        var urls = new[]
        {
            RemoteCatalogUrl,
            "https://raw.githubusercontent.com/m11735394-beep/HorizonLoader/main/catalog_cache_v2.json"
        };

        foreach (var url in urls)
        {
            try
            {
                var response = await _http.GetAsync(url);
                if (!response.IsSuccessStatusCode) continue;

                var json = await response.Content.ReadAsStringAsync();
                var cache = Deserialize<CatalogCacheV2>(json);
                if (cache?.Items != null && cache.Items.Count > 0)
                    return Sanitize(cache.Items);

                var direct = Deserialize<List<CatalogItem>>(json);
                if (direct != null && direct.Count > 0)
                    return Sanitize(direct);
            }
            catch
            {
            }
        }

        return new List<CatalogItem>();
    }

    private void ReplaceCatalog(IEnumerable<CatalogItem> items)
    {
        _catalog.Clear();

        foreach (var item in Sanitize(items)
            .Where(i => !string.Equals(i.Name, "HorizonLoader", StringComparison.OrdinalIgnoreCase))
            .GroupBy(GetCatalogIdentity, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Take(600))
        {
            _catalog.Add(item);
        }

        _catalog.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        RebuildFilteredCatalog();
    }

    private void RebuildFilteredCatalog()
    {
        _filteredCatalog.Clear();
        var query = _catalogSearch ?? string.Empty;

        for (var i = 0; i < _catalog.Count; i++)
        {
            var item = _catalog[i];
            item.CachedDisplayName = (item.Name ?? "Без назви") +
                (string.IsNullOrWhiteSpace(item.Version) ? string.Empty : "  v" + item.Version);
            item.CachedDisplayDescription = (item.Author ?? "TLDModLoader") +
                " • " + (item.Description ?? string.Empty);
            item.CanInstall = IsDirectDownloadUrl(item.DownloadUrl);

            if (query.Length == 0 ||
                (item.Name ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (item.Author ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
                (item.Description ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                _filteredCatalog.Add(item);
            }
        }

        _filteredCatalogQuery = query;
        _cachedCatalogCountText = _catalog.Count + " модів у базі";
    }

    private static List<CatalogItem> Sanitize(IEnumerable<CatalogItem> items)
    {
        return items.Where(i => i != null && !string.IsNullOrWhiteSpace(i.Name)).ToList();
    }

    private static string GetCatalogIdentity(CatalogItem item)
    {
        if (!string.IsNullOrWhiteSpace(item.SourceUrl)) return item.SourceUrl!.Trim().TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(item.DownloadUrl)) return item.DownloadUrl!.Trim().TrimEnd('/');
        return (item.Name ?? string.Empty).Trim().ToLowerInvariant();
    }

    private async Task DownloadCatalogItemAsync(CatalogItem item)
    {
        if (_operationBusy || !IsDirectDownloadUrl(item.DownloadUrl))
            return;

        _operationBusy = true;
        _operationMessage = "Завантажую " + item.Name + "...";
        var tempRoot = Path.Combine(Path.GetTempPath(), "HorizonLoader");
        Directory.CreateDirectory(tempRoot);
        var extension = item.DownloadUrl!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? ".zip" : ".dll";
        var temporary = Path.Combine(tempRoot, Guid.NewGuid().ToString("N") + extension);

        try
        {
            using var response = await _http.GetAsync(item.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength.HasValue &&
                response.Content.Headers.ContentLength.Value > MaxDownloadBytes)
                throw new InvalidOperationException("Файл перевищує ліміт 512 MB.");

            using (var input = await response.Content.ReadAsStreamAsync())
            using (var output = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 65536, true))
            {
                var buffer = new byte[65536];
                long total = 0;
                int read;
                while ((read = await input.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > MaxDownloadBytes) throw new InvalidOperationException("Файл перевищує ліміт 512 MB.");
                    await output.WriteAsync(buffer, 0, read);
                }
            }

            Directory.CreateDirectory(Paths.PluginPath);
            if (extension == ".zip")
                await Task.Run(() => ExtractZip(temporary, Paths.PluginPath));
            else
                await Task.Run(() => InstallDll(temporary, Paths.PluginPath, item));

            RefreshMods();
            _operationMessage = item.Name + " встановлено прямо в грі.";
        }
        catch (Exception ex)
        {
            _operationMessage = "Не вдалося встановити " + item.Name + ": " + ex.Message;
            _logger?.LogWarning("HorizonLoader: in-game download failed: " + ex);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); } catch { }
            _operationBusy = false;
        }
    }

    private static void InstallDll(string source, string pluginDirectory, CatalogItem item)
    {
        var fileName = !string.IsNullOrWhiteSpace(item.FileName)
            ? SanitizeFileName(item.FileName!)
            : SanitizeFileName(Path.GetFileName(new Uri(item.DownloadUrl!).AbsolutePath));

        if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            fileName += ".dll";

        File.Copy(source, Path.Combine(pluginDirectory, fileName), true);
    }

    private static void ExtractZip(string archivePath, string pluginDirectory)
    {
        using var archive = ZipFile.OpenRead(archivePath);
        var root = Path.GetFullPath(pluginDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrWhiteSpace(entry.FullName) || entry.FullName.EndsWith("/", StringComparison.Ordinal))
                continue;

            var destination = Path.GetFullPath(Path.Combine(pluginDirectory, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("ZIP містить небезпечний шлях.");

            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent)) Directory.CreateDirectory(parent);

            using var input = entry.Open();
            using var output = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None);
            input.CopyTo(output);
        }
    }

    private static bool IsDirectDownloadUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        return uri.AbsolutePath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
               uri.AbsolutePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
    }

    private string LoadNotes()
    {
        try
        {
            var path = GetNotesPath();
            return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private async Task SaveNotesAsync(string text)
    {
        try
        {
            var path = GetNotesPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
            await Task.Run(() => File.WriteAllText(path, text ?? string.Empty, Encoding.UTF8));
            _lastPersistedNotes = text ?? string.Empty;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("HorizonLoader: note save failed: " + ex.Message);
        }
    }

    private static string GetNotesPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "HorizonLoader", "ingame_notes.txt");
    }

    private static string SanitizeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var ch in name)
            sb.Append(invalid.Contains(ch) ? '_' : ch);
        return string.IsNullOrWhiteSpace(sb.ToString()) ? "HorizonMod.dll" : sb.ToString();
    }

    private static T? Deserialize<T>(string json) where T : class
    {
        try
        {
            var serializer = new DataContractJsonSerializer(typeof(T));
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
            return serializer.ReadObject(stream) as T;
        }
        catch
        {
            return null;
        }
    }

    private void EnsureStyles()
    {
        if (_windowStyle != null) return;

        _panelBgTex = CreatePanelTexture(
            Mathf.RoundToInt(WindowTextureWidth),
            Mathf.RoundToInt(WindowTextureHeight),
            new Color(0.06f, 0.08f, 0.11f, 0.98f),
            new Color(0.16f, 0.20f, 0.27f, 1f));
        _windowTexture = CreateNineSlice(WindowColor, BorderColor);
        _cardTexture = CreateNineSlice(CardColor, new Color(0.12f, 0.15f, 0.21f, 1f));

        _buttonNormal = CreateNineSlice(new Color(0.12f, 0.15f, 0.21f, 1f), new Color(0.20f, 0.24f, 0.31f, 1f));
        _buttonHover = CreateNineSlice(new Color(0.18f, 0.22f, 0.29f, 1f), new Color(0.31f, 0.37f, 0.46f, 1f));
        _buttonActive = CreateNineSlice(new Color(0.08f, 0.11f, 0.16f, 1f), new Color(0.23f, 0.28f, 0.36f, 1f));

        _accentButton = CreateNineSlice(new Color(0.68f, 0.32f, 0.015f, 1f), new Color(0.90f, 0.48f, 0.03f, 1f));
        _accentHover = CreateNineSlice(new Color(0.88f, 0.48f, 0.02f, 1f), new Color(1f, 0.66f, 0.07f, 1f));
        _accentActive = CreateNineSlice(new Color(0.55f, 0.24f, 0.01f, 1f), new Color(0.78f, 0.37f, 0.02f, 1f));

        _dangerButton = CreateNineSlice(new Color(0.30f, 0.12f, 0.12f, 1f), new Color(0.45f, 0.18f, 0.17f, 1f));
        _dangerHover = CreateNineSlice(new Color(0.42f, 0.16f, 0.15f, 1f), new Color(0.62f, 0.25f, 0.22f, 1f));
        _dangerActive = CreateNineSlice(new Color(0.20f, 0.08f, 0.08f, 1f), new Color(0.38f, 0.15f, 0.14f, 1f));

        _inputTexture = CreateNineSlice(new Color(0.045f, 0.058f, 0.085f, 1f), new Color(0.17f, 0.21f, 0.29f, 1f));
        _tabSelectedTexture = CreateNineSlice(new Color(0.19f, 0.14f, 0.06f, 1f), new Color(0.74f, 0.45f, 0.02f, 1f));
        _toggleOffTexture = CreateRoundedTexture(46, 22, new Color(0.12f, 0.15f, 0.20f, 1f), new Color(0.22f, 0.26f, 0.33f, 1f), 11f);
        _toggleOnTexture = CreateRoundedTexture(46, 22, new Color(0.96f, 0.62f, 0.04f, 1f), new Color(1.0f, 0.72f, 0.12f, 1f), 11f);
        _toggleKnobTexture = CreateRoundedTexture(18, 18, Color.white, new Color(0.88f, 0.90f, 0.94f, 1f), 9f);
        _toggleTextStyle = LabelStyle(8, FontStyle.Bold, Color.white, TextAnchor.MiddleCenter);

        _windowStyle = new GUIStyle(GUIStyle.none)
        {
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(0, 0, 0, 0)
        };
        _windowStyle.normal.background = null;
        _windowStyle.hover.background = null;
        _windowStyle.active.background = null;
        _windowStyle.focused.background = null;

        _logoStyle = LabelStyle(18, FontStyle.Bold, AccentColor, TextAnchor.MiddleLeft);
        _clockStyle = LabelStyle(18, FontStyle.Bold, TextPrimary, TextAnchor.MiddleCenter);
        _sessionStyle = LabelStyle(11, FontStyle.Bold, TextSecondary, TextAnchor.MiddleRight);
        _fpsStyle = LabelStyle(12, FontStyle.Bold, GreenColor, TextAnchor.MiddleCenter);

        _tabStyle = ButtonStyle(_buttonNormal!, _buttonHover!, _buttonActive!, TextSecondary, 12);
        _tabSelectedStyle = ButtonStyle(_tabSelectedTexture!, _tabSelectedTexture!, _tabSelectedTexture!, Color.white, 12);
        _buttonStyle = ButtonStyle(_buttonNormal!, _buttonHover!, _buttonActive!, TextPrimary, 12);
        _accentButtonStyle = ButtonStyle(_accentButton!, _accentHover!, _accentActive!, Color.white, 12);
        _dangerButtonStyle = ButtonStyle(_dangerButton!, _dangerHover!, _dangerActive!, Color.white, 12);
        _disabledButtonStyle = ButtonStyle(_buttonNormal!, _buttonNormal!, _buttonNormal!, new Color(0.42f, 0.47f, 0.54f, 1f), 12);

        _inputStyle = new GUIStyle(GUI.skin.textField)
        {
            fontSize = 13,
            padding = new RectOffset(12, 12, 7, 7),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1)
        };
        SetBackground(_inputStyle, _inputTexture!);
        _inputStyle.normal.textColor = TextPrimary;
        _inputStyle.focused.textColor = Color.white;

        _wideVerticalScrollbarStyle = new GUIStyle(GUI.skin.verticalScrollbar)
        {
            fixedWidth = 14f,
            stretchWidth = false
        };

        _placeholderStyle = new GUIStyle(_inputStyle)
        {
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            clipping = TextClipping.Clip
        };
        _placeholderStyle.normal.background = null;
        _placeholderStyle.hover.background = null;
        _placeholderStyle.active.background = null;
        _placeholderStyle.focused.background = null;
        var placeholderColor = new Color(0.48f, 0.53f, 0.62f, 1f);
        _placeholderStyle.normal.textColor = placeholderColor;
        _placeholderStyle.hover.textColor = placeholderColor;
        _placeholderStyle.active.textColor = placeholderColor;
        _placeholderStyle.focused.textColor = placeholderColor;

        _notesStyle = new GUIStyle(_inputStyle)
        {
            alignment = TextAnchor.UpperLeft,
            wordWrap = true,
            padding = new RectOffset(14, 14, 12, 12)
        };

        _cardStyle = new GUIStyle(GUI.skin.box)
        {
            padding = new RectOffset(10, 10, 7, 7),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1)
        };
        SetBackground(_cardStyle, _cardTexture!);

        _titleStyle = LabelStyle(17, FontStyle.Bold, TextPrimary, TextAnchor.MiddleLeft);
        _bodyStyle = LabelStyle(13, FontStyle.Normal, TextPrimary, TextAnchor.MiddleLeft);
        _bodyStyle!.wordWrap = true;
        _mutedStyle = LabelStyle(11, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
        _mutedStyle!.wordWrap = true;
        _statusStyle = LabelStyle(11, FontStyle.Normal, TextSecondary, TextAnchor.MiddleLeft);
        _statusStyle!.wordWrap = true;
        _errorStyle = new GUIStyle(_mutedStyle!)
        {
            wordWrap = true,
            clipping = TextClipping.Clip
        };
        _errorStyle.normal.textColor = RedColor;
        _footerStatusContent = new GUIContent();
        _footerStatusStyle = new GUIStyle(_statusStyle)
        {
            alignment = TextAnchor.MiddleLeft,
            wordWrap = false,
            clipping = TextClipping.Clip
        };
        _closeStyle = ButtonStyle(_dangerButton!, _dangerHover!, _dangerActive!, TextPrimary, 16);
    }

    private static GUIStyle LabelStyle(int fontSize, FontStyle fontStyle, Color color, TextAnchor alignment)
    {
        var style = new GUIStyle(GUI.skin.label)
        {
            fontSize = fontSize,
            fontStyle = fontStyle,
            alignment = alignment,
            margin = new RectOffset(0, 0, 0, 0),
            padding = new RectOffset(0, 0, 0, 0)
        };
        style.normal.textColor = color;
        return style;
    }

    private static GUIStyle ButtonStyle(Texture2D normal, Texture2D hover, Texture2D active, Color color, int fontSize)
    {
        var style = new GUIStyle(GUI.skin.button)
        {
            fontSize = fontSize,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter,
            padding = new RectOffset(10, 10, 5, 5),
            margin = new RectOffset(0, 0, 0, 0),
            border = new RectOffset(1, 1, 1, 1),
            fixedHeight = 32f
        };
        style.normal.background = normal;
        style.hover.background = hover;
        style.active.background = active;
        style.focused.background = hover;
        style.normal.textColor = color;
        style.hover.textColor = Color.white;
        style.active.textColor = Color.white;
        style.focused.textColor = Color.white;
        return style;
    }

    private static void SetBackground(GUIStyle style, Texture2D texture)
    {
        style.normal.background = texture;
        style.hover.background = texture;
        style.active.background = texture;
        style.focused.background = texture;
    }

    private static Texture2D CreateRoundedTexture(int width, int height, Color fill, Color border, float radius)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };

        var edgeRadius = Mathf.Max(1f, radius);
        var innerRadius = Mathf.Max(0f, edgeRadius - 1f);

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var px = x + 0.5f;
                var py = y + 0.5f;
                var dx = Mathf.Max(edgeRadius - px, 0f, px - (width - edgeRadius));
                var dy = Mathf.Max(edgeRadius - py, 0f, py - (height - edgeRadius));
                var distance = Mathf.Sqrt(dx * dx + dy * dy);

                if (distance > edgeRadius)
                {
                    texture.SetPixel(x, y, Color.clear);
                }
                else if (distance > innerRadius)
                {
                    var t = Mathf.Clamp01(edgeRadius - distance);
                    texture.SetPixel(x, y, Color.Lerp(border, fill, t));
                }
                else
                {
                    texture.SetPixel(x, y, fill);
                }
            }
        }

        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D CreatePanelTexture(int width, int height, Color fill, Color border)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var edge = x == 0 || x == width - 1 || y == 0 || y == height - 1;
                texture.SetPixel(x, y, edge ? border : fill);
            }
        }

        texture.Apply(false, true);
        return texture;
    }

    private static Texture2D CreateNineSlice(Color fill, Color border)
    {
        var texture = new Texture2D(3, 3, TextureFormat.RGBA32, false)
        {
            hideFlags = HideFlags.HideAndDontSave,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Point
        };

        for (var y = 0; y < 3; y++)
            for (var x = 0; x < 3; x++)
                texture.SetPixel(x, y, x == 0 || x == 2 || y == 0 || y == 2 ? border : fill);

        texture.Apply(false, true);
        return texture;
    }

    private static void DestroyTexture(Texture2D? texture)
    {
        if (texture != null)
            UnityEngine.Object.Destroy(texture);
    }

    private void OnDisable()
    {
        SetOverlayVisible(false);
        ResetCreatorStudioRuntimeState();
    }

    private void OnApplicationQuit()
    {
        ResetCreatorStudioRuntimeState();
        _onlinePresence?.LeaveNow();
    }

    private void OnDestroy()
    {
        SetOverlayVisible(false);
        ResetCreatorStudioRuntimeState();
        _optimizer?.Dispose();
        _onlinePresence?.Dispose();
        _onlinePresence = null;
        _horizonOnline = null;
        _legacyHarmonyResolver?.Dispose();
        if (_legacyDependencyResolverRegistered)
            AppDomain.CurrentDomain.AssemblyResolve -= ResolveLegacyModDependency;
        _legacyDependencyResolverRegistered = false;
        Application.logMessageReceived -= OnUnityLogMessage;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (ReferenceEquals(_activeLegacyOverlay, this))
            _activeLegacyOverlay = null;
        if (_tldLoaderSubsystemHost != null)
            Destroy(_tldLoaderSubsystemHost);
        DestroyTexture(_panelBgTex);
        DestroyTexture(_windowTexture);
        DestroyTexture(_cardTexture);
        DestroyTexture(_buttonNormal);
        DestroyTexture(_buttonHover);
        DestroyTexture(_buttonActive);
        DestroyTexture(_accentButton);
        DestroyTexture(_accentHover);
        DestroyTexture(_accentActive);
        DestroyTexture(_dangerButton);
        DestroyTexture(_dangerHover);
        DestroyTexture(_dangerActive);
        DestroyTexture(_inputTexture);
        DestroyTexture(_tabSelectedTexture);
        DestroyTexture(_toggleOffTexture);
        DestroyTexture(_toggleOnTexture);
        DestroyTexture(_toggleKnobTexture);
        _http.Dispose();
    }

    private sealed class ModEntry
    {
        private string _failureDetail = string.Empty;

        public string Name { get; }
        public string Path { get; }
        public string FileName { get; }
        public string StatusKey { get; }
        public string FailureDetail
        {
            get => _failureDetail;
            set
            {
                _failureDetail = value ?? string.Empty;
                FailurePreview = FitToastDetail(_failureDetail);
            }
        }
        public string FailurePreview { get; private set; } = string.Empty;
        public bool Enabled { get; }
        public bool HasFailure => !string.IsNullOrWhiteSpace(_failureDetail);

        public ModEntry(string name, string path, bool enabled)
        {
            Name = name;
            Path = path;
            FileName = string.IsNullOrWhiteSpace(path) ? string.Empty : System.IO.Path.GetFileName(path);
            StatusKey = GetModStatusKey(name);
            Enabled = enabled;
        }
    }

    private sealed class LegacyTldModRuntime
    {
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
        public bool RuntimePaused { get; set; }
        public bool OnMenuLoadInvoked { get; set; }
        private readonly Dictionary<string, int> _callbackFailureStreaks = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _pausedCallbacks = new(StringComparer.OrdinalIgnoreCase);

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

        public LegacyTldModRuntime(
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

    [DataContract]
    private sealed class HorizonCoreProgressEntry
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
    private sealed class HorizonCoreStatusEntry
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

    private sealed class PluginStatusToast
    {
        public string Message { get; set; }
        public string Detail { get; set; }
        public bool IsSuccess { get; set; }
        public bool IsWarning { get; set; }
        public bool IsProgress { get; set; }
        public float Progress { get; set; }
        public float Lifetime { get; set; }
        public float StartedAt { get; set; }

        public PluginStatusToast(string message, string detail, bool isSuccess, bool isWarning = false)
        {
            Message = message;
            Detail = detail;
            IsSuccess = isSuccess;
            IsWarning = isWarning;
            Lifetime = PluginToastLifetime;
        }
    }

    private sealed class ModStatusResult
    {
        public string Name { get; }
        public bool Success { get; }
        public string Detail { get; }

        public ModStatusResult(string name, bool success, string detail)
        {
            Name = name;
            Success = success;
            Detail = detail;
        }
    }

    [DataContract]
    private sealed class CatalogCacheV2
    {
        [DataMember(Name = "fetched_at_utc")]
        public DateTime FetchedAtUtc = default;

        [DataMember(Name = "items")]
        public List<CatalogItem> Items = new List<CatalogItem>();
    }

    [DataContract]
    private sealed class CatalogItem
    {
        [DataMember(Name = "id")] public string? Id = null;
        [DataMember(Name = "name")] public string? Name = null;
        [DataMember(Name = "version")] public string? Version = null;
        [DataMember(Name = "author")] public string? Author = null;
        [DataMember(Name = "description")] public string? Description = null;
        [DataMember(Name = "downloadUrl")] public string? DownloadUrl = null;
        [DataMember(Name = "sourceUrl")] public string? SourceUrl = null;
        [DataMember(Name = "fileName")] public string? FileName = null;
        [DataMember(Name = "supportedGameVersion")] public string? SupportedGameVersion = null;

        public string CachedDisplayName = string.Empty;
        public string CachedDisplayDescription = string.Empty;
        public bool CanInstall;
    }
}