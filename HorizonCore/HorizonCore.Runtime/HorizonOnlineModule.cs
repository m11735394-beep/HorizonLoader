using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorizonCore;

public enum HorizonOnlineSmoothingMode
{
    Disabled,
    Soft,
    Medium,
    Aggressive
}

public sealed class HorizonOnlineSnapshot
{
    public bool Enabled { get; set; }
    public string SmoothingMode { get; set; } = "Medium";
    public bool IsMultiplayerSession { get; set; }
    public int PlayerCount { get; set; }
    public int RemoteVehicleCount { get; set; }
    public int ProtectedRigidbodyCount { get; set; }
    public string ProtectionStatus { get; set; } = "Захист: очікування";
}

[DefaultExecutionOrder(32000)]
public sealed class HorizonOnlineModule : MonoBehaviour
{
    private const string HostName = "HorizonOnlineModule";
    private const float ScanInterval = 1.75f;
    private const float TeleportDistance = 18f;
    private const float MicroJitterDistance = 0.025f;
    private const float MaxRootSpeed = 120f;
    private const float MaxAttachmentSpeed = 80f;
    private const float MaxAngularSpeed = 35f;
    private const float VelocityImpulseDelta = 48f;
    private const float AttachmentCorrectionDistance = 0.80f;

    private readonly Dictionary<int, RemoteVehicleState> _remoteVehicles =
        new Dictionary<int, RemoteVehicleState>();
    private Action<string>? _log;
    private float _nextScanAt;
    private int _remotePlayerCount;
    private int _networkMarkerCount;
    private bool _multiplayerDetected;

    public static HorizonOnlineModule? Instance { get; private set; }

    public bool Enabled { get; private set; } = true;

    public HorizonOnlineSmoothingMode SmoothingMode { get; private set; } =
        HorizonOnlineSmoothingMode.Medium;

    public static HorizonOnlineModule Ensure(Action<string>? log = null)
    {
        if (Instance != null)
        {
            Instance._log ??= log;
            return Instance;
        }

        var existing = GameObject.Find(HostName);
        if (existing != null)
        {
            var existingModule = existing.GetComponent<HorizonOnlineModule>();
            if (existingModule != null)
            {
                Instance = existingModule;
                Instance._log ??= log;
                return existingModule;
            }
        }

        var host = new GameObject(HostName)
        {
            hideFlags = HideFlags.HideAndDontSave
        };
        UnityEngine.Object.DontDestroyOnLoad(host);

        var module = host.AddComponent<HorizonOnlineModule>();
        module._log = log;
        return module;
    }

    public static HorizonOnlineSnapshot GetSnapshot()
    {
        return Instance?.BuildSnapshot() ?? new HorizonOnlineSnapshot();
    }

    public static void SetSettings(bool enabled, string smoothingMode)
    {
        var module = Instance ?? Ensure();
        module.Enabled = enabled;
        module.SmoothingMode = ParseSmoothingMode(smoothingMode);
        module.SaveSettings();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            UnityEngine.Object.Destroy(gameObject);
            return;
        }

