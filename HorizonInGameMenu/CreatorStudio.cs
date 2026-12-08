using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorizonInGameMenu;

public sealed partial class HorizonOverlayBehaviour
{
    private bool _creatorVerified;
    private bool _creatorTestMode;
    private string _creatorDisplayName = string.Empty;
    private string _creatorBadgeTitle = "Creator";
    private bool _creatorFreecam;
    private bool _creatorHideHud;
    private float _creatorFlightSpeed = 8f;
    private float _creatorFov = 70f;
    private float _creatorOriginalFov = 70f;
    private float _creatorTargetTimeScale = 1f;
    private float _creatorOriginalTimeScale = 1f;
    private float _creatorOriginalFixedDeltaTime = 0.02f;
    private float _creatorTimeOfDay = 12f;
    private float _creatorAppliedTimeOfDay = float.NaN;
    private bool _creatorTimeOfDayEnabled;
    private float _creatorConfigRefreshAt;
    private float _creatorNextTimeApplyAt;
    private float _creatorNextSunScanAt;
    private int _creatorSceneHandle = -1;
    private CursorLockMode _creatorOriginalCursorLockState;
    private bool _creatorOriginalCursorVisible = true;

    private readonly Dictionary<GameObject, bool> _creatorHudObjectStates = new();
    private readonly Dictionary<Behaviour, bool> _creatorHudBehaviourStates = new();
    private readonly Dictionary<Behaviour, bool> _creatorPlayerControlStates = new();
    private readonly Dictionary<Collider, bool> _creatorPlayerColliderStates = new();
    private readonly List<CreatorTimeBinding> _creatorTimeBindings = new();

    private Transform? _creatorCameraOriginalParent;
    private Vector3 _creatorCameraOriginalLocalPosition;
    private Quaternion _creatorCameraOriginalLocalRotation;
    private Vector3 _creatorCameraOriginalPosition;
    private Quaternion _creatorCameraOriginalRotation;
    private Camera? _creatorCamera;
    private Light? _creatorSun;
    private Quaternion _creatorOriginalSunRotation;
    private float _creatorOriginalSunIntensity;
    private Color _creatorOriginalSunColor = Color.white;
    private bool _creatorSunSnapshotTaken;
    private bool _creatorTimeBindingsScanned;
    private Transform? _creatorPlayer;
    private Transform? _creatorVehicle;
    private Rigidbody? _creatorVehicleBody;
    private Vector3 _creatorCheckpointPlayerPosition;
    private Quaternion _creatorCheckpointPlayerRotation;
    private Vector3 _creatorCheckpointVehiclePosition;
    private Quaternion _creatorCheckpointVehicleRotation;
    private bool _creatorCheckpointSaved;
    private GUIStyle? _creatorSectionStyle;

