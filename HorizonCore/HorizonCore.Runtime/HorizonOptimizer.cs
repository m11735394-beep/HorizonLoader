using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Scripting;

namespace HorizonPerformance;

public sealed class HorizonPerformanceOptions
{
    public bool Enabled { get; set; }
    public string Profile { get; set; } = "Standard";
    public string TargetFrameRate { get; set; } = "Unlimited";
    public bool OptimizeVegetation { get; set; } = true;
    public bool OptimizeMirrors { get; set; } = true;
    public bool IncrementalGc { get; set; } = true;
    public bool AntiStutter { get; set; } = true;
    public bool DisablePostProcessing { get; set; }
    public bool DisablePhysicsAutoSync { get; set; }
    public bool HighProcessPriority { get; set; }

    public HorizonPerformanceOptions Clone()
    {
        return new HorizonPerformanceOptions
        {
            Enabled = Enabled,
            Profile = Profile,
            TargetFrameRate = TargetFrameRate,
            OptimizeVegetation = OptimizeVegetation,
            OptimizeMirrors = OptimizeMirrors,
            IncrementalGc = IncrementalGc,
            AntiStutter = AntiStutter,
            DisablePostProcessing = DisablePostProcessing,
            DisablePhysicsAutoSync = DisablePhysicsAutoSync,
            HighProcessPriority = HighProcessPriority
        };
    }

    public string Fingerprint()
    {
        return string.Join("|",
            Enabled,
            Profile,
            TargetFrameRate,
            OptimizeVegetation,
            OptimizeMirrors,
            IncrementalGc,
            AntiStutter,
            DisablePostProcessing,
            DisablePhysicsAutoSync,
            HighProcessPriority);
    }
}

