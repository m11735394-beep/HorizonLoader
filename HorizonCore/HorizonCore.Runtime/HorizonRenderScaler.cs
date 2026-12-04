using System;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorizonPerformance;

/// <summary>
/// Native Unity dynamic render scaler for the Built-in Render Pipeline.
/// The main camera renders 3D content into a reduced RenderTexture and the
/// final image is upscaled with bilinear filtering by OnRenderImage.
/// IMGUI/OnGUI is rendered by Unity after the camera pass and is therefore
/// kept at the native back-buffer resolution.
/// </summary>
public sealed class HorizonRenderScaler : MonoBehaviour
{
    public const int NativePercent = 100;
    public const int MinimumPercent = 50;
    public const int MaximumPercent = 100;

    private static readonly int[] Presets = { 100, 85, 77, 67, 59 };
    private static HorizonRenderScaler? _instance;

    private readonly object _sync = new object();
    private RenderTexture? _renderTexture;
    private Camera? _camera;
    private RenderScaleCameraHook? _cameraHook;
    private RenderTexture? _originalTargetTexture;
    private bool _originalForceIntoRenderTexture;
    private bool _capturedCameraState;
    private int _lastScreenWidth;
    private int _lastScreenHeight;
    private int _lastAppliedPercent = -1;
    private float _nextConfigPollAt;
    private string _lastSceneName = string.Empty;
    private int _percent = NativePercent;
    private bool _applying;

    public static HorizonRenderScaler? Instance => _instance;

    public int Percent => _percent;

    public bool IsActive => _percent < NativePercent && _renderTexture != null && _camera != null;

    public int RenderWidth =>
        IsActive ? _renderTexture!.width : Screen.width;

    public int RenderHeight =>
        IsActive ? _renderTexture!.height : Screen.height;

    public string ResolutionText =>
        string.Format(
            System.Globalization.CultureInfo.InvariantCulture,
            "Рендер: {0}x{1} -> {2}x{3}",
            RenderWidth,
            RenderHeight,
            Screen.width,
            Screen.height);

    public static HorizonRenderScaler Ensure()
    {
        if (_instance != null)
            return _instance;

        var host = new GameObject("HorizonRenderScaler");
        host.hideFlags = HideFlags.HideAndDontSave;
        DontDestroyOnLoad(host);
        _instance = host.AddComponent<HorizonRenderScaler>();
        return _instance;
    }

    private void Awake()
    {
        if (_instance != null && !ReferenceEquals(_instance, this))
        {
            Destroy(this);
            return;
        }

        _instance = this;
        DontDestroyOnLoad(gameObject);
        _lastSceneName = SceneManager.GetActiveScene().name ?? string.Empty;
        SceneManager.sceneLoaded += OnSceneLoaded;

        var configured = LoadConfiguredPercent(NativePercent);
        ApplyPercent(configured, persist: false);
    }

    private void Update()
    {
        if (Time.unscaledTime >= _nextConfigPollAt)
        {
            _nextConfigPollAt = Time.unscaledTime + 0.75f;
            var configured = LoadConfiguredPercent(_percent);
            if (configured != _percent)
                ApplyPercent(configured, persist: false);
        }

        if (_percent >= NativePercent)
            return;

        var scene = SceneManager.GetActiveScene();
        var sceneName = scene.name ?? string.Empty;
        if (!string.Equals(sceneName, _lastSceneName, StringComparison.Ordinal))
        {
            _lastSceneName = sceneName;
            RebindCamera();
            return;
        }

        if (Screen.width != _lastScreenWidth ||
            Screen.height != _lastScreenHeight ||
            !IsUsableCamera(_camera))
        {
            RebindCamera();
        }
    }

    public void SetPercent(int percent, bool persist = true)
    {
        var normalized = Mathf.Clamp(percent, MinimumPercent, MaximumPercent);
        if (_percent == normalized && _lastAppliedPercent == normalized)
            return;

        ApplyPercent(normalized, persist);
    }