    private static readonly string CreatorConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HorizonLoader",
        "config.json");

    private sealed class CreatorTimeBinding
    {
        public Component Owner { get; init; } = null!;
        public MemberInfo Member { get; init; } = null!;
        public object? OriginalValue { get; init; }
        public bool IsNormalized { get; init; }
    }

    [DataContract]
    private sealed class CreatorConfigSnapshot
    {
        [DataMember(Name = "isCreatorVerified")]
        public bool IsCreatorVerified { get; set; }

        [DataMember(Name = "creatorTestMode")]
        public bool CreatorTestMode { get; set; }

        [DataMember(Name = "creatorDisplayName")]
        public string CreatorDisplayName { get; set; } = string.Empty;

        [DataMember(Name = "creatorBadgeTitle")]
        public string CreatorBadgeTitle { get; set; } = "Creator";
    }

    private void InitializeCreatorStudio()
    {
        LoadCreatorConfiguration();
        _creatorCamera = Camera.main;
        _creatorOriginalTimeScale = Time.timeScale;
        _creatorOriginalFixedDeltaTime = Mathf.Max(Time.fixedDeltaTime, 0.0001f);
        _creatorSceneHandle = SceneManager.GetActiveScene().handle;

        if (IsCreatorStudioAvailable)
            _tab = OverlayTab.CreatorStudio;
    }

    private void LoadCreatorConfiguration()
    {
        try
        {
            if (!File.Exists(CreatorConfigPath))
            {
                _creatorVerified = false;
                _creatorTestMode = false;
                _creatorDisplayName = string.Empty;
                _creatorBadgeTitle = "Creator";
                return;
            }

            using var stream = new FileStream(
                CreatorConfigPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            if (new DataContractJsonSerializer(typeof(CreatorConfigSnapshot)).ReadObject(stream)
                is not CreatorConfigSnapshot config)
                return;

            _creatorVerified = config.IsCreatorVerified;
            _creatorTestMode = config.CreatorTestMode;
            _creatorDisplayName = config.CreatorDisplayName ?? string.Empty;
            _creatorBadgeTitle = string.IsNullOrWhiteSpace(config.CreatorBadgeTitle)
                ? "Creator"
                : config.CreatorBadgeTitle;
        }
        catch
        {
            // A transient config write must not interrupt the in-game Update loop.
        }
    }

    private void EnsureCreatorStyles()
    {
        if (_creatorSectionStyle != null || _titleStyle == null)
            return;

        _creatorSectionStyle = new GUIStyle(_titleStyle)
        {
            fontSize = 17,
            fontStyle = FontStyle.Bold
        };
    }

    private bool IsCreatorStudioAvailable => _creatorVerified || _creatorTestMode;

    private void UpdateCreatorStudioRuntime()
    {
        if (Time.unscaledTime >= _creatorConfigRefreshAt)
        {
            _creatorConfigRefreshAt = Time.unscaledTime + 2f;
            LoadCreatorConfiguration();

            if (!IsCreatorStudioAvailable)
            {
                if (_creatorFreecam || _creatorHideHud || _creatorTimeOfDayEnabled ||
                    !Mathf.Approximately(Time.timeScale, _creatorOriginalTimeScale))
                    ResetCreatorStudioRuntimeState();

                if (_tab == OverlayTab.CreatorStudio)
                    _tab = OverlayTab.MyMods;
            }
        }

        var activeScene = SceneManager.GetActiveScene();
        if (activeScene.IsValid() && activeScene.handle != _creatorSceneHandle)
        {
            ResetCreatorStudioRuntimeState();
            _creatorSceneHandle = activeScene.handle;
            _creatorPlayer = null;
            _creatorVehicle = null;
            _creatorVehicleBody = null;
            _creatorCamera = Camera.main;
            _creatorSun = null;
            _creatorSunSnapshotTaken = false;
            _creatorTimeBindings.Clear();
            _creatorTimeBindingsScanned = false;
            _creatorCheckpointSaved = false;
            _creatorAppliedTimeOfDay = float.NaN;
            _creatorNextSunScanAt = 0f;
            _creatorOriginalTimeScale = Time.timeScale;
            _creatorOriginalFixedDeltaTime = Mathf.Max(Time.fixedDeltaTime, 0.0001f);
        }

        if (!IsCreatorStudioAvailable)
            return;

        if (Input.GetKeyDown(KeyCode.F8))
            ToggleCreatorFreecam();
        if (Input.GetKeyDown(KeyCode.F9))
            ToggleCreatorHideHud();

        if (_creatorFreecam)
            UpdateCreatorFreecam();

        UpdateCreatorTimeScale();
        UpdateCreatorTimeOfDay();
    }

    private void DrawCreatorStudio(float width, float height)
    {
        EnsureStyles();
        EnsureCreatorStyles();

        if (!IsCreatorStudioAvailable)
        {
            GUILayout.Label(
                "Creator Studio недоступна. Підтверди ключ або увімкни тестовий режим у налаштуваннях HorizonLoader.",
                _mutedStyle!);
            return;
        }

        GUILayout.BeginVertical(GUILayout.Width(width - 8f));
        GUILayout.Label("Creator Studio", _titleStyle!);
        var identity = string.IsNullOrWhiteSpace(_creatorDisplayName)
            ? (_creatorTestMode ? "Тестовий режим" : "Creator")
            : _creatorDisplayName;
        GUILayout.Label(
            _creatorVerified
                ? "★ " + identity + " • " + _creatorBadgeTitle + " • інструменти зйомки активні."
                : "Тестовий режим • F8 Freecam • F9 Photo Mode.",
            _mutedStyle!);
        GUILayout.Space(8f);

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(45f));
        GUILayout.Label("FREECAM / DRONE MODE", _creatorSectionStyle!, GUILayout.ExpandWidth(true));
        var freecamEnabled = GUILayout.Toggle(_creatorFreecam, "F8", _buttonStyle, GUILayout.Width(70f));
        if (freecamEnabled != _creatorFreecam)
            ToggleCreatorFreecam();
        GUILayout.EndHorizontal();
        GUILayout.Label(
            "WASD — політ • Space — вгору • Left Ctrl — вниз • Shift — прискорення • миша — огляд.",
            _mutedStyle!);

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(70f));
        GUILayout.BeginVertical();
        GUILayout.Label("Швидкість польоту камери: " + _creatorFlightSpeed.ToString("0.0") + "x", _bodyStyle!);
        _creatorFlightSpeed = GUILayout.HorizontalSlider(_creatorFlightSpeed, 1f, 40f);
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(70f));
        GUILayout.BeginVertical();
        GUILayout.Label("Кут огляду FOV: " + _creatorFov.ToString("0") + "°", _bodyStyle!);
        var fov = GUILayout.HorizontalSlider(_creatorFov, 30f, 110f);
        if (Mathf.Abs(fov - _creatorFov) > 0.01f)
        {
            _creatorFov = fov;
            if (_creatorFreecam && _creatorCamera != null)
                _creatorCamera.fieldOfView = fov;
        }
        GUILayout.EndVertical();
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(45f));
        GUILayout.Label("HIDE HUD / PHOTO MODE", _creatorSectionStyle!, GUILayout.ExpandWidth(true));
        var hideHud = GUILayout.Toggle(_creatorHideHud, "F9", _buttonStyle, GUILayout.Width(70f));
        if (hideHud != _creatorHideHud)
            ToggleCreatorHideHud();
        GUILayout.EndHorizontal();
        GUILayout.Label(
            "Прибирає Canvas, HUD, приціл, підказки та ігрові сповіщення. Інтерфейс Horizon залишається доступним.",
            _mutedStyle!);

        GUILayout.Space(10f);
        GUILayout.Label("DIRECTOR CONTROLS", _creatorSectionStyle!);
        GUILayout.BeginHorizontal();
        DrawCreatorTimeScaleButton("1.0x (Звичайний)", 1f);
        DrawCreatorTimeScaleButton("0.5x", 0.5f);
        DrawCreatorTimeScaleButton("0.25x", 0.25f);
        GUILayout.EndHorizontal();
        GUILayout.Label(
            "Slow-Motion масштабує Time.timeScale та fixedDeltaTime; 1.0x повертає звичайну швидкість.",
            _mutedStyle!);

        GUILayout.Space(8f);
        GUILayout.Label("TIME OF DAY", _creatorSectionStyle!);
        GUILayout.BeginHorizontal();
        DrawCreatorTimeButton("Ранок", 8f);
        DrawCreatorTimeButton("День", 12f);
        DrawCreatorTimeButton("Захід сонця", 19f);
        DrawCreatorTimeButton("Ніч", 0f);
        GUILayout.EndHorizontal();

        GUILayout.Space(8f);
        GUILayout.Label("SCENE CHECKPOINT", _creatorSectionStyle!);
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Зберегти позицію", _buttonStyle, GUILayout.Height(34f)))
            SaveCreatorCheckpoint();
        if (GUILayout.Button("Повернути в точку", _accentButtonStyle, GUILayout.Height(34f)))
            RestoreCreatorCheckpoint();
        GUILayout.EndHorizontal();
        GUILayout.Label(
            _creatorCheckpointSaved
                ? "Точка збережена: позиція та поворот гравця й авто."
                : "Збережи позицію гравця та поточного автомобіля перед трюком.",
            _mutedStyle!);

        GUILayout.Space(12f);
        GUILayout.BeginHorizontal(_cardStyle!, GUILayout.MinHeight(60f));
        GUILayout.Label(
            "Стан: " + (_creatorFreecam ? "Freecam ON" : "Freecam OFF") +
            " • " + (_creatorHideHud ? "HUD hidden" : "HUD visible") +
            " • TimeScale " + Time.timeScale.ToString("0.00"),
            _bodyStyle!,
            GUILayout.ExpandWidth(true));
        GUILayout.EndHorizontal();
        GUILayout.EndVertical();
    }

    private void DrawCreatorTimeScaleButton(string title, float value)
    {
        var selected = Mathf.Abs(_creatorTargetTimeScale - value) < 0.001f;
        if (GUILayout.Button(
            selected ? title + " ✓" : title,
            selected ? _tabSelectedStyle : _buttonStyle,
            GUILayout.Height(34f)))
        {
            _creatorTargetTimeScale = value;
        }
    }

    private void DrawCreatorTimeButton(string title, float hour)
    {
        var selected = Mathf.Abs(Mathf.DeltaAngle(_creatorTimeOfDay * 15f, hour * 15f)) < 0.1f;
        if (GUILayout.Button(
            selected ? title + " ✓" : title,
            selected ? _tabSelectedStyle : _buttonStyle))
        {
            _creatorTimeOfDay = Mathf.Repeat(hour, 24f);
            _creatorTimeOfDayEnabled = true;
            EnsureCreatorTimeBindings();
        }
    }

    private void ToggleCreatorFreecam()
    {
        if (_creatorFreecam)
        {
            _creatorFreecam = false;
            RestoreCreatorPlayerControls();
            RestoreCreatorCamera();
            Cursor.visible = _creatorOriginalCursorVisible;
            Cursor.lockState = _creatorOriginalCursorLockState;
            return;
        }

        try
        {
            _creatorCamera = Camera.main ?? UnityEngine.Object.FindObjectsOfType<Camera>()
                .FirstOrDefault(camera => camera != null && camera.enabled);

            if (_creatorCamera == null)
            {
                _logger?.LogWarning("Creator Studio Freecam: active game camera was not found.");
                return;
            }

            _creatorPlayer = FindCreatorPlayer();
            _creatorOriginalCursorVisible = Cursor.visible;
            _creatorOriginalCursorLockState = Cursor.lockState;
            _creatorCameraOriginalParent = _creatorCamera.transform.parent;
            _creatorCameraOriginalLocalPosition = _creatorCamera.transform.localPosition;
            _creatorCameraOriginalLocalRotation = _creatorCamera.transform.localRotation;
            _creatorCameraOriginalPosition = _creatorCamera.transform.position;
            _creatorCameraOriginalRotation = _creatorCamera.transform.rotation;
            _creatorOriginalFov = _creatorCamera.fieldOfView;

            DisableCreatorPlayerControls();
            _creatorCamera.transform.SetParent(null, true);
            _creatorCamera.fieldOfView = Mathf.Clamp(_creatorFov, 30f, 110f);
            _creatorFreecam = true;

            if (_isOpen)
                SetOverlayVisible(false);

            Cursor.visible = false;
            Cursor.lockState = CursorLockMode.Locked;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("Creator Studio Freecam failed: " + ex.Message);
            _creatorFreecam = false;
            RestoreCreatorPlayerControls();
            RestoreCreatorCamera();
            Cursor.visible = _creatorOriginalCursorVisible;
            Cursor.lockState = _creatorOriginalCursorLockState;
        }
    }

    private void UpdateCreatorFreecam()
    {
        if (_creatorCamera == null)
        {
            _creatorCamera = Camera.main;
            if (_creatorCamera == null)
            {
                ToggleCreatorFreecam();
                return;
            }
        }

        var cameraTransform = _creatorCamera.transform;
        var movement = Vector3.zero;
        var forward = cameraTransform.forward;
        var right = cameraTransform.right;

        if (Input.GetKey(KeyCode.W)) movement += forward;
        if (Input.GetKey(KeyCode.S)) movement -= forward;
        if (Input.GetKey(KeyCode.D)) movement += right;
        if (Input.GetKey(KeyCode.A)) movement -= right;
        if (Input.GetKey(KeyCode.Space)) movement += Vector3.up;
        if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
            movement -= Vector3.up;

        var multiplier = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)
            ? 3f
            : 1f;

        if (movement.sqrMagnitude > 0.001f)
        {
            cameraTransform.position += movement.normalized *
                _creatorFlightSpeed * multiplier * Time.unscaledDeltaTime;
        }

        var mouseX = Input.GetAxis("Mouse X");
        var mouseY = Input.GetAxis("Mouse Y");
        var euler = cameraTransform.rotation.eulerAngles;
        var pitch = NormalizeCreatorAngle(euler.x);
        var yaw = euler.y + mouseX * 3f;
        pitch = Mathf.Clamp(pitch - mouseY * 3f, -89f, 89f);
        cameraTransform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        _creatorCamera.fieldOfView = Mathf.Lerp(
            _creatorCamera.fieldOfView,
            _creatorFov,
            1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f));
    }

    private static float NormalizeCreatorAngle(float angle)
    {
        while (angle > 180f) angle -= 360f;
        while (angle < -180f) angle += 360f;
        return angle;
    }

    private void DisableCreatorPlayerControls()
    {
        _creatorPlayerControlStates.Clear();
        _creatorPlayerColliderStates.Clear();
        var player = _creatorPlayer ?? FindCreatorPlayer();
        _creatorPlayer = player;
        if (player != null)
        {
            foreach (var behaviour in player.GetComponentsInChildren<Behaviour>(true))
            {
                if (behaviour == null || !behaviour.enabled)
                    continue;

                var typeName = behaviour.GetType().Name;
                if (!ContainsCreatorToken(
                    typeName,
                    "fpscontroller",
                    "playercontroller",
                    "charactercontroller",
                    "playerinput",
                    "playerinputhandler"))
                    continue;

                _creatorPlayerControlStates[behaviour] = behaviour.enabled;
                behaviour.enabled = false;
            }

            // CharacterController is a Collider, not a Behaviour. Disable it
            // separately so its collision solver cannot keep moving the player.
            foreach (var collider in player.GetComponentsInChildren<CharacterController>(true))
            {
                if (collider == null || !collider.enabled)
                    continue;
                _creatorPlayerColliderStates[collider] = collider.enabled;
                collider.enabled = false;
            }
        }

        _creatorVehicle = FindNearestCreatorVehicle(player, out _creatorVehicleBody);
        if (_creatorVehicle == null)
            return;

        foreach (var behaviour in _creatorVehicle.GetComponentsInChildren<Behaviour>(true))
        {
            if (behaviour == null || !behaviour.enabled)
                continue;

            var typeName = behaviour.GetType().Name;
            if (!ContainsCreatorToken(
                typeName,
                "carcontroller",
                "vehiclecontroller",
                "drivingcontroller",
                "vehicleinput",
                "carinput",
                "steeringcontroller",
                "drivinginput"))
                continue;

            _creatorPlayerControlStates[behaviour] = behaviour.enabled;
            behaviour.enabled = false;
        }
    }

    private void RestoreCreatorPlayerControls()
    {
        foreach (var pair in _creatorPlayerControlStates)
        {
            try
            {
                if (pair.Key != null)
                    pair.Key.enabled = pair.Value;
            }
            catch
            {
                // Continue restoring other controls if one component was destroyed.
            }
        }

        _creatorPlayerControlStates.Clear();

        foreach (var pair in _creatorPlayerColliderStates)
        {
            try
            {
                if (pair.Key != null)
                    pair.Key.enabled = pair.Value;
            }
            catch
            {
                // Continue restoring remaining colliders after a scene change.
            }
        }
        _creatorPlayerColliderStates.Clear();
    }

    private static Transform? FindCreatorPlayer()
    {
        try
        {
            foreach (var behaviour in UnityEngine.Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (behaviour == null)
                    continue;

                var typeName = behaviour.GetType().Name;
                if (string.Equals(typeName, "fpscontroller", StringComparison.OrdinalIgnoreCase) ||
                    typeName.IndexOf("fpscontroller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return behaviour.transform;
            }

            foreach (var transform in UnityEngine.Object.FindObjectsOfType<Transform>())
            {
                if (transform == null)
                    continue;

                var name = transform.name ?? string.Empty;
                if (string.Equals(name, "Player", StringComparison.OrdinalIgnoreCase) ||
                    name.IndexOf("fpscontroller", StringComparison.OrdinalIgnoreCase) >= 0)
                    return transform;
            }
        }
        catch
        {
        }

        return null;
    }

    private void RestoreCreatorCamera()
    {
        if (_creatorCamera == null)
            return;

        try
        {
            if (_creatorCameraOriginalParent != null)
            {
                _creatorCamera.transform.SetParent(_creatorCameraOriginalParent, false);
                _creatorCamera.transform.localPosition = _creatorCameraOriginalLocalPosition;
                _creatorCamera.transform.localRotation = _creatorCameraOriginalLocalRotation;
            }
            else
            {
                _creatorCamera.transform.SetParent(null, true);
                _creatorCamera.transform.position = _creatorCameraOriginalPosition;
                _creatorCamera.transform.rotation = _creatorCameraOriginalRotation;
            }

            _creatorCamera.fieldOfView = _creatorOriginalFov;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("Creator Studio camera restore: " + ex.Message);
        }

        _creatorCameraOriginalParent = null;
    }

    private void ToggleCreatorHideHud()
    {
        _creatorHideHud = !_creatorHideHud;
        ApplyCreatorHudVisibility(_creatorHideHud);
    }

    private void ApplyCreatorHudVisibility(bool hidden)
    {
        if (hidden)
        {
            _creatorHudObjectStates.Clear();
            _creatorHudBehaviourStates.Clear();

            try
            {
                foreach (var transform in UnityEngine.Object.FindObjectsOfType<Transform>())
                {
                    if (transform == null || !IsCreatorHudObject(transform))
                        continue;

                    var target = transform.gameObject;
                    if (target == null || !target.activeSelf)
                        continue;

                    if (!_creatorHudObjectStates.ContainsKey(target))
                        _creatorHudObjectStates[target] = target.activeSelf;
                    target.SetActive(false);
                }

                foreach (var behaviour in UnityEngine.Object.FindObjectsOfType<Behaviour>())
                {
                    if (behaviour == null || !behaviour.enabled)
                        continue;

                    if (!IsCreatorHudBehaviour(behaviour))
                        continue;

                    _creatorHudBehaviourStates[behaviour] = behaviour.enabled;
                    behaviour.enabled = false;
                }

                foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>())
                {
                    if (canvas == null || !canvas.enabled || !IsCreatorHudCanvas(canvas))
                        continue;

                    _creatorHudBehaviourStates[canvas] = canvas.enabled;
                    canvas.enabled = false;
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Creator Studio Photo Mode could not hide all HUD objects: " + ex.Message);
            }
        }
        else
        {
            foreach (var pair in _creatorHudObjectStates.ToArray())
            {
                try
                {
                    if (pair.Key != null)
                        pair.Key.SetActive(pair.Value);
                }
                catch
                {
                }
            }

            foreach (var pair in _creatorHudBehaviourStates.ToArray())
            {
                try
                {
                    if (pair.Key != null)
                        pair.Key.enabled = pair.Value;
                }
                catch
                {
                }
            }

            _creatorHudObjectStates.Clear();
            _creatorHudBehaviourStates.Clear();
        }
    }

    private static bool IsCreatorHudObject(Transform target)
    {
        var descriptor = string.Empty;
        for (var current = target; current != null; current = current.parent)
        {
            var name = current.name ?? string.Empty;
            if (name.IndexOf("horizon", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;

            descriptor += " " + name;
            if (descriptor.Length > 300)
                break;
        }

        return ContainsCreatorToken(
            descriptor,
            "hud",
            "crosshair",
            "reticle",
            "aiming",
            "notification",
            "toast",
            "tooltip",
            "hint",
            "interactprompt",
            "interactionprompt",
            "hitmarker");
    }

    private static bool IsCreatorHudBehaviour(Behaviour behaviour)
    {
        var typeName = behaviour.GetType().Name;
        if (typeName.IndexOf("horizon", StringComparison.OrdinalIgnoreCase) >= 0)
            return false;

        return ContainsCreatorToken(
            typeName,
            "crosshair",
            "reticle",
            "aiming",
            "notification",
            "toast",
            "tooltip",
            "hint",
            "hudcontroller",
            "interactionprompt");
    }

    private static bool IsCreatorHudCanvas(Canvas canvas)
    {
        if (canvas == null)
            return false;

        // Photo Mode hides every game Canvas, including canvases with generic names.
        // Keep any Canvas nested under Horizon's own hierarchy untouched.
        for (var current = canvas.transform; current != null; current = current.parent)
        {
            var name = current.name ?? string.Empty;
            if (name.IndexOf("horizon", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
        }

        return true;
    }

    private void UpdateCreatorTimeScale()
    {
        var target = Mathf.Clamp(_creatorTargetTimeScale, 0.25f, 1f);

        // Do not overwrite an explicit game pause.
        if (Mathf.Approximately(Time.timeScale, 0f))
            return;

        var next = Mathf.MoveTowards(
            Time.timeScale,
            target,
            Mathf.Max(0.05f, Time.unscaledDeltaTime * 2.5f));

        if (!Mathf.Approximately(Time.timeScale, next))
            Time.timeScale = next;

        var desiredFixedDelta = 0.02f * Time.timeScale;
        if (!Mathf.Approximately(Time.fixedDeltaTime, desiredFixedDelta))
            Time.fixedDeltaTime = desiredFixedDelta;
    }

    private void UpdateCreatorTimeOfDay()
    {
        if (!_creatorTimeOfDayEnabled)
            return;

        EnsureCreatorTimeBindings();

        if (float.IsNaN(_creatorAppliedTimeOfDay))
            _creatorAppliedTimeOfDay = ReadCreatorCurrentTimeOfDay();

        if (Time.unscaledTime < _creatorNextTimeApplyAt)
            return;

        _creatorNextTimeApplyAt = Time.unscaledTime + 0.08f;

        var currentAngle = _creatorAppliedTimeOfDay * 15f;
        var targetAngle = _creatorTimeOfDay * 15f;
        var nextAngle = Mathf.MoveTowardsAngle(
            currentAngle,
            targetAngle,
            90f * Mathf.Max(Time.unscaledDeltaTime, 0.01f));
        _creatorAppliedTimeOfDay = Mathf.Repeat(nextAngle / 15f, 24f);

        ApplyCreatorTimeBindings(_creatorAppliedTimeOfDay);
        ApplyCreatorSun(_creatorAppliedTimeOfDay);
    }

    private void EnsureCreatorTimeBindings()
    {
        if (_creatorTimeBindingsScanned)
            return;

        _creatorTimeBindingsScanned = true;
        _creatorTimeBindings.Clear();

        try
        {
            var candidates = UnityEngine.Object.FindObjectsOfType<MonoBehaviour>();
            foreach (var component in candidates)
            {
                if (component == null)
                    continue;

                var typeName = component.GetType().Name + " " +
                               (component.gameObject != null ? component.gameObject.name : string.Empty);

                if (!ContainsCreatorToken(typeName, "time", "day", "sun", "cycle", "weather", "lighting"))
                    continue;

                var binding = FindCreatorTimeBinding(component);
                if (binding != null)
                    _creatorTimeBindings.Add(binding);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("Creator Studio time controller scan failed: " + ex.Message);
        }
    }

    private static CreatorTimeBinding? FindCreatorTimeBinding(Component component)
    {
        const BindingFlags flags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        var memberNames = new[]
        {
            "timeOfDay", "TimeOfDay", "currentTimeOfDay", "CurrentTimeOfDay",
            "currentHour", "CurrentHour", "hour", "Hour", "dayTime", "DayTime",
            "normalizedTime", "NormalizedTime"
        };

        foreach (var memberName in memberNames)
        {
            var field = component.GetType().GetField(memberName, flags);
            if (field != null && IsCreatorNumericType(field.FieldType))
            {
                var original = field.GetValue(component);
                return new CreatorTimeBinding
                {
                    Owner = component,
                    Member = field,
                    OriginalValue = original,
                    IsNormalized = memberName.IndexOf("normalized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   IsCreatorNormalizedValue(original)
                };
            }

            var property = component.GetType().GetProperty(memberName, flags);
            if (property != null &&
                property.GetIndexParameters().Length == 0 &&
                property.GetGetMethod(true) != null &&
                property.GetSetMethod(true) != null &&
                IsCreatorNumericType(property.PropertyType))
            {
                var original = property.GetValue(component, null);
                return new CreatorTimeBinding
                {
                    Owner = component,
                    Member = property,
                    OriginalValue = original,
                    IsNormalized = memberName.IndexOf("normalized", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   IsCreatorNormalizedValue(original)
                };
            }
        }

        return null;
    }

    private float ReadCreatorCurrentTimeOfDay()
    {
        foreach (var binding in _creatorTimeBindings)
        {
            if (binding.Owner == null)
                continue;

            try
            {
                var value = binding.Member switch
                {
                    FieldInfo field => field.GetValue(binding.Owner),
                    PropertyInfo property => property.GetValue(binding.Owner, null),
                    _ => null
                };
                var numeric = Convert.ToSingle(value, System.Globalization.CultureInfo.InvariantCulture);
                var hour = binding.IsNormalized ? numeric * 24f : numeric;
                if (!float.IsNaN(hour) && !float.IsInfinity(hour))
                    return Mathf.Repeat(hour, 24f);
            }
            catch
            {
                // Try the next detected game time controller.
            }
        }

        var sun = GetCreatorSun();
        if (sun != null)
        {
            var sunHour = (sun.transform.rotation.eulerAngles.y + 90f) / 15f;
            return Mathf.Repeat(sunHour, 24f);
        }

        return _creatorTimeOfDay;
    }

    private void ApplyCreatorTimeBindings(float hour)
    {
        for (var i = _creatorTimeBindings.Count - 1; i >= 0; i--)
        {
            var binding = _creatorTimeBindings[i];
            if (binding.Owner == null)
            {
                _creatorTimeBindings.RemoveAt(i);
                continue;
            }

            try
            {
                var value = binding.IsNormalized ? hour / 24f : hour;
                SetCreatorNumericMember(binding.Owner, binding.Member, value);
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(
                    "Creator Studio could not update time controller " +
                    binding.Owner.GetType().Name + ": " + ex.Message);
                _creatorTimeBindings.RemoveAt(i);
            }
        }
    }

    private Light? GetCreatorSun()
    {
        if (_creatorSun != null)
            return _creatorSun;

        _creatorSun = RenderSettings.sun;
        if (_creatorSun != null)
            return _creatorSun;

        // The day/night interpolation runs at 12.5 Hz. The expensive scene-wide
        // fallback is retried at most once every two seconds until a sun exists.
        if (Time.unscaledTime < _creatorNextSunScanAt)
            return null;

        _creatorNextSunScanAt = Time.unscaledTime + 2f;
        _creatorSun = UnityEngine.Object.FindObjectsOfType<Light>()
            .FirstOrDefault(light => light != null && light.type == LightType.Directional);
        return _creatorSun;
    }

    private void ApplyCreatorSun(float hour)
    {
        // When the game exposes a writable clock, its own time system owns sun
        // rotation/weather. Do not fight that controller with a second rotation.
        if (_creatorTimeBindings.Any(binding => binding.Owner != null))
            return;

        _creatorSun = GetCreatorSun();
        if (_creatorSun == null)
            return;

        if (!_creatorSunSnapshotTaken)
        {
            _creatorOriginalSunRotation = _creatorSun.transform.rotation;
            _creatorOriginalSunIntensity = _creatorSun.intensity;
            _creatorOriginalSunColor = _creatorSun.color;
            _creatorSunSnapshotTaken = true;
        }

        var altitude = Mathf.Sin((hour - 6f) / 12f * Mathf.PI) * 60f;
        _creatorSun.transform.rotation = Quaternion.Euler(
            Mathf.Clamp(altitude, -20f, 70f),
            hour * 15f - 90f,
            0f);

        if (hour < 5f || hour >= 21f)
        {
            _creatorSun.intensity = Mathf.Max(0.05f, _creatorOriginalSunIntensity * 0.08f);
            _creatorSun.color = Color.Lerp(
                _creatorOriginalSunColor,
                new Color(0.35f, 0.40f, 0.60f),
                0.7f);
        }
        else if (hour < 9f || hour >= 18f)
        {
            _creatorSun.intensity = _creatorOriginalSunIntensity * 0.75f;
            _creatorSun.color = Color.Lerp(
                _creatorOriginalSunColor,
                new Color(1f, 0.75f, 0.52f),
                0.28f);
        }
        else
        {
            _creatorSun.intensity = _creatorOriginalSunIntensity;
            _creatorSun.color = _creatorOriginalSunColor;
        }
    }

    private void SaveCreatorCheckpoint()
    {
        _creatorPlayer = FindCreatorPlayer();
        _creatorVehicle = FindNearestCreatorVehicle(_creatorPlayer, out _creatorVehicleBody);

        if (_creatorPlayer == null)
        {
            _logger?.LogWarning("Creator Studio checkpoint: player transform was not found.");
            return;
        }

        _creatorCheckpointPlayerPosition = _creatorPlayer.position;
        _creatorCheckpointPlayerRotation = _creatorPlayer.rotation;

        if (_creatorVehicle != null)
        {
            _creatorCheckpointVehiclePosition = _creatorVehicle.position;
            _creatorCheckpointVehicleRotation = _creatorVehicle.rotation;
        }

        _creatorCheckpointSaved = true;
    }

    private void RestoreCreatorCheckpoint()
    {
        if (!_creatorCheckpointSaved)
            return;

        _creatorPlayer = _creatorPlayer != null ? _creatorPlayer : FindCreatorPlayer();
        if (_creatorPlayer != null)
        {
            var disabledControllers = new List<CharacterController>();
            foreach (var controller in _creatorPlayer.GetComponentsInChildren<CharacterController>(true))
            {
                if (controller == null || !controller.enabled)
                    continue;
                controller.enabled = false;
                disabledControllers.Add(controller);
            }

            try
            {
                _creatorPlayer.SetPositionAndRotation(
                    _creatorCheckpointPlayerPosition,
                    _creatorCheckpointPlayerRotation);
                ZeroCreatorRigidbodies(_creatorPlayer);
            }
            finally
            {
                foreach (var controller in disabledControllers)
                {
                    if (controller != null)
                        controller.enabled = true;
                }
            }
        }

        if (_creatorVehicle != null)
        {
            var rootBody = _creatorVehicle.GetComponent<Rigidbody>();
            if (rootBody != null)
            {
                rootBody.position = _creatorCheckpointVehiclePosition;
                rootBody.rotation = _creatorCheckpointVehicleRotation;
            }
            else
            {
                _creatorVehicle.SetPositionAndRotation(
                    _creatorCheckpointVehiclePosition,
                    _creatorCheckpointVehicleRotation);
            }

            // Zero all child rigidbodies after moving the root (wheels, doors, etc.).
            ZeroCreatorRigidbodies(_creatorVehicle);
        }

        Physics.SyncTransforms();
    }

    private static Transform? FindNearestCreatorVehicle(Transform? player, out Rigidbody? rootBody)
    {
        rootBody = null;
        if (player == null)
            return null;

        Transform? bestRoot = null;
        Rigidbody? bestBody = null;
        var bestDistance = 40f * 40f;

        try
        {
            foreach (var body in UnityEngine.Object.FindObjectsOfType<Rigidbody>())
            {
                if (body == null || body.isKinematic)
                    continue;

                var root = FindCreatorVehicleRoot(body.transform);
                // When seated, fpscontroller is often a child of the car root;
                // that vehicle must remain eligible as the current checkpoint vehicle.
                if (root == null || root == player || root.IsChildOf(player))
                    continue;

                var distance = (root.position - player.position).sqrMagnitude;
                if (distance >= bestDistance)
                    continue;

                bestDistance = distance;
                bestRoot = root;
                bestBody = root.GetComponent<Rigidbody>() ??
                           root.GetComponentInChildren<Rigidbody>() ?? body;
            }
        }
        catch
        {
        }

        rootBody = bestBody;
        return bestRoot;
    }

    private static Transform? FindCreatorVehicleRoot(Transform candidate)
    {
        for (var current = candidate; current != null; current = current.parent)
        {
            if (ContainsCreatorToken(
                current.name,
                "car",
                "vehicle",
                "truck",
                "van",
                "sedan",
                "bus",
                "tractor"))
                return current;
        }

        return null;
    }

    private static void ZeroCreatorRigidbodies(Transform root)
    {
        try
        {
            foreach (var body in root.GetComponentsInChildren<Rigidbody>(true))
            {
                if (body == null)
                    continue;

                body.velocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
        }
        catch
        {
        }
    }

    private void ResetCreatorStudioRuntimeState()
    {
        try
        {
            _creatorFreecam = false;
            RestoreCreatorPlayerControls();
            RestoreCreatorCamera();

            if (_creatorHideHud)
                ApplyCreatorHudVisibility(false);
            _creatorHideHud = false;

            Time.timeScale = _creatorOriginalTimeScale;
            Time.fixedDeltaTime = _creatorOriginalFixedDeltaTime;
            _creatorTargetTimeScale = 1f;

            if (_creatorSunSnapshotTaken && _creatorSun != null)
            {
                _creatorSun.transform.rotation = _creatorOriginalSunRotation;
                _creatorSun.intensity = _creatorOriginalSunIntensity;
                _creatorSun.color = _creatorOriginalSunColor;
            }

            foreach (var binding in _creatorTimeBindings)
            {
                try
                {
                    if (binding.Owner != null && binding.OriginalValue != null)
                        SetCreatorMember(binding.Owner, binding.Member, binding.OriginalValue);
                }
                catch
                {
                }
            }

            Cursor.visible = _creatorOriginalCursorVisible;
            Cursor.lockState = _creatorOriginalCursorLockState;
            _creatorSunSnapshotTaken = false;
            _creatorSun = null;
            _creatorNextSunScanAt = 0f;
            _creatorAppliedTimeOfDay = float.NaN;
            _creatorTimeOfDayEnabled = false;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug("Creator Studio state reset failed: " + ex.Message);
        }
    }

    private static bool ContainsCreatorToken(string value, params string[] tokens)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        foreach (var token in tokens)
        {
            if (value.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    private static bool IsCreatorNumericType(Type type) =>
        type == typeof(float) || type == typeof(double) ||
        type == typeof(int) || type == typeof(long);

    private static bool IsCreatorNormalizedValue(object? value)
    {
        try
        {
            var numeric = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
            return numeric >= 0d && numeric <= 1d;
        }
        catch
        {
            return false;
        }
    }

    private static void SetCreatorNumericMember(Component owner, MemberInfo member, float value)
    {
        var memberType = member is FieldInfo field
            ? field.FieldType
            : ((PropertyInfo)member).PropertyType;
        var converted = Convert.ChangeType(value, memberType, System.Globalization.CultureInfo.InvariantCulture);
        SetCreatorMember(owner, member, converted);
    }

    private static void SetCreatorMember(Component owner, MemberInfo member, object value)
    {
        if (member is FieldInfo field)
        {
            field.SetValue(owner, value);
        }
        else if (member is PropertyInfo property)
        {
            property.SetValue(owner, value, null);
        }
    }
}