internal static class HorizonPerformanceConfigStore
{
    private static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HorizonLoader",
        "config.json");

    public static HorizonPerformanceOptions Load()
    {
        var options = new HorizonPerformanceOptions();
        try
        {
            if (!File.Exists(ConfigPath))
                return options;

            var json = File.ReadAllText(ConfigPath);
            options.Enabled = ReadBoolean(json, "EnableUnityPerformanceMode", options.Enabled);
            options.Profile = NormalizeProfile(ReadString(json, "PerformanceProfile", options.Profile));
            options.TargetFrameRate = NormalizeFrameRate(ReadString(json, "PerformanceTargetFrameRate", options.TargetFrameRate));
            options.OptimizeVegetation = ReadBoolean(json, "PerformanceOptimizeVegetation", options.OptimizeVegetation);
            options.OptimizeMirrors = ReadBoolean(json, "PerformanceOptimizeMirrors", options.OptimizeMirrors);
            options.IncrementalGc = ReadBoolean(json, "PerformanceIncrementalGc", options.IncrementalGc);
            options.AntiStutter = ReadBoolean(json, "PerformanceAntiStutter", options.AntiStutter);
            options.DisablePostProcessing = ReadBoolean(json, "PerformanceDisablePostProcessing", options.DisablePostProcessing);
            options.DisablePhysicsAutoSync = ReadBoolean(json, "PerformanceDisablePhysicsAutoSync", options.DisablePhysicsAutoSync);
            options.HighProcessPriority = ReadBoolean(json, "PerformanceHighProcessPriority", options.HighProcessPriority);
        }
        catch
        {
            // A locked or partially-written launcher config must not block game startup.
        }

        return options;
    }

    public static void Save(HorizonPerformanceOptions options)
    {
        try
        {
            var directory = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var json = File.Exists(ConfigPath) ? File.ReadAllText(ConfigPath) : "{}";
            json = SetProperty(json, "EnableUnityPerformanceMode", options.Enabled ? "true" : "false");
            json = SetProperty(json, "PerformanceProfile", EscapeJson(NormalizeProfile(options.Profile)));
            json = SetProperty(json, "PerformanceTargetFrameRate", EscapeJson(NormalizeFrameRate(options.TargetFrameRate)));
            json = SetProperty(json, "PerformanceOptimizeVegetation", options.OptimizeVegetation ? "true" : "false");
            json = SetProperty(json, "PerformanceOptimizeMirrors", options.OptimizeMirrors ? "true" : "false");
            json = SetProperty(json, "PerformanceIncrementalGc", options.IncrementalGc ? "true" : "false");
            json = SetProperty(json, "PerformanceAntiStutter", options.AntiStutter ? "true" : "false");
            json = SetProperty(json, "PerformanceDisablePostProcessing", options.DisablePostProcessing ? "true" : "false");
            json = SetProperty(json, "PerformanceDisablePhysicsAutoSync", options.DisablePhysicsAutoSync ? "true" : "false");
            json = SetProperty(json, "PerformanceHighProcessPriority", options.HighProcessPriority ? "true" : "false");

            var temporaryPath = ConfigPath + ".optimizer.tmp";
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            if (File.Exists(ConfigPath))
            {
                try
                {
                    File.Replace(temporaryPath, ConfigPath, null);
                }
                catch
                {
                    File.Delete(ConfigPath);
                    File.Move(temporaryPath, ConfigPath);
                }
            }
            else
            {
                File.Move(temporaryPath, ConfigPath);
            }
        }
        catch
        {
            // The overlay remains usable even when the user's config folder is read-only.
        }
    }

    public static string NormalizeProfile(string? value)
    {
        if (string.Equals(value, "Balanced", StringComparison.OrdinalIgnoreCase))
            return "Balanced";
        if (string.Equals(value, "MaxFps", StringComparison.OrdinalIgnoreCase))
            return "MaxFps";
        return "Standard";
    }

    public static string NormalizeFrameRate(string? value)
    {
        return value == "60" || value == "120" || value == "144"
            ? value
            : "Unlimited";
    }

    private static string ReadString(string json, string key, string fallback)
    {
        var match = Regex.Match(
            json,
            "\"" + Regex.Escape(key) + "\"\\s*:\\s*\"((?:\\\\.|[^\"\\\\])*)\"",
            RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value : fallback;
    }

    private static bool ReadBoolean(string json, string key, bool fallback)
    {
        var match = Regex.Match(
            json,
            "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)",
            RegexOptions.IgnoreCase);
        return match.Success ? string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase) : fallback;
    }

    private static string SetProperty(string json, string key, string serializedValue)
    {
        var propertyToken = "\"" + key + "\"";
        var keyIndex = json.IndexOf(propertyToken, StringComparison.OrdinalIgnoreCase);
        if (keyIndex >= 0)
        {
            var colonIndex = json.IndexOf(':', keyIndex + propertyToken.Length);
            if (colonIndex >= 0)
            {
                var valueStart = colonIndex + 1;
                while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
                    valueStart++;

                var valueEnd = valueStart;
                if (valueEnd < json.Length && json[valueEnd] == '"')
                {
                    valueEnd++;
                    var escaped = false;
                    while (valueEnd < json.Length)
                    {
                        var character = json[valueEnd++];
                        if (escaped)
                        {
                            escaped = false;
                            continue;
                        }

                        if (character == '\\')
                        {
                            escaped = true;
                            continue;
                        }

                        if (character == '"')
                            break;
                    }
                }
                else
                {
                    while (valueEnd < json.Length &&
                           !char.IsWhiteSpace(json[valueEnd]) &&
                           json[valueEnd] != ',' &&
                           json[valueEnd] != '}')
                        valueEnd++;
                }

                return json.Substring(0, valueStart) +
                    serializedValue +
                    json.Substring(valueEnd);
            }
        }

        var closingBrace = json.LastIndexOf('}');
        if (closingBrace < 0)
            return "{\"" + key + "\":" + serializedValue + "}";

        var before = json.Substring(0, closingBrace);
        var openingBrace = before.IndexOf('{');
        var hasProperties = openingBrace >= 0 && before.Substring(openingBrace + 1).Trim().Length > 0;
        return before + (hasProperties ? "," : string.Empty) +
            "\"" + key + "\":" + serializedValue + json.Substring(closingBrace);
    }

    private static string EscapeJson(string value)
    {
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    }
}