    public bool IsPreset(int percent)
    {
        for (var i = 0; i < Presets.Length; i++)
        {
            if (Presets[i] == percent)
                return true;
        }

        return false;
    }

    public static int[] GetPresets()
    {
        var copy = new int[Presets.Length];
        Array.Copy(Presets, copy, Presets.Length);
        return copy;
    }

    private void ApplyPercent(int percent, bool persist)
    {
        if (_applying)
            return;

        _applying = true;
        try
        {
            percent = Mathf.Clamp(percent, MinimumPercent, MaximumPercent);
            _percent = percent;

            if (persist)
                SaveConfiguredPercent(percent);

            if (percent >= NativePercent)
            {
                DisableScaling();
                return;
            }

            RebindCamera();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("HorizonRenderScaler: failed to apply render scale: " + ex.Message);
            DisableScaling();
        }
        finally
        {
            _applying = false;
        }
    }

    private void RebindCamera()
    {
        if (_percent >= NativePercent)
        {
            DisableScaling();
            return;
        }

        var targetCamera = Camera.main;
        if (!IsUsableCamera(targetCamera))
        {
            ReleaseRenderTexture();
            _camera = null;
            _lastAppliedPercent = -1;
            return;
        }

        if (!ReferenceEquals(_camera, targetCamera))
        {
            RestoreCameraState();
            _camera = targetCamera;
            CaptureCameraState(_camera);
            AttachHook(_camera);
        }

        var width = Mathf.Max(1, Mathf.RoundToInt(Screen.width * (_percent / 100f)));
        var height = Mathf.Max(1, Mathf.RoundToInt(Screen.height * (_percent / 100f)));

        if (_renderTexture == null ||
            _renderTexture.width != width ||
            _renderTexture.height != height)
        {
            CreateRenderTexture(width, height);
        }

        if (_renderTexture == null)
            return;

        try
        {
            _camera.targetTexture = _renderTexture;
            _camera.forceIntoRenderTexture = true;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("HorizonRenderScaler: camera target setup failed: " + ex.Message);
            DisableScaling();
            return;
        }

        _lastScreenWidth = Screen.width;
        _lastScreenHeight = Screen.height;
        _lastAppliedPercent = _percent;
    }

    private void AttachHook(Camera camera)
    {
        if (_cameraHook != null && ReferenceEquals(_cameraHook.gameObject, camera.gameObject))
            return;

        RemoveHook();

        try
        {
            _cameraHook = camera.GetComponent<RenderScaleCameraHook>();
            if (_cameraHook == null)
                _cameraHook = camera.gameObject.AddComponent<RenderScaleCameraHook>();

            _cameraHook.Initialize(this);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("HorizonRenderScaler: could not attach camera hook: " + ex.Message);
            _cameraHook = null;
        }
    }

    private void RemoveHook()
    {
        if (_cameraHook == null)
            return;

        try
        {
            if (_cameraHook != null)
                Destroy(_cameraHook);
        }
        catch
        {
        }

        _cameraHook = null;
    }

    internal void Blit(RenderTexture source, RenderTexture destination)
    {
        if (source == null || destination == null)
            return;

        Graphics.Blit(source, destination);
    }

    private void CaptureCameraState(Camera camera)
    {
        if (_capturedCameraState)
            return;

        _originalTargetTexture = camera.targetTexture;
        _originalForceIntoRenderTexture = camera.forceIntoRenderTexture;
        _capturedCameraState = true;
    }

    private void RestoreCameraState()
    {
        if (_camera == null || !_capturedCameraState)
            return;

        try
        {
            _camera.targetTexture = _originalTargetTexture;
            _camera.forceIntoRenderTexture = _originalForceIntoRenderTexture;
        }
        catch
        {
        }

        _originalTargetTexture = null;
        _capturedCameraState = false;
        RemoveHook();
    }