        Instance = this;
        LoadSettings();
        SceneManager.sceneLoaded += OnSceneLoaded;
        _nextScanAt = 0f;
    }

    private void Update()
    {
        if (Time.unscaledTime >= _nextScanAt)
        {
            _nextScanAt = Time.unscaledTime + ScanInterval;
            RefreshNetworkObjects();
        }
    }

    private void LateUpdate()
    {
        if (!Enabled || SmoothingMode == HorizonOnlineSmoothingMode.Disabled || !_multiplayerDetected)
            return;

        var deltaTime = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
        var response = GetResponseStrength();

        foreach (var state in _remoteVehicles.Values.ToArray())
        {
            if (!IsLive(state.Transform))
                continue;

            var targetPosition = state.Transform.position;
            var targetRotation = state.Transform.rotation;

            if (!state.HasRenderPose)
            {
                state.RenderPosition = targetPosition;
                state.RenderRotation = targetRotation;
                state.HasRenderPose = true;
                continue;
            }

            var distance = Vector3.Distance(state.RenderPosition, targetPosition);
            if (distance > TeleportDistance)
            {
                state.RenderPosition = targetPosition;
                state.RenderRotation = targetRotation;
                ApplyPose(state);
                continue;
            }

            if (distance <= MicroJitterDistance)
            {
                ApplyPose(state);
                continue;
            }

            var speed = distance / deltaTime;
            var speedFactor = 1f + Mathf.Clamp(speed / 30f, 0f, 1.5f) * 0.45f;
            var distanceFactor = 1f + Mathf.Clamp(distance / 6f, 0f, 1f) * 0.35f;
            var blend = 1f - Mathf.Exp(-response * speedFactor * distanceFactor * deltaTime);

            state.RenderPosition = Vector3.Lerp(state.RenderPosition, targetPosition, blend);
            state.RenderRotation = Quaternion.Slerp(state.RenderRotation, targetRotation, blend);
            ApplyPose(state);
        }
    }

    private void FixedUpdate()
    {
        if (!Enabled || SmoothingMode == HorizonOnlineSmoothingMode.Disabled || !_multiplayerDetected)
            return;

        var deltaTime = Mathf.Max(Time.fixedDeltaTime, 0.0001f);

        foreach (var state in _remoteVehicles.Values.ToArray())
        {
            if (!IsLive(state.Transform))
                continue;

            foreach (var rigidbody in state.Rigidbodies)
            {
                if (rigidbody == null)
                    continue;

                var isRoot = ReferenceEquals(rigidbody, state.RootRigidbody);
                var maxSpeed = isRoot ? MaxRootSpeed : MaxAttachmentSpeed;
                var velocity = rigidbody.velocity;
                var magnitude = velocity.magnitude;

                if (state.LastVelocity.TryGetValue(rigidbody.GetInstanceID(), out var previous))
                {
                    var deltaSpeed = (velocity - previous).magnitude / deltaTime;
                    if (deltaSpeed > VelocityImpulseDelta)
                    {
                        var maxAllowed = previous.magnitude + 18f;
                        if (velocity.magnitude > maxAllowed && maxAllowed > 0.1f)
                            velocity = velocity.normalized * maxAllowed;
                    }
                }

                if (magnitude > maxSpeed)
                    velocity = velocity.normalized * maxSpeed;

                if (velocity != rigidbody.velocity)
                    rigidbody.velocity = velocity;

                var angular = rigidbody.angularVelocity;
                if (angular.magnitude > MaxAngularSpeed)
                    rigidbody.angularVelocity = angular.normalized * MaxAngularSpeed;

                state.LastVelocity[rigidbody.GetInstanceID()] = rigidbody.velocity;
            }

            foreach (var attachment in state.Attachments)
            {
                if (attachment.Transform == null ||
                    !attachment.Transform.gameObject.activeInHierarchy ||
                    attachment.Transform == state.Transform)
                    continue;

                if (attachment.Rigidbody != null && !attachment.Rigidbody.isKinematic)
                    continue;

                var localDistance = Vector3.Distance(
                    attachment.Transform.localPosition,
                    attachment.BaselineLocalPosition);

                if (localDistance > AttachmentCorrectionDistance)
                {
                    attachment.Transform.localPosition = Vector3.Lerp(
                        attachment.Transform.localPosition,
                        attachment.BaselineLocalPosition,
                        0.22f);
                    attachment.Transform.localRotation = Quaternion.Slerp(
                        attachment.Transform.localRotation,
                        attachment.BaselineLocalRotation,
                        0.22f);
                }
            }
        }
    }

    private void RefreshNetworkObjects()
    {
        var activeScene = SceneManager.GetActiveScene();
        if (!activeScene.IsValid() || !activeScene.isLoaded)
        {
            _remoteVehicles.Clear();
            _remotePlayerCount = 0;
            _multiplayerDetected = false;
            return;
        }

        var nextVehicles = new Dictionary<int, RemoteVehicleState>();
        var remotePlayers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _networkMarkerCount = 0;

        var behaviours = Resources.FindObjectsOfTypeAll<MonoBehaviour>();
        foreach (var behaviour in behaviours)
        {
            if (behaviour == null ||
                !behaviour.gameObject.scene.IsValid() ||
                behaviour.gameObject.scene.handle != activeScene.handle ||
                !behaviour.gameObject.activeInHierarchy)
                continue;

            var typeName = behaviour.GetType().Name;
            if (ContainsNetworkToken(typeName))
                _networkMarkerCount++;

            if (IsLikelyVehicle(behaviour) &&
                HasNetworkEvidence(behaviour) &&
                IsRemoteNetworkObject(behaviour))
            {
                var id = behaviour.gameObject.GetInstanceID();
                if (!_remoteVehicles.TryGetValue(id, out var state))
                    state = new RemoteVehicleState(behaviour.gameObject);

                state.UpdateComponents();
                nextVehicles[id] = state;
            }

            if (IsLikelyPlayer(behaviour) &&
                HasNetworkEvidence(behaviour) &&
                IsRemoteNetworkObject(behaviour))
            {
                remotePlayers.Add(GetOwnerKey(behaviour) ?? "player:" + behaviour.gameObject.GetInstanceID());
            }
        }

        _remoteVehicles.Clear();
        foreach (var pair in nextVehicles)
            _remoteVehicles[pair.Key] = pair.Value;

        _remotePlayerCount = remotePlayers.Count;
        if (_remotePlayerCount == 0 && _remoteVehicles.Count > 0)
            _remotePlayerCount = _remoteVehicles.Count;

        _multiplayerDetected = _remoteVehicles.Count > 0 || _remotePlayerCount > 0;
    }

    private static bool IsLikelyVehicle(MonoBehaviour behaviour)
    {
        var typeName = behaviour.GetType().Name;
        if (typeName.IndexOf("carscript", StringComparison.OrdinalIgnoreCase) >= 0)
            return true;

        var objectName = behaviour.gameObject.name;
        if (objectName.IndexOf("vehicle", StringComparison.OrdinalIgnoreCase) >= 0 ||
            objectName.IndexOf("car", StringComparison.OrdinalIgnoreCase) >= 0)
            return behaviour.GetComponent<Rigidbody>() != null;

        return false;
    }

    private static bool IsLikelyPlayer(MonoBehaviour behaviour)
    {
        var text = behaviour.GetType().Name + " " + behaviour.gameObject.name;
        return text.IndexOf("player", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("character", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("avatar", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool HasNetworkEvidence(MonoBehaviour behaviour)
    {
        if (ContainsNetworkToken(behaviour.GetType().Name) || HasOwnershipMember(behaviour))
            return true;

        var components = behaviour.gameObject.GetComponents<Component>();
        foreach (var component in components)
        {
            if (component == null)
                continue;

            var typeName = component.GetType().Name;
            if (ContainsNetworkToken(typeName) || HasOwnershipMember(component))
                return true;
        }

        return false;
    }

    private static bool HasOwnershipMember(object target)
    {
        var names = new[]
        {
            "isLocalPlayer", "IsLocalPlayer", "isLocal", "IsLocal",
            "isMine", "IsMine", "hasAuthority", "HasAuthority",
            "isOwner", "IsOwner", "isOwned", "IsOwned"
        };

        foreach (var name in names)
        {
            if (TryReadMember(target, name, out _))
                return true;
        }

        return false;
    }

    private static bool IsRemoteNetworkObject(MonoBehaviour behaviour)
    {
        if (TryFindLocalFlag(behaviour, out var isLocal))
            return !isLocal;

        var text = behaviour.GetType().Name + " " + behaviour.gameObject.name;
        return text.IndexOf("remote", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("otherplayer", StringComparison.OrdinalIgnoreCase) >= 0 ||
               text.IndexOf("networkclone", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static bool TryFindLocalFlag(MonoBehaviour behaviour, out bool isLocal)
    {
        var objects = new List<object> { behaviour };
        foreach (var component in behaviour.gameObject.GetComponents<Component>())
            if (component != null && !ReferenceEquals(component, behaviour))
                objects.Add(component);

        foreach (var target in objects)
        {
            foreach (var name in new[]
            {
                "isLocalPlayer", "IsLocalPlayer", "isLocal", "IsLocal",
                "isMine", "IsMine", "hasAuthority", "HasAuthority",
                "isOwner", "IsOwner", "isOwned", "IsOwned"
            })
            {
                if (TryReadBoolMember(target, name, out isLocal))
                    return true;
            }

            foreach (var nestedName in new[] { "photonView", "PhotonView", "networkIdentity", "NetworkIdentity", "netIdentity", "NetIdentity" })
            {
                if (!TryReadMember(target, nestedName, out var nested) || nested == null)
                    continue;

                foreach (var name in new[] { "isMine", "IsMine", "hasAuthority", "HasAuthority", "isLocalPlayer", "IsLocalPlayer" })
                {
                    if (TryReadBoolMember(nested, name, out isLocal))
                        return true;
                }
            }
        }

        isLocal = false;
        return false;
    }

    private static string? GetOwnerKey(MonoBehaviour behaviour)
    {
        foreach (var target in new object[] { behaviour }.Concat(behaviour.gameObject.GetComponents<Component>().Where(component => component != null)!))
        {
            foreach (var name in new[] { "ownerId", "OwnerId", "netId", "NetId", "connectionId", "ConnectionId", "viewID", "ViewID", "actorNumber", "ActorNumber" })
            {
                if (TryReadMember(target, name, out var value) && value != null)
                    return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    private static bool ContainsNetworkToken(string name)
    {
        var normalized = name.ToLowerInvariant();
        return normalized.Contains("network") ||
               normalized.Contains("netidentity") ||
               normalized.Contains("netobject") ||
               normalized.Contains("networkidentity") ||
               normalized.Contains("networkbehaviour") ||
               normalized.Contains("photonview") ||
               normalized.Contains("mirror");
    }

    private void ApplyPose(RemoteVehicleState state)
    {
        var rigidbody = state.RootRigidbody;
        if (rigidbody != null && rigidbody.isKinematic)
        {
            rigidbody.position = state.RenderPosition;
            rigidbody.rotation = state.RenderRotation;
        }
        else
        {
            state.Transform.position = state.RenderPosition;
            state.Transform.rotation = state.RenderRotation;
        }
    }

    private float GetResponseStrength()
    {
        return SmoothingMode switch
        {
            HorizonOnlineSmoothingMode.Soft => 3.5f,
            HorizonOnlineSmoothingMode.Aggressive => 11f,
            _ => 7f
        };
    }

    private HorizonOnlineSnapshot BuildSnapshot()
    {
        return new HorizonOnlineSnapshot
        {
            Enabled = Enabled,
            SmoothingMode = SmoothingMode.ToString(),
            IsMultiplayerSession = _multiplayerDetected,
            PlayerCount = _multiplayerDetected
                ? Mathf.Max(1, _remotePlayerCount + 1)
                : 0,
            RemoteVehicleCount = _remoteVehicles.Count,
            ProtectedRigidbodyCount = _remoteVehicles.Values.Sum(state => state.Rigidbodies.Count),
            ProtectionStatus = !Enabled || SmoothingMode == HorizonOnlineSmoothingMode.Disabled
                ? "Захист: вимкнено"
                : _multiplayerDetected
                    ? "Захист: активний (Anti-Jitter + Anti-Explode + Attachment Guard)"
                    : "Захист: очікування мультиплеєра"
        };
    }

    private void LoadSettings()
    {
        try
        {
            var path = GetConfigPath();
            if (!File.Exists(path))
                return;

            var json = File.ReadAllText(path);
            if (TryReadJsonBoolean(json, "HorizonOnlineEnabled", out var enabled))
                Enabled = enabled;

            if (TryReadJsonString(json, "HorizonOnlineSmoothing", out var smoothing))
                SmoothingMode = ParseSmoothingMode(smoothing);
        }
        catch (Exception ex)
        {
            _log?.Invoke("settings load skipped: " + ex.Message);
        }
    }

    private void SaveSettings()
    {
        try
        {
            var path = GetConfigPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var json = File.Exists(path) ? File.ReadAllText(path) : "{}";
            json = SetJsonBooleanProperty(json, "HorizonOnlineEnabled", Enabled);
            json = SetJsonStringProperty(json, "HorizonOnlineSmoothing", SmoothingMode.ToString());
            File.WriteAllText(path, json, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            _log?.Invoke("settings save skipped: " + ex.Message);
        }
    }

    private static bool TryReadJsonBoolean(string json, string name, out bool value)
    {
        value = false;
        var token = "\"" + name + "\"";
        var keyIndex = json.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (keyIndex < 0)
            return false;

        var colonIndex = json.IndexOf(':', keyIndex + token.Length);
        if (colonIndex < 0)
            return false;

        var valueStart = colonIndex + 1;
        while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
            valueStart++;

        if (valueStart + 4 <= json.Length &&
            string.Equals(json.Substring(valueStart, 4), "true", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (valueStart + 5 <= json.Length &&
            string.Equals(json.Substring(valueStart, 5), "false", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        return false;
    }

    private static bool TryReadJsonString(string json, string name, out string value)
    {
        value = string.Empty;
        var token = "\"" + name + "\"";
        var keyIndex = json.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (keyIndex < 0)
            return false;

        var colonIndex = json.IndexOf(':', keyIndex + token.Length);
        if (colonIndex < 0)
            return false;

        var valueStart = colonIndex + 1;
        while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
            valueStart++;

        if (valueStart >= json.Length || json[valueStart] != '"')
            return false;

        valueStart++;
        var builder = new StringBuilder();
        var escaped = false;

        for (var i = valueStart; i < json.Length; i++)
        {
            var ch = json[i];
            if (escaped)
            {
                builder.Append(ch switch
                {
                    '"' => '"',
                    '\\' => '\\',
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => ch
                });
                escaped = false;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                continue;
            }

            if (ch == '"')
            {
                value = builder.ToString();
                return true;
            }

            builder.Append(ch);
        }

        return false;
    }

    private static string SetJsonBooleanProperty(string json, string name, bool value)
    {
        var token = "\"" + name + "\"";
        var keyIndex = json.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (keyIndex < 0)
            return InsertJsonProperty(json, token + ":" + (value ? "true" : "false"));

        var colonIndex = json.IndexOf(':', keyIndex + token.Length);
        if (colonIndex < 0)
            return json;

        var valueStart = colonIndex + 1;
        while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
            valueStart++;

        var valueEnd = valueStart;
        while (valueEnd < json.Length &&
               (char.IsLetter(json[valueEnd]) || char.IsWhiteSpace(json[valueEnd])))
            valueEnd++;

        return json.Substring(0, valueStart) +
            (value ? "true" : "false") +
            json.Substring(valueEnd);
    }

    private static string SetJsonStringProperty(string json, string name, string value)
    {
        var token = "\"" + name + "\"";
        var keyIndex = json.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        var escapedValue = (value ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"");

        if (keyIndex < 0)
            return InsertJsonProperty(
                json,
                token + ":\"" + escapedValue + "\"");

        var colonIndex = json.IndexOf(':', keyIndex + token.Length);
        if (colonIndex < 0)
            return json;

        var valueStart = colonIndex + 1;
        while (valueStart < json.Length && char.IsWhiteSpace(json[valueStart]))
            valueStart++;

        if (valueStart >= json.Length || json[valueStart] != '"')
            return json;

        valueStart++;
        var valueEnd = valueStart;
        var escaped = false;

        while (valueEnd < json.Length)
        {
            var ch = json[valueEnd];
            if (escaped)
            {
                escaped = false;
                valueEnd++;
                continue;
            }

            if (ch == '\\')
            {
                escaped = true;
                valueEnd++;
                continue;
            }

            if (ch == '"')
                break;

            valueEnd++;
        }

        if (valueEnd >= json.Length)
            return json;

        return json.Substring(0, valueStart) +
            escapedValue +
            json.Substring(valueEnd);
    }

    private static string InsertJsonProperty(string json, string property)
    {
        var closingBrace = json.LastIndexOf('}');
        if (closingBrace < 0)
            return "{" + property + "}";

        var before = json.Substring(0, closingBrace);
        var openingBrace = before.IndexOf('{');
        var hasProperties = openingBrace >= 0 &&
            before.Substring(openingBrace + 1).Trim().Length > 0;

        return before + (hasProperties ? "," : string.Empty) + property +
            json.Substring(closingBrace);
    }

    private static HorizonOnlineSmoothingMode ParseSmoothingMode(string? value)
    {
        return value?.Trim() switch
        {
            "Disabled" => HorizonOnlineSmoothingMode.Disabled,
            "Soft" => HorizonOnlineSmoothingMode.Soft,
            "Aggressive" => HorizonOnlineSmoothingMode.Aggressive,
            _ => HorizonOnlineSmoothingMode.Medium
        };
    }

    private static bool TryReadMember(object target, string name, out object? value)
    {
        try
        {
            var type = target.GetType();
            var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var property = type.GetProperty(name, flags);
            if (property != null && property.GetIndexParameters().Length == 0)
            {
                value = property.GetValue(target, null);
                return true;
            }

            var field = type.GetField(name, flags);
            if (field != null)
            {
                value = field.GetValue(target);
                return true;
            }

            value = null;
            return false;
        }
        catch
        {
            value = null;
            return false;
        }
    }

    private static bool TryReadBoolMember(object target, string name, out bool value)
    {
        if (!TryReadMember(target, name, out var raw) || raw == null)
        {
            value = false;
            return false;
        }

        if (raw is bool boolean)
        {
            value = boolean;
            return true;
        }

        if (bool.TryParse(Convert.ToString(raw, System.Globalization.CultureInfo.InvariantCulture), out value))
            return true;

        return false;
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _remoteVehicles.Clear();
        _remotePlayerCount = 0;
        _multiplayerDetected = false;
        _nextScanAt = 0f;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (ReferenceEquals(Instance, this))
            Instance = null;

        _remoteVehicles.Clear();
    }

    private static bool IsLive(Component? component)
    {
        return component != null && component.gameObject != null && component.gameObject.activeInHierarchy;
    }

    private static string GetConfigPath()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "HorizonLoader", "config.json");
    }

    private sealed class RemoteVehicleState
    {
        public readonly GameObject GameObject;
        public readonly Transform Transform;
        public readonly List<Rigidbody> Rigidbodies = new List<Rigidbody>();
        public readonly List<AttachmentPose> Attachments = new List<AttachmentPose>();
        public readonly Dictionary<int, Vector3> LastVelocity = new Dictionary<int, Vector3>();

        public Rigidbody? RootRigidbody { get; private set; }
        public Vector3 RenderPosition;
        public Quaternion RenderRotation;
        public bool HasRenderPose;

        public RemoteVehicleState(GameObject gameObject)
        {
            GameObject = gameObject;
            Transform = gameObject.transform;
            UpdateComponents();
        }

        public void UpdateComponents()
        {
            RootRigidbody = GameObject.GetComponent<Rigidbody>();

            Rigidbodies.Clear();
            foreach (var rigidbody in GameObject.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rigidbody != null)
                    Rigidbodies.Add(rigidbody);
            }

            Attachments.Clear();
            var transforms = GameObject.GetComponentsInChildren<Transform>(true);
            foreach (var transform in transforms)
            {
                if (transform == Transform || Attachments.Count >= 96)
                    continue;

                if (transform.GetComponent<Animator>() != null)
                    continue;

                Attachments.Add(new AttachmentPose(
                    transform,
                    transform.GetComponent<Rigidbody>(),
                    transform.localPosition,
                    transform.localRotation));
            }
        }
    }

    private sealed class AttachmentPose
    {
        public Transform Transform { get; }
        public Rigidbody? Rigidbody { get; }
        public Vector3 BaselineLocalPosition { get; }
        public Quaternion BaselineLocalRotation { get; }

        public AttachmentPose(
            Transform transform,
            Rigidbody? rigidbody,
            Vector3 baselineLocalPosition,
            Quaternion baselineLocalRotation)
        {
            Transform = transform;
            Rigidbody = rigidbody;
            BaselineLocalPosition = baselineLocalPosition;
            BaselineLocalRotation = baselineLocalRotation;
        }
    }
}