/// <summary>
/// Runtime-safe Unity performance controls. The same source is compiled into the
/// HorizonCore runtime and the M overlay; only one instance owns global Unity settings.
/// </summary>
public sealed class HorizonOptimizer : IDisposable
{
    private sealed class TerrainState
    {
        public Terrain Terrain = null!;
        public float DetailDistance;
        public float TreeDistance;
        public float DetailDensity;
    }

    private sealed class MirrorState
    {
        public Camera Camera = null!;
        public bool Enabled;
        public RenderTexture? Texture;
        public int Width;
        public int Height;
    }

    private sealed class BehaviourState
    {
        public Behaviour Behaviour = null!;
        public bool Enabled;
    }

    private readonly Action<string>? _log;
    private readonly Dictionary<int, TerrainState> _terrainStates = new Dictionary<int, TerrainState>();
    private readonly Dictionary<int, MirrorState> _mirrorStates = new Dictionary<int, MirrorState>();
    private readonly Dictionary<int, BehaviourState> _postEffectStates = new Dictionary<int, BehaviourState>();
    private bool _ownsUnitySettings;
    private HorizonPerformanceOptions _options;
    private string _lastFingerprint = string.Empty;
    private float _nextSettingsPollAt;
    private float _nextWorldScanAt;
    private float _nextMemorySampleAt;
    private bool _baselineCaptured;
    private int _originalVSync;
    private int _originalTargetFrameRate;
    private float _originalShadowDistance;
    private float _originalLodBias;
    private float _originalFixedDeltaTime;
    private ShadowQuality _originalShadows;
    private ShadowResolution _originalShadowResolution;
    private bool _originalSoftVegetation;
    private int _originalAntiAliasing;
    private bool _originalAutoSyncTransforms;
    private bool _gcBaselineCaptured;
    private GarbageCollector.Mode _originalGcMode = GarbageCollector.Mode.Enabled;
    private ulong _originalIncrementalTimeSlice;
    private float _nextAntiStutterGcAt;
    private float _originalMaximumDeltaTime;
    private int _originalAsyncUploadTimeSlice;
    private int _originalAsyncUploadBufferSize;
    private bool _priorityBaselineCaptured;
    private ProcessPriorityClass _originalPriority;
    private bool _priorityWarningLogged;
    private bool _pauseCleanupStarted;
    private AsyncOperation? _pauseCleanupOperation;
    private bool _incrementalGcWarningLogged;
    private bool _incrementalGcStatusLogged;
    private float _fps = 60f;
    private float _frameTimeMs = 16.7f;
    private float _ramMegabytes;
    private bool _disposed;

    private static readonly string[] PostProcessingTokens =
    {
        "PostProcess", "PostProcessing", "Bloom", "MotionBlur",
        "AmbientOcclusion", "DepthOfField", "ColorGrading"
    };

    public HorizonOptimizer(Action<string>? logger, bool applySettings)
    {
        _log = logger;
        _ownsUnitySettings = applySettings;
        _options = HorizonPerformanceConfigStore.Load();
        _lastFingerprint = _options.Fingerprint();
        _nextSettingsPollAt = 0f;
        _nextWorldScanAt = 0f;
    }

    public bool Enabled => _options.Enabled;
    public string Profile => _options.Profile;
    public string TargetFrameRate => _options.TargetFrameRate;
    public bool OptimizeVegetation => _options.OptimizeVegetation;
    public bool OptimizeMirrors => _options.OptimizeMirrors;
    public bool IncrementalGc => _options.IncrementalGc;
    public bool AntiStutter => _options.AntiStutter;
    public bool DisablePostProcessing => _options.DisablePostProcessing;
    public bool DisablePhysicsAutoSync => _options.DisablePhysicsAutoSync;
    public bool HighProcessPriority => _options.HighProcessPriority;
    public float FramesPerSecond => _fps;
    public float FrameTimeMilliseconds => _frameTimeMs;
    public float RamMegabytes => _ramMegabytes;
    public int TargetFrameRateIndex => _options.TargetFrameRate switch
    {
        "60" => 1,
        "120" => 2,
        "144" => 3,
        _ => 0
    };