    private void DisableScaling()
    {
        _percent = NativePercent;
        RestoreCameraState();
        ReleaseRenderTexture();
        _camera = null;
        _lastAppliedPercent = NativePercent;
        _lastScreenWidth = Screen.width;
        _lastScreenHeight = Screen.height;
    }

    private void CreateRenderTexture(int width, int height)
    {
        ReleaseRenderTexture();

        var texture = new RenderTexture(width, height, 24, RenderTextureFormat.Default)
        {
            name = "HorizonRenderScale_" + width + "x" + height,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            useMipMap = false,
            autoGenerateMips = false,
            antiAliasing = 1
        };

        texture.Create();
        _renderTexture = texture;
    }

    private void ReleaseRenderTexture()
    {
        if (_renderTexture == null)
            return;

        try
        {
            _renderTexture.Release();
        }
        catch
        {
        }

        Destroy(_renderTexture);
        _renderTexture = null;
    }

    private static bool IsUsableCamera(Camera? camera)
    {
        return camera != null &&
               camera.isActiveAndEnabled &&
               camera.gameObject.activeInHierarchy;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _lastSceneName = scene.name ?? string.Empty;
        if (_percent < NativePercent)
            RebindCamera();
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        RestoreCameraState();
        ReleaseRenderTexture();

        if (ReferenceEquals(_instance, this))
            _instance = null;
    }

    private static string ConfigPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "config.json");

    private static int LoadConfiguredPercent(int fallback)
    {
        try
        {
            if (!File.Exists(ConfigPath))
                return Mathf.Clamp(fallback, MinimumPercent, MaximumPercent);

            var json = File.ReadAllText(ConfigPath);
            var match = System.Text.RegularExpressions.Regex.Match(
                json,
                "\"RenderScalePercent\"\\s*:\\s*(-?\\d+)",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);

            if (match.Success &&
                int.TryParse(
                    match.Groups[1].Value,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var number))
            {
                return Mathf.Clamp(number, MinimumPercent, MaximumPercent);
            }
        }
        catch
        {
            // A broken optional graphics setting must never prevent the game from starting.
        }

        return Mathf.Clamp(fallback, MinimumPercent, MaximumPercent);
    }

    private static void SaveConfiguredPercent(int percent)
    {
        try
        {
            var path = ConfigPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            if (!File.Exists(path))
            {
                File.WriteAllText(
                    path,
                    "{\"RenderScalePercent\":" +
                    percent.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                    "}");
                return;
            }

            var json = File.ReadAllText(path);
            var pattern = "\"RenderScalePercent\"\\s*:\\s*-?\\d+";
            var replacement = "\"RenderScalePercent\":" +
                              percent.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (System.Text.RegularExpressions.Regex.IsMatch(
                json,
                pattern,
                System.Text.RegularExpressions.RegexOptions.CultureInvariant))
            {
                json = System.Text.RegularExpressions.Regex.Replace(
                    json,
                    pattern,
                    replacement,
                    System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            }
            else
            {
                var closingBrace = json.LastIndexOf('}');
                if (closingBrace >= 0)
                {
                    var prefix = json.Substring(0, closingBrace).TrimEnd();
                    var needsComma = prefix.Length > 0 && prefix[prefix.Length - 1] != '{';
                    json = prefix +
                           (needsComma ? "," : string.Empty) +
                           "\"RenderScalePercent\":" +
                           percent.ToString(System.Globalization.CultureInfo.InvariantCulture) +
                           json.Substring(closingBrace);
                }
            }

            File.WriteAllText(path, json);
        }
        catch
        {
            // Launcher persistence is the authoritative path; runtime persistence is best-effort.
        }
    }

    private sealed class RenderScaleCameraHook : MonoBehaviour
    {
        private HorizonRenderScaler? _owner;

        public void Initialize(HorizonRenderScaler owner)
        {
            _owner = owner;
            hideFlags = HideFlags.HideAndDontSave;
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (_owner != null)
                _owner.Blit(source, destination);
            else
                Graphics.Blit(source, destination);
        }

        private void OnDestroy()
        {
            _owner = null;
        }
    }
}