    public void Tick()
    {
        if (_disposed)
            return;

        UpdateTelemetry();
        if (_ownsUnitySettings &&
            _options.Enabled &&
            _options.Profile != "Standard" &&
            _options.AntiStutter)
        {
            UpdateAntiStutterGc();
        }

        if (Time.unscaledTime >= _nextSettingsPollAt)
        {
            _nextSettingsPollAt = Time.unscaledTime + 1.5f;
            var latest = HorizonPerformanceConfigStore.Load();
            var fingerprint = latest.Fingerprint();
            if (!string.Equals(fingerprint, _lastFingerprint, StringComparison.Ordinal))
            {
                _options = latest;
                _lastFingerprint = fingerprint;
                if (_ownsUnitySettings)
                    ApplyCurrentSettings();
            }
        }

        if (!_ownsUnitySettings)
            return;

        if (!_baselineCaptured)
            ApplyCurrentSettings();

        if (Time.unscaledTime >= _nextWorldScanAt)
        {
            _nextWorldScanAt = Time.unscaledTime + 2.5f;
            RefreshWorldObjects();
        }

        UpdateMirrorCameraCadence();
        UpdatePausedAssetCleanup();
    }

    public void SetEnabled(bool enabled)
    {
        _options.Enabled = enabled;
        SaveAndApply();
    }

    public void SetProfile(string? profile)
    {
        _options.Profile = HorizonPerformanceConfigStore.NormalizeProfile(profile);
        SaveAndApply();
    }

    public void SetTargetFrameRateIndex(int index)
    {
        _options.TargetFrameRate = index switch
        {
            1 => "60",
            2 => "120",
            3 => "144",
            _ => "Unlimited"
        };
        SaveAndApply();
    }

    public void SetOptimizeVegetation(bool value) { _options.OptimizeVegetation = value; SaveAndApply(); }
    public void SetOptimizeMirrors(bool value) { _options.OptimizeMirrors = value; SaveAndApply(); }
    public void SetIncrementalGc(bool value) { _options.IncrementalGc = value; SaveAndApply(); }
    public void SetAntiStutter(bool value) { _options.AntiStutter = value; SaveAndApply(); }
    public void SetDisablePostProcessing(bool value) { _options.DisablePostProcessing = value; SaveAndApply(); }
    public void SetDisablePhysicsAutoSync(bool value) { _options.DisablePhysicsAutoSync = value; SaveAndApply(); }
    public void SetHighProcessPriority(bool value) { _options.HighProcessPriority = value; SaveAndApply(); }

    private void SaveAndApply()
    {
        _options.Profile = HorizonPerformanceConfigStore.NormalizeProfile(_options.Profile);
        _options.TargetFrameRate = HorizonPerformanceConfigStore.NormalizeFrameRate(_options.TargetFrameRate);
        HorizonPerformanceConfigStore.Save(_options);
        _lastFingerprint = _options.Fingerprint();
        if (_ownsUnitySettings)
            ApplyCurrentSettings();
    }

    private void UpdateTelemetry()
    {
        var delta = Time.unscaledDeltaTime;
        if (delta > 0.000001f)
        {
            var instantFps = 1f / delta;
            _fps = Mathf.Lerp(_fps, instantFps, 1f - Mathf.Exp(-delta * 6f));
            _frameTimeMs = delta * 1000f;
        }

        if (Time.unscaledTime < _nextMemorySampleAt)
            return;
        _nextMemorySampleAt = Time.unscaledTime + 0.5f;
        try
        {
            using (var process = Process.GetCurrentProcess())
                _ramMegabytes = process.WorkingSet64 / (1024f * 1024f);
        }
        catch
        {
            _ramMegabytes = GC.GetTotalMemory(false) / (1024f * 1024f);
        }
    }

    private void CaptureBaseline()
    {
        if (_baselineCaptured)
            return;

        _originalVSync = QualitySettings.vSyncCount;
        _originalTargetFrameRate = Application.targetFrameRate;
        _originalShadowDistance = QualitySettings.shadowDistance;
        _originalLodBias = QualitySettings.lodBias;
        _originalShadows = QualitySettings.shadows;
        _originalShadowResolution = QualitySettings.shadowResolution;
        _originalSoftVegetation = QualitySettings.softVegetation;
        _originalAntiAliasing = QualitySettings.antiAliasing;
        _originalFixedDeltaTime = Time.fixedDeltaTime;
        _originalMaximumDeltaTime = Time.maximumDeltaTime;
        _originalAutoSyncTransforms = Physics.autoSyncTransforms;
        _originalAsyncUploadTimeSlice = QualitySettings.asyncUploadTimeSlice;
        _originalAsyncUploadBufferSize = QualitySettings.asyncUploadBufferSize;
        CaptureIncrementalGcBaseline();
        _baselineCaptured = true;
    }

    private void ApplyCurrentSettings()
    {
        try
        {
            CaptureBaseline();
            RestoreOriginalValues();

            if (!_options.Enabled || _options.Profile == "Standard")
            {
                _log?.Invoke(_options.Enabled
                    ? "Standard profile selected; original Unity values restored."
                    : "FPS optimizer disabled; original Unity values restored.");
                return;
            }

            var maximum = _options.Profile == "MaxFps";
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = ParseTargetFrameRate(_options.TargetFrameRate);
            QualitySettings.lodBias = Mathf.Min(_originalLodBias, maximum ? 0.45f : 0.75f);
            QualitySettings.shadowResolution = ShadowResolution.Low;
            QualitySettings.shadowDistance = Mathf.Min(_originalShadowDistance, maximum ? 28f : 110f);
            QualitySettings.shadows = maximum
                ? ShadowQuality.Disable
                : _originalShadows == ShadowQuality.Disable ? ShadowQuality.Disable : ShadowQuality.HardOnly;
            Time.fixedDeltaTime = 0.02f;

            if (_options.AntiStutter)
            {
                Time.maximumDeltaTime = 0.0333f;
                QualitySettings.asyncUploadTimeSlice = 4;
                QualitySettings.asyncUploadBufferSize = 32;
            }

            if (maximum)
            {
                QualitySettings.softVegetation = false;
                QualitySettings.antiAliasing = 0;
            }

            if (_options.DisablePhysicsAutoSync)
                Physics.autoSyncTransforms = false;

            if (_options.IncrementalGc)
                TryEnableIncrementalGc();
            if (_options.HighProcessPriority || maximum)
                TrySetHighProcessPriority();

            RefreshWorldObjects();
            _nextWorldScanAt = Time.unscaledTime + 2.5f;
            _log?.Invoke(maximum
                ? "Maximum FPS profile applied (shadows disabled, lower LOD/vegetation, mirror throttling)."
                : "Balanced profile applied (shorter shadows, lower LOD/vegetation and optional incremental GC).");
        }
        catch (Exception ex)
        {
            _log?.Invoke("Could not apply every performance setting: " + ex.GetType().Name + ": " + ex.Message);
        }
    }

    private static int ParseTargetFrameRate(string value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var fps) &&
               (fps == 60 || fps == 120 || fps == 144)
            ? fps
            : -1;
    }

    private void RestoreOriginalValues()
    {
        if (!_baselineCaptured)
            return;

        try { QualitySettings.vSyncCount = _originalVSync; } catch { }
        try { Application.targetFrameRate = _originalTargetFrameRate; } catch { }
        try { QualitySettings.shadowDistance = _originalShadowDistance; } catch { }
        try { QualitySettings.lodBias = _originalLodBias; } catch { }
        try { QualitySettings.shadows = _originalShadows; } catch { }
        try { QualitySettings.shadowResolution = _originalShadowResolution; } catch { }
        try { QualitySettings.softVegetation = _originalSoftVegetation; } catch { }
        try { QualitySettings.antiAliasing = _originalAntiAliasing; } catch { }
        try { Time.fixedDeltaTime = _originalFixedDeltaTime; } catch { }
        try { Time.maximumDeltaTime = _originalMaximumDeltaTime; } catch { }
        try { QualitySettings.asyncUploadTimeSlice = _originalAsyncUploadTimeSlice; } catch { }
        try { QualitySettings.asyncUploadBufferSize = _originalAsyncUploadBufferSize; } catch { }
        try { Physics.autoSyncTransforms = _originalAutoSyncTransforms; } catch { }
        RestoreTerrainStates();
        RestoreMirrorStates();
        RestorePostProcessingStates();
        RestoreIncrementalGc();
        RestoreProcessPriority();
    }

    private void RefreshWorldObjects()
    {
        var active = _options.Enabled && _options.Profile != "Standard";
        if (!active)
        {
            RestoreTerrainStates();
            RestoreMirrorStates();
            RestorePostProcessingStates();
            return;
        }

        Camera[] cameras;
        try
        {
            cameras = UnityEngine.Object.FindObjectsOfType<Camera>();
        }
        catch
        {
            cameras = Array.Empty<Camera>();
        }

        var maximum = _options.Profile == "MaxFps";
        if (_options.OptimizeVegetation)
            ApplyTerrainOptimization(maximum);
        else
            RestoreTerrainStates();

        if (_options.OptimizeMirrors)
            ApplyMirrorOptimization(maximum, cameras);
        else
            RestoreMirrorStates();

        if (_options.DisablePostProcessing || maximum)
            ApplyPostProcessingOptimization(cameras);
        else
            RestorePostProcessingStates();
    }

    private void ApplyTerrainOptimization(bool maximum)
    {
        Terrain[] terrains;
        try { terrains = Terrain.activeTerrains; }
        catch { return; }

        var distanceScale = maximum ? 0.28f : 0.62f;
        var densityScale = maximum ? 0.20f : 0.58f;
        foreach (var terrain in terrains)
        {
            if (terrain == null)
                continue;

            var id = terrain.GetInstanceID();
            if (!_terrainStates.TryGetValue(id, out var state))
            {
                state = new TerrainState
                {
                    Terrain = terrain,
                    DetailDistance = terrain.detailObjectDistance,
                    TreeDistance = terrain.treeDistance,
                    DetailDensity = terrain.detailObjectDensity
                };
                _terrainStates[id] = state;
            }

            try
            {
                terrain.detailObjectDistance = state.DetailDistance * distanceScale;
                terrain.treeDistance = state.TreeDistance * distanceScale;
                terrain.detailObjectDensity = state.DetailDensity * densityScale;
            }
            catch (Exception ex)
            {
                _log?.Invoke("Terrain LOD update skipped: " + ex.Message);
            }
        }
    }

    private void RestoreTerrainStates()
    {
        foreach (var state in _terrainStates.Values)
        {
            if (state.Terrain == null)
                continue;
            try
            {
                state.Terrain.detailObjectDistance = state.DetailDistance;
                state.Terrain.treeDistance = state.TreeDistance;
                state.Terrain.detailObjectDensity = state.DetailDensity;
            }
            catch { }
        }
        _terrainStates.Clear();
    }

    private void ApplyMirrorOptimization(bool maximum, Camera[] cameras)
    {
        foreach (var camera in cameras)
        {
            if (camera == null || !IsMirrorCamera(camera))
                continue;

            var id = camera.GetInstanceID();
            if (!_mirrorStates.TryGetValue(id, out var state))
            {
                var texture = camera.targetTexture;
                state = new MirrorState
                {
                    Camera = camera,
                    Enabled = camera.enabled,
                    Texture = texture,
                    Width = texture != null ? texture.width : 0,
                    Height = texture != null ? texture.height : 0
                };
                _mirrorStates[id] = state;
            }

            if (state.Texture != null && state.Width > 0 && state.Height > 0)
            {
                var scale = maximum ? 0.35f : 0.5f;
                var width = Mathf.Max(128, Mathf.RoundToInt(state.Width * scale));
                var height = Mathf.Max(128, Mathf.RoundToInt(state.Height * scale));
                ResizeRenderTexture(state.Texture, width, height);
            }
        }
    }

    private static bool IsMirrorCamera(Camera camera)
    {
        var names = (camera.name ?? string.Empty) + " " +
                    (camera.targetTexture != null ? camera.targetTexture.name : string.Empty);
        for (var current = camera.transform; current != null; current = current.parent)
        {
            names += " " + (current.name ?? string.Empty);
            if (current == camera.transform.root)
                break;
        }

        return names.IndexOf("mirror", StringComparison.OrdinalIgnoreCase) >= 0 ||
               names.IndexOf("rearview", StringComparison.OrdinalIgnoreCase) >= 0 ||
               names.IndexOf("rear-view", StringComparison.OrdinalIgnoreCase) >= 0 ||
               names.IndexOf("rear_view", StringComparison.OrdinalIgnoreCase) >= 0 ||
               names.IndexOf("backmirror", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void ResizeRenderTexture(RenderTexture texture, int width, int height)
    {
        if (texture == null || texture.width == width && texture.height == height)
            return;

        try
        {
            texture.Release();
            texture.width = width;
            texture.height = height;
            texture.Create();
        }
        catch { }
    }

    private void UpdateMirrorCameraCadence()
    {
        if (!_options.Enabled || _options.Profile == "Standard" || !_options.OptimizeMirrors)
            return;

        var cadence = _options.Profile == "MaxFps" ? 3 : 2;
        var renderThisFrame = Time.frameCount % cadence == 0;
        foreach (var state in _mirrorStates.Values)
        {
            if (state.Camera == null)
                continue;
            try { state.Camera.enabled = state.Enabled && renderThisFrame; } catch { }
        }
    }

    private void RestoreMirrorStates()
    {
        foreach (var state in _mirrorStates.Values)
        {
            if (state.Camera != null)
            {
                try { state.Camera.enabled = state.Enabled; } catch { }
            }
            if (state.Texture != null && state.Width > 0 && state.Height > 0)
                ResizeRenderTexture(state.Texture, state.Width, state.Height);
        }
        _mirrorStates.Clear();
    }

    private void ApplyPostProcessingOptimization(Camera[] cameras)
    {
        // Post-processing components in this game are camera-attached. Inspect only
        // camera component lists instead of enumerating every Behaviour in the scene.
        foreach (var camera in cameras)
        {
            if (camera == null)
                continue;

            Behaviour[] behaviours;
            try { behaviours = camera.GetComponents<Behaviour>(); }
            catch { continue; }

            foreach (var behaviour in behaviours)
            {
                if (behaviour == null)
                    continue;

                var typeName = behaviour.GetType().Name;
                var isPostEffect = false;
                foreach (var token in PostProcessingTokens)
                {
                    if (typeName.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isPostEffect = true;
                        break;
                    }
                }

                if (!isPostEffect)
                    continue;

                var id = behaviour.GetInstanceID();
                if (!_postEffectStates.ContainsKey(id))
                {
                    _postEffectStates[id] = new BehaviourState
                    {
                        Behaviour = behaviour,
                        Enabled = behaviour.enabled
                    };
                }

                try { behaviour.enabled = false; } catch { }
            }
        }
    }

    private void RestorePostProcessingStates()
    {
        foreach (var state in _postEffectStates.Values)
        {
            if (state.Behaviour == null)
                continue;
            try { state.Behaviour.enabled = state.Enabled; } catch { }
        }
        _postEffectStates.Clear();
    }

    private void CaptureIncrementalGcBaseline()
    {
        if (_gcBaselineCaptured)
            return;

        try
        {
            _originalGcMode = GarbageCollector.GCMode;
            _originalIncrementalTimeSlice = GarbageCollector.incrementalTimeSliceNanoseconds;
        }
        catch
        {
            _originalGcMode = GarbageCollector.Mode.Enabled;
            _originalIncrementalTimeSlice = 3_000_000UL;
        }

        _gcBaselineCaptured = true;
    }

    private void TryEnableIncrementalGc()
    {
        CaptureIncrementalGcBaseline();

        try
        {
            GarbageCollector.GCMode = GarbageCollector.Mode.Enabled;
            if (!GarbageCollector.isIncremental)
            {
                if (!_incrementalGcWarningLogged)
                {
                    _incrementalGcWarningLogged = true;
                    _log?.Invoke("Incremental GC is not enabled by the game build or is unsupported on this platform.");
                }

                return;
            }

            var targetBudget = _options.Profile == "MaxFps"
                ? 1_000_000UL
                : 1_500_000UL;
            GarbageCollector.incrementalTimeSliceNanoseconds = targetBudget;

            if (!_incrementalGcStatusLogged)
            {
                _incrementalGcStatusLogged = true;
                _log?.Invoke(
                    "Incremental GC is enabled; frame slice budget is " +
                    (targetBudget / 1_000_000f).ToString("0.0", CultureInfo.InvariantCulture) +
                    " ms.");
            }
        }
        catch (Exception ex)
        {
            if (!_incrementalGcWarningLogged)
            {
                _incrementalGcWarningLogged = true;
                _log?.Invoke("Incremental GC setup failed: " + ex.Message);
            }
        }
    }

    private void UpdateAntiStutterGc()
    {
        if (Time.unscaledTime < _nextAntiStutterGcAt)
            return;

        if (Time.unscaledDeltaTime > 0.022f)
            return;

        try
        {
            if (!GarbageCollector.isIncremental)
                return;

            GarbageCollector.CollectIncremental(2_000_000UL);
            _nextAntiStutterGcAt = Time.unscaledTime + 0.35f;
        }
        catch
        {
            _nextAntiStutterGcAt = Time.unscaledTime + 1f;
        }
    }

    private void RestoreIncrementalGc()
    {
        if (!_gcBaselineCaptured)
            return;

        try { GarbageCollector.incrementalTimeSliceNanoseconds = _originalIncrementalTimeSlice; } catch { }
        try { GarbageCollector.GCMode = _originalGcMode; } catch { }
    }

    private void TrySetHighProcessPriority()
    {
        try
        {
            using (var process = Process.GetCurrentProcess())
            {
                if (!_priorityBaselineCaptured)
                {
                    _originalPriority = process.PriorityClass;
                    _priorityBaselineCaptured = true;
                }

                if (process.PriorityClass != ProcessPriorityClass.High)
                    process.PriorityClass = ProcessPriorityClass.High;
            }
        }
        catch (Exception ex)
        {
            if (!_priorityWarningLogged)
            {
                _priorityWarningLogged = true;
                _log?.Invoke("Could not raise game process priority: " + ex.Message);
            }
        }
    }

    private void RestoreProcessPriority()
    {
        if (!_priorityBaselineCaptured)
            return;
        try
        {
            using (var process = Process.GetCurrentProcess())
                process.PriorityClass = _originalPriority;
        }
        catch { }
        _priorityBaselineCaptured = false;
    }

    private void UpdatePausedAssetCleanup()
    {
        if (!_options.Enabled || _options.Profile == "Standard" || Time.timeScale > 0.001f)
        {
            _pauseCleanupStarted = false;
            _pauseCleanupOperation = null;
            return;
        }

        if (_pauseCleanupStarted || _pauseCleanupOperation != null && !_pauseCleanupOperation.isDone)
            return;

        _pauseCleanupStarted = true;
        try
        {
            _pauseCleanupOperation = Resources.UnloadUnusedAssets();
            _log?.Invoke("Paused asset cleanup started; no unused-assets sweep is run while the vehicle is moving.");
        }
        catch (Exception ex)
        {
            _log?.Invoke("Paused asset cleanup was skipped: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_ownsUnitySettings)
            RestoreOriginalValues();
    }
}
