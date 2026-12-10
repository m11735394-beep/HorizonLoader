using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace HorizonCore;

/// <summary>
/// Opt-in, defensive 2023-era TLD fixes. All flags default to false.
/// </summary>
public sealed class HorizonLegacyBugfixes : MonoBehaviour
{
    private const string HostName = "HorizonLegacyBugfixes";
    private const float SceneLockSeconds = 1.25f;
    private const float ScanInterval = 2f;
    private const float PartSpeedLimit = 28f;
    private const float PartAngularLimit = 18f;
    private const float VehicleSpeedLimit = 90f;
    private const float VehicleAngularLimit = 35f;
    private const float MaxInstantVehicleDeltaV = 18f;
    private const float RundenAiRelativeSpeedLimit = 28f;

    private static HorizonLegacyBugfixes? _instance;

    private readonly Dictionary<int, Vector3> _safePositions = new Dictionary<int, Vector3>();
    private readonly Dictionary<int, Quaternion> _safeRotations = new Dictionary<int, Quaternion>();
    private readonly Dictionary<int, float> _fuelMasses = new Dictionary<int, float>();
    private readonly Dictionary<int, bool> _fuelContainerCache = new Dictionary<int, bool>();
    private readonly Dictionary<string, int> _fixFailureStreaks = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _loggedFixFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private bool _sceneScanPaused;
    private readonly Dictionary<string, CollisionWindow> _collisionWindows =
        new Dictionary<string, CollisionWindow>(StringComparer.Ordinal);
    private readonly HashSet<int> _isolatedRadioComponents = new HashSet<int>();
    private readonly List<LockedBody> _spawnLocks = new List<LockedBody>();
    private readonly List<VehicleRecord> _vehicles = new List<VehicleRecord>();
    private readonly Dictionary<int, Vector3> _previousVehicleVelocities = new Dictionary<int, Vector3>();
    private Coroutine? _stabilizationRoutine;

    private Action<string>? _log;
    private GameObject? _localPlayer;
    private float _nextScanAt;
    private float _nextFallCheckAt;
    private float _nextAutomaticInputRecoveryAt;
    private float _nextCustomRadioGuardScanAt;
    private bool _radioGuardFailureLogged;

    private bool _antiFallThroughMapEnabled = false;
    private bool _antiPartExplosionEnabled = false;
    private bool _fuelWeightCalculationEnabled = false;
    private bool _customRadioErrorGuardEnabled = false;
    private bool _steeringInputRecoveryEnabled = false;
    private bool _antiCarStickEnabled = false;
    private bool _antiTrailerWhipEnabled = false;

    private bool NeedsSceneCache =>
        _antiFallThroughMapEnabled || _antiPartExplosionEnabled ||
        _fuelWeightCalculationEnabled || _steeringInputRecoveryEnabled ||
        _antiCarStickEnabled || _antiTrailerWhipEnabled;

    public static HorizonLegacyBugfixes? Instance => _instance;

    public static HorizonLegacyBugfixes Ensure(Action<string>? log = null)
    {
        if (_instance != null)
        {
            _instance._log ??= log;
            return _instance;
        }

        var host = GameObject.Find(HostName);
        var existing = host != null ? host.GetComponent<HorizonLegacyBugfixes>() : null;
        if (existing != null)
        {
            _instance = existing;
            _instance._log ??= log;
            return existing;
        }

        host = new GameObject(HostName) { hideFlags = HideFlags.HideAndDontSave };
        UnityEngine.Object.DontDestroyOnLoad(host);
        var fixes = host.AddComponent<HorizonLegacyBugfixes>();
        fixes._log = log;
        return fixes;
    }

    public static HorizonLegacyBugfixesSnapshot GetSnapshot()
    {
        return _instance == null ? new HorizonLegacyBugfixesSnapshot() : _instance.CreateSnapshot();
    }

    public static void SetFixEnabled(string fixKey, bool enabled)
    {
        (_instance ?? Ensure()).SetFix(fixKey, enabled);
    }

    public static void RecoverSteeringInput()
    {
        _instance?.RecoverSteeringInputInternal();
    }

    public static void SeparateNearbyVehicles()
    {
        _instance?.SeparateNearbyVehiclesInternal();
    }

    private void Awake()
    {
        if (_instance != null && !ReferenceEquals(_instance, this))
        {
            UnityEngine.Object.Destroy(gameObject);
            return;
        }

        _instance = this;
        LoadSettings();
        SceneManager.sceneLoaded += OnSceneLoaded;
        Application.logMessageReceived += OnApplicationLogMessage;
        _nextScanAt = 0f;

        var scene = SceneManager.GetActiveScene();
        if (_antiFallThroughMapEnabled && scene.IsValid() && scene.isLoaded)
            RestartStabilizationAfterSceneLoad();
    }

    private void Update()
    {
        if (!NeedsSceneCache)
        {
            if (_localPlayer != null || _vehicles.Count > 0 ||
                _safePositions.Count > 0 || _fuelMasses.Count > 0)
                ClearSceneCache();
        }
        else if (!_sceneScanPaused && Time.unscaledTime >= _nextScanAt)
        {
            _nextScanAt = Time.unscaledTime + ScanInterval;
            RunFixSafely("Scene scan", RefreshSceneObjects, () => _sceneScanPaused = true);
        }

        if (_antiFallThroughMapEnabled && Time.unscaledTime >= _nextFallCheckAt)
        {
            _nextFallCheckAt = Time.unscaledTime + 0.25f;
            RunFixSafely("Anti-fall tracking", TrackSafePositions, () => _antiFallThroughMapEnabled = false);
            if (_antiFallThroughMapEnabled)
                RunFixSafely("Anti-fall recovery", RecoverFallenActors, () => _antiFallThroughMapEnabled = false);
        }

        if (_steeringInputRecoveryEnabled && Time.unscaledTime >= _nextAutomaticInputRecoveryAt)
        {
            _nextAutomaticInputRecoveryAt = Time.unscaledTime + 1.5f;
            RunFixSafely("Steering input recovery", () =>
            {
                if (HasInputLockOnLocalTargets())
                    RecoverSteeringInputInternal();
            }, () => _steeringInputRecoveryEnabled = false);
        }
    }

    private void FixedUpdate()
    {
        if (_antiPartExplosionEnabled)
            RunFixSafely("Anti-part explosion", ClampVehiclePartImpulses, () => _antiPartExplosionEnabled = false);

        if (_antiTrailerWhipEnabled)
            RunFixSafely("Anti-trailer whip", DampenTrailerWhip, () => _antiTrailerWhipEnabled = false);

        if (_antiFallThroughMapEnabled || _antiPartExplosionEnabled || _antiCarStickEnabled)
        {
            RunFixSafely(
                "Vehicle collision impulse guard",
                ClampVehicleRootImpulses,
                () => _previousVehicleVelocities.Clear());
        }
    }

    private void RunFixSafely(string name, Action action, Action pauseFix)
    {
        try
        {
            action();
            _fixFailureStreaks[name] = 0;
        }
        catch (Exception ex)
        {
            _fixFailureStreaks.TryGetValue(name, out var streak);
            streak++;
            _fixFailureStreaks[name] = streak;
            if (_loggedFixFailures.Add(name))
                _log?.Invoke("2023 bugfix '" + name + "' failed: " + ex.Message);

            if (streak > 10)
            {
                pauseFix();
                _log?.Invoke("2023 bugfix '" + name + "' was paused after more than 10 consecutive failures.");
            }
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _sceneScanPaused = false;
        _localPlayer = null;
        _vehicles.Clear();
        _safePositions.Clear();
        _safeRotations.Clear();
        _collisionWindows.Clear();
        _previousVehicleVelocities.Clear();
        _fuelMasses.Clear();
        _fuelContainerCache.Clear();
        _isolatedRadioComponents.Clear();
        RestoreSpawnLocks();
        _nextScanAt = Time.unscaledTime;

        if (_antiFallThroughMapEnabled && scene.IsValid() && scene.isLoaded)
            RestartStabilizationAfterSceneLoad();
        else if (!NeedsSceneCache)
            ClearSceneCache();
    }

    private void RestartStabilizationAfterSceneLoad()
    {
        if (_stabilizationRoutine != null)
        {
            StopCoroutine(_stabilizationRoutine);
            _stabilizationRoutine = null;
        }
        RestoreSpawnLocks();
        _stabilizationRoutine = StartCoroutine(StabilizeAfterSceneLoad());
    }

    private void RestoreSpawnLocks()
    {
        foreach (var locked in _spawnLocks)
        {
            if (locked.Body != null)
                locked.Body.constraints = locked.OriginalConstraints;
        }
        _spawnLocks.Clear();
    }

    private void ClearSceneCache()
    {
        _localPlayer = null;
        _vehicles.Clear();
        _safePositions.Clear();
        _safeRotations.Clear();
        _fuelMasses.Clear();
        _fuelContainerCache.Clear();
        _collisionWindows.Clear();
    }

    private IEnumerator StabilizeAfterSceneLoad()
    {
        yield return null;
        if (!NeedsSceneCache)
        {
            _stabilizationRoutine = null;
            yield break;
        }
        RefreshSceneObjects();
        RestoreSpawnLocks();

        foreach (var target in GetLocalRecoveryTargets())
        {
            if (target == null)
                continue;

            foreach (var body in target.GetComponentsInChildren<Rigidbody>(true))
            {
                if (body == null || body.isKinematic || body.position.y < -40f)
                    continue;

                var original = body.constraints;
                body.constraints = original | RigidbodyConstraints.FreezePositionY;
                _spawnLocks.Add(new LockedBody(body, original));
            }
        }

        yield return new WaitForSecondsRealtime(SceneLockSeconds);

        RestoreSpawnLocks();
        _stabilizationRoutine = null;

        RunFixSafely("Anti-fall tracking", TrackSafePositions, () => _antiFallThroughMapEnabled = false);
        if (_antiFallThroughMapEnabled)
            RunFixSafely("Anti-fall recovery", RecoverFallenActors, () => _antiFallThroughMapEnabled = false);
    }

    private void RefreshSceneObjects()
    {
        var behaviours = FindSceneBehaviours();
        _localPlayer = FindLikelyLocalPlayer(behaviours);
        _vehicles.Clear();

        var roots = new Dictionary<int, GameObject>();
        foreach (var behaviour in behaviours)
        {
            if (behaviour == null)
                continue;

            var root = FindVehicleRoot(behaviour.transform);
            if (root != null)
                roots[root.GetInstanceID()] = root;
        }

        var rigidbodies = FindSceneRigidbodies();
        var liveBodyIds = new HashSet<int>();
        foreach (var body in rigidbodies)
        {
            if (body != null)
                liveBodyIds.Add(body.GetInstanceID());
        }
        foreach (var staleId in _fuelContainerCache.Keys.Where(id => !liveBodyIds.Contains(id)).ToArray())
            _fuelContainerCache.Remove(staleId);
        foreach (var staleId in _fuelMasses.Keys.Where(id => !liveBodyIds.Contains(id)).ToArray())
            _fuelMasses.Remove(staleId);
        foreach (var staleKey in _collisionWindows
            .Where(pair => Time.fixedTime - Math.Max(pair.Value.StartedAt, pair.Value.LastCorrectionAt) > 10f)
            .Select(pair => pair.Key)
            .ToArray())
            _collisionWindows.Remove(staleKey);

        foreach (var body in rigidbodies)
        {
            if (body == null)
                continue;

            var root = FindVehicleRoot(body.transform);
            if (root != null)
                roots[root.GetInstanceID()] = root;
        }

        foreach (var root in roots.Values)
        {
            var record = new VehicleRecord(root);
            foreach (var body in root.GetComponentsInChildren<Rigidbody>(true))
            {
                if (body != null)
                    record.Bodies.Add(body);
            }

            foreach (var body in record.Bodies)
            {
                foreach (var joint in body.GetComponents<Joint>())
                {
                    if (joint != null)
                        record.Joints.Add(new VehicleJoint(joint, body));
                }
            }

            record.RootBody = root.GetComponent<Rigidbody>();
            if (record.RootBody == null && record.Bodies.Count > 0)
                record.RootBody = record.Bodies[0];

            if (record.RootBody == null)
                continue;

            _vehicles.Add(record);
            if (_antiCarStickEnabled)
            {
                var relay = record.RootBody.GetComponent<LegacyVehicleCollisionRelay>();
                if (relay == null)
                    relay = record.RootBody.gameObject.AddComponent<LegacyVehicleCollisionRelay>();
                relay.Bind(this);
            }
        }

        if (_fuelWeightCalculationEnabled)
            GuardFuelMasses(rigidbodies);
    }

    private void TrackSafePositions()
    {
        foreach (var target in GetLocalRecoveryTargets())
        {
            if (target == null || target.transform.position.y < -20f)
                continue;

            var body = target.GetComponent<Rigidbody>();
            var position = body != null ? body.position : target.transform.position;
            if (!Physics.Raycast(
                    position + Vector3.up * 2f,
                    Vector3.down,
                    out var hit,
                    8f,
                    Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore) ||
                hit.collider == null ||
                hit.point.y < -50f)
                continue;

            var id = target.GetInstanceID();
            _safePositions[id] = position;
            _safeRotations[id] = body != null ? body.rotation : target.transform.rotation;
        }
    }

    private void RecoverFallenActors()
    {
        foreach (var target in GetLocalRecoveryTargets())
        {
            if (target == null || target.transform.position.y >= -50f)
                continue;

            var id = target.GetInstanceID();
            if (_safePositions.TryGetValue(id, out var safePosition) &&
                _safeRotations.TryGetValue(id, out var safeRotation))
            {
                ApplySafePose(target, safePosition, safeRotation);
                _log?.Invoke("Anti-Fall Through Map restored " + target.name + " to its last safe position.");
            }
            else if (TryFindGroundPosition(target.transform.position, out safePosition))
            {
                ApplySafePose(target, safePosition, target.transform.rotation);
                _log?.Invoke("Anti-Fall Through Map recovered " + target.name + " with a ground raycast.");
            }
        }
    }

    private static void ApplySafePose(GameObject target, Vector3 position, Quaternion rotation)
    {
        var body = target.GetComponent<Rigidbody>();
        if (body != null)
        {
            body.position = position;
            body.rotation = rotation;
            body.velocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
        }
        else
        {
            target.transform.SetPositionAndRotation(position, rotation);
        }

        foreach (var childBody in target.GetComponentsInChildren<Rigidbody>(true))
        {
            if (childBody == null)
                continue;
            childBody.velocity = Vector3.zero;
            childBody.angularVelocity = Vector3.zero;
        }

        Physics.SyncTransforms();
    }

    private static bool TryFindGroundPosition(Vector3 fallenPosition, out Vector3 result)
    {
        var origin = new Vector3(fallenPosition.x, 5000f, fallenPosition.z);
        var hits = Physics.RaycastAll(
            origin,
            Vector3.down,
            10000f,
            Physics.DefaultRaycastLayers,
            QueryTriggerInteraction.Ignore);

        var highestY = float.NegativeInfinity;
        result = Vector3.zero;
        var found = false;
        foreach (var hit in hits)
        {
            if (hit.collider == null || hit.point.y < -50f || hit.point.y <= highestY)
                continue;

            highestY = hit.point.y;
            result = hit.point + Vector3.up * 1.25f;
            found = true;
        }
        return found;
    }

    private List<GameObject> GetLocalRecoveryTargets()
    {
        var result = new List<GameObject>();
        if (_localPlayer != null)
            result.Add(_localPlayer);

        var anchor = _localPlayer != null ? _localPlayer.transform : GetCameraAnchor();
        var vehicle = FindNearestVehicle(anchor, 55f);
        if (vehicle != null && !result.Contains(vehicle.Root))
            result.Add(vehicle.Root);

        return result;
    }

    private GameObject? FindLikelyLocalPlayer(MonoBehaviour[] behaviours)
    {
        var anchor = GetCameraAnchor();
        GameObject? best = null;
        var bestDistance = float.PositiveInfinity;

        foreach (var behaviour in behaviours)
        {
            if (behaviour == null)
                continue;

            var descriptor = behaviour.GetType().Name + " " + behaviour.gameObject.name;
            if (!ContainsAny(descriptor, "player", "character") &&
                behaviour.GetComponent<CharacterController>() == null)
                continue;
            if (ContainsAny(descriptor, "remote", "networkclone", "otherplayer", "npc"))
                continue;

            var distance = anchor == null
                ? 0f
                : Vector3.Distance(anchor.position, behaviour.transform.position);
            if (best == null || distance < bestDistance)
            {
                best = behaviour.gameObject;
                bestDistance = distance;
            }
        }

        return best;
    }

    private VehicleRecord? FindNearestVehicle(Transform? anchor, float maximumDistance)
    {
        VehicleRecord? best = null;
        var bestDistance = maximumDistance;
        foreach (var vehicle in _vehicles)
        {
            if (vehicle.Root == null)
                continue;

            var distance = anchor == null
                ? 0f
                : Vector3.Distance(anchor.position, vehicle.Root.transform.position);
            if (distance <= bestDistance)
            {
                best = vehicle;
                bestDistance = distance;
            }
        }
        return best;
    }

    private static Transform? GetCameraAnchor()
    {
        var main = Camera.main;
        if (main != null)
            return main.transform;

        Camera? selected = null;
        foreach (var camera in Camera.allCameras)
        {
            if (camera == null || !camera.isActiveAndEnabled ||
                camera.targetTexture != null || IsMirrorCamera(camera))
                continue;
            if (selected == null || camera.depth > selected.depth)
                selected = camera;
        }
        return selected != null ? selected.transform : null;
    }

    private static GameObject? FindVehicleRoot(Transform transform)
    {
        for (var current = transform; current != null; current = current.parent)
        {
            if (IsVehicleMarker(current.gameObject))
                return current.gameObject;
        }
        return null;
    }

    private static bool IsVehicleMarker(GameObject target)
    {
        if (target == null)
            return false;
        if (ContainsAny(target.name, "car", "vehicle", "truck"))
            return true;

        foreach (var component in target.GetComponents<MonoBehaviour>())
        {
            if (component != null &&
                ContainsAny(component.GetType().Name, "carscript", "vehiclecontroller", "carcontroller"))
                return true;
        }
        return false;
    }

    private static bool IsTrailer(GameObject target)
    {
        if (target == null)
            return false;
        if (ContainsAny(target.name, "trailer", "caravan"))
            return true;

        foreach (var component in target.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component != null &&
                ContainsAny(component.GetType().Name, "trailer", "caravan"))
                return true;
        }
        return false;
    }

    private void ClampVehicleRootImpulses()
    {
        foreach (var vehicle in _vehicles)
        {
            var body = vehicle.RootBody;
            if (body == null || body.isKinematic)
                continue;

            var id = body.GetInstanceID();
            var velocity = body.velocity;

            if (_previousVehicleVelocities.TryGetValue(id, out var previousVelocity))
            {
                var delta = velocity - previousVelocity;
                if (delta.sqrMagnitude > MaxInstantVehicleDeltaV * MaxInstantVehicleDeltaV)
                    velocity = previousVelocity + Vector3.ClampMagnitude(delta, MaxInstantVehicleDeltaV);
            }

            body.velocity = Vector3.ClampMagnitude(velocity, VehicleSpeedLimit);

            if (body.angularVelocity.sqrMagnitude > VehicleAngularLimit * VehicleAngularLimit)
                body.angularVelocity = Vector3.ClampMagnitude(body.angularVelocity, VehicleAngularLimit);

            _previousVehicleVelocities[id] = body.velocity;
        }
    }

    private static bool IsLikelyRundenAiVehicle(GameObject vehicle)
    {
        if (vehicle == null)
            return false;

        if (ContainsAny(vehicle.name, "runden", "runden_ai", "runden ai", "npc", "bot"))
            return true;

        foreach (var component in vehicle.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (component != null &&
                ContainsAny(component.GetType().Name, "runden", "rundenai", "npc", "bot", "ai"))
                return true;
        }

        return false;
    }

    private static void LimitRundenAiCollisionImpulse(Rigidbody firstBody, Rigidbody secondBody)
    {
        if (firstBody == null || secondBody == null)
            return;

        var relative = firstBody.velocity - secondBody.velocity;
        var relativeSpeed = relative.magnitude;
        if (relativeSpeed <= RundenAiRelativeSpeedLimit)
            return;

        var correction = (relativeSpeed - RundenAiRelativeSpeedLimit) * 0.5f;
        var direction = relative.normalized;

        if (!firstBody.isKinematic)
            firstBody.velocity -= direction * correction;
        if (!secondBody.isKinematic)
            secondBody.velocity += direction * correction;

        if (!firstBody.isKinematic)
            firstBody.velocity = Vector3.ClampMagnitude(firstBody.velocity, VehicleSpeedLimit);
        if (!secondBody.isKinematic)
            secondBody.velocity = Vector3.ClampMagnitude(secondBody.velocity, VehicleSpeedLimit);
    }

    private void ClampVehiclePartImpulses()
    {
        foreach (var vehicle in _vehicles)
        {
            foreach (var body in vehicle.Bodies)
            {
                if (body == null || ReferenceEquals(body, vehicle.RootBody) ||
                    !ContainsAny(
                        body.gameObject.name,
                        "wheel", "tyre", "tire", "door", "hood", "bonnet",
                        "radiator", "fender", "bumper", "panel"))
                    continue;

                if (body.velocity.sqrMagnitude > PartSpeedLimit * PartSpeedLimit)
                    body.velocity = Vector3.ClampMagnitude(body.velocity, PartSpeedLimit);
                if (body.angularVelocity.sqrMagnitude > PartAngularLimit * PartAngularLimit)
                    body.angularVelocity = Vector3.ClampMagnitude(body.angularVelocity, PartAngularLimit);
            }
        }
    }

    private void GuardFuelMasses(Rigidbody[] bodies)
    {
        foreach (var body in bodies)
        {
            if (body == null)
                continue;

            var id = body.GetInstanceID();
            if (!_fuelContainerCache.TryGetValue(id, out var isFuelContainer))
            {
                isFuelContainer = IsFuelContainer(body.gameObject);
                _fuelContainerCache[id] = isFuelContainer;
            }
            if (!isFuelContainer)
                continue;
            if (body.mass > 1.1f && body.mass < 2000f)
            {
                _fuelMasses[id] = body.mass;
            }
            else if (body.mass <= 1.01f &&
                     _fuelMasses.TryGetValue(id, out var previousMass) &&
                     previousMass > 1.1f)
            {
                body.mass = previousMass;
                _log?.Invoke("Fuel Weight Calculation Fix restored mass on " + body.name + ".");
            }
        }
    }

    private static bool IsFuelContainer(GameObject target)
    {
        var descriptor = target.name;
        for (var parent = target.transform.parent; parent != null; parent = parent.parent)
            descriptor += " " + parent.name;
        foreach (var component in target.GetComponents<MonoBehaviour>())
        {
            if (component != null)
                descriptor += " " + component.GetType().Name;
        }

        return ContainsAny(
            descriptor,
            "fuel", "canister", "jerrycan", "petrol", "gasoline",
            "diesel", "fueltank", "fuel_tank", "gascan");
    }

    private void DampenTrailerWhip()
    {
        foreach (var vehicle in _vehicles)
        {
            if (!IsTrailer(vehicle.Root))
                continue;

            // Each Joint is paired with the Rigidbody it belongs to during the
            // 2-second scene scan. Process each connection once per physics tick.
            foreach (var link in vehicle.Joints)
            {
                var joint = link.Joint;
                var body = link.TrailerBody;
                var towingBody = joint != null ? joint.connectedBody : null;
                if (body == null || towingBody == null || towingBody.velocity.sqrMagnitude < 256f)
                    continue;

                var towingSpeed = towingBody.velocity.magnitude;
                var relativeVelocity = body.velocity - towingBody.velocity;
                var lateralVelocity = Vector3.Project(relativeVelocity, towingBody.transform.right);
                var speedFactor = Mathf.Clamp01((towingSpeed - 16f) / 45f);
                body.velocity -= lateralVelocity * Mathf.Lerp(0.025f, 0.09f, speedFactor);
                if (lateralVelocity.sqrMagnitude > 144f)
                    body.velocity -= lateralVelocity * 0.08f;
            }
        }
    }

    internal void HandleVehicleCollisionFromRelay(GameObject ownObject, Collision collision)
    {
        if (!_antiCarStickEnabled || ownObject == null || collision == null ||
            collision.rigidbody == null)
            return;

        var first = FindVehicleRoot(ownObject.transform);
        var second = FindVehicleRoot(collision.rigidbody.transform);
        if (first == null || second == null || first == second)
            return;

        var firstBody = first.GetComponent<Rigidbody>();
        var secondBody = second.GetComponent<Rigidbody>();
        if (firstBody != null && secondBody != null &&
            (IsLikelyRundenAiVehicle(first) || IsLikelyRundenAiVehicle(second)))
        {
            LimitRundenAiCollisionImpulse(firstBody, secondBody);
        }

        var firstId = first.GetInstanceID();
        var secondId = second.GetInstanceID();
        var key = firstId < secondId
            ? firstId.ToString() + ":" + secondId.ToString()
            : secondId.ToString() + ":" + firstId.ToString();

        if (collision.relativeVelocity.magnitude > 3.5f)
        {
            _collisionWindows.Remove(key);
            return;
        }

        if (!_collisionWindows.TryGetValue(key, out var window))
        {
            _collisionWindows[key] = new CollisionWindow(Time.fixedTime);
            return;
        }
        if (Time.fixedTime - window.StartedAt < 0.5f ||
            Time.fixedTime - window.LastCorrectionAt < 0.8f)
            return;

        if (firstBody == null || secondBody == null)
            return;

        var direction = secondBody.worldCenterOfMass - firstBody.worldCenterOfMass;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            direction = first.transform.right;
        direction.Normalize();

        firstBody.AddForce(-direction * 1.1f, ForceMode.VelocityChange);
        secondBody.AddForce(direction * 1.1f, ForceMode.VelocityChange);
        window.LastCorrectionAt = Time.fixedTime;
        _collisionWindows[key] = window;
    }

    private void SeparateNearbyVehiclesInternal()
    {
        if (_vehicles.Count < 2)
            RefreshSceneObjects();
        if (_vehicles.Count < 2)
        {
            _log?.Invoke("Anti-Car Stick: two vehicle rigidbodies were not found.");
            return;
        }

        var anchor = _localPlayer != null ? _localPlayer.transform : GetCameraAnchor();
        var local = FindNearestVehicle(anchor, 60f) ?? _vehicles[0];
        VehicleRecord? other = null;
        var nearestDistance = float.PositiveInfinity;

        foreach (var vehicle in _vehicles)
        {
            if (vehicle.Root == null || ReferenceEquals(vehicle, local))
                continue;
            var distance = Vector3.Distance(
                local.Root.transform.position,
                vehicle.Root.transform.position);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                other = vehicle;
            }
        }

        if (other == null || other.Root == null)
        {
            _log?.Invoke("Anti-Car Stick: no second vehicle was found.");
            return;
        }

        var direction = other.Root.transform.position - local.Root.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f)
            direction = local.Root.transform.forward;
        direction.Normalize();

        var destination = other.Root.transform.position + direction * 1.5f;
        if (other.RootBody != null)
        {
            other.RootBody.position = destination;
            other.RootBody.velocity = Vector3.zero;
            other.RootBody.angularVelocity = Vector3.zero;
        }
        else
        {
            other.Root.transform.position = destination;
        }

        Physics.SyncTransforms();
        _log?.Invoke("Anti-Car Stick separated the vehicles by 1.5 m.");
    }

    private bool HasInputLockOnLocalTargets()
    {
        foreach (var target in GetLocalRecoveryTargets())
        {
            if (target == null)
                continue;
            foreach (var behaviour in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                    continue;
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var field in behaviour.GetType().GetFields(flags))
                {
                    if (field.FieldType == typeof(bool) && IsInputLockFlag(field.Name) &&
                        field.GetValue(behaviour) is bool locked && locked)
                        return true;
                }
            }
        }
        return false;
    }

    private void RecoverSteeringInputInternal()
    {
        Input.ResetInputAxes();
        var resetCount = 0;
        foreach (var target in GetLocalRecoveryTargets())
        {
            if (target == null)
                continue;

            foreach (var behaviour in target.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (behaviour == null)
                    continue;

                var type = behaviour.GetType();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                foreach (var field in type.GetFields(flags))
                {
                    if (field.IsInitOnly || field.IsStatic)
                        continue;

                    var name = field.Name.ToLowerInvariant();
                    try
                    {
                        if (field.FieldType == typeof(bool) && IsInputLockFlag(name))
                        {
                            field.SetValue(behaviour, false);
                            resetCount++;
                        }
                        else if (field.FieldType == typeof(bool) && IsInputEnableFlag(name))
                        {
                            field.SetValue(behaviour, true);
                            resetCount++;
                        }
                        else if ((field.FieldType == typeof(float) || field.FieldType == typeof(double)) &&
                                 IsInputAxisField(name))
                        {
                            field.SetValue(behaviour, field.FieldType == typeof(float) ? (object)0f : 0d);
                            resetCount++;
                        }
                    }
                    catch
                    {
                    }
                }

                foreach (var property in type.GetProperties(flags))
                {
                    if (!property.CanWrite || property.GetIndexParameters().Length != 0)
                        continue;

                    var name = property.Name.ToLowerInvariant();
                    try
                    {
                        if (property.PropertyType == typeof(bool) && IsInputLockFlag(name))
                        {
                            property.SetValue(behaviour, false, null);
                            resetCount++;
                        }
                        else if (property.PropertyType == typeof(bool) && IsInputEnableFlag(name))
                        {
                            property.SetValue(behaviour, true, null);
                            resetCount++;
                        }
                        else if ((property.PropertyType == typeof(float) || property.PropertyType == typeof(double)) &&
                                 IsInputAxisField(name))
                        {
                            property.SetValue(
                                behaviour,
                                property.PropertyType == typeof(float) ? (object)0f : 0d,
                                null);
                            resetCount++;
                        }
                    }
                    catch
                    {
                    }
                }
            }
        }

        _log?.Invoke("Steering recovery reset " + resetCount.ToString() + " compatible input members.");
    }

    private static bool IsInputLockFlag(string name)
    {
        var lowered = name.ToLowerInvariant();
        return lowered.Contains("lock") &&
               (lowered.Contains("input") || lowered.Contains("control") || lowered.Contains("steer"));
    }

    private static bool IsInputEnableFlag(string name)
    {
        var lowered = name.ToLowerInvariant();
        return (lowered.Contains("cancontrol") || lowered.Contains("allowinput") ||
                lowered.Contains("inputenabled") || lowered.Contains("controlsactive")) &&
               !lowered.Contains("disable");
    }

    private static bool IsInputAxisField(string name)
    {
        return name.Contains("steerinput") || name.Contains("steeringinput") ||
               name.Contains("throttleinput") || name.Contains("gasinput") ||
               name.Contains("brakeinput") || name == "steer" ||
               name == "throttle" || name == "gas" || name == "brake";
    }

    private void OnApplicationLogMessage(string condition, string stackTrace, LogType type)
    {
        if (!_customRadioErrorGuardEnabled ||
            (type != LogType.Error && type != LogType.Exception))
            return;

        var message = (condition ?? string.Empty) + "\n" + (stackTrace ?? string.Empty);
        if (!ContainsAny(message, "radio", "custommusic", "musicplayer", "audio decoder"))
            return;

        if (Time.unscaledTime < _nextCustomRadioGuardScanAt)
            return;
        _nextCustomRadioGuardScanAt = Time.unscaledTime + 1f;

        try
        {
            foreach (var behaviour in FindSceneBehaviours())
            {
                if (behaviour == null)
                    continue;
                var typeName = behaviour.GetType().Name;
                if (!ContainsAny(typeName, "radio", "custommusic", "musicplayer"))
                    continue;
                if (!_isolatedRadioComponents.Add(behaviour.GetInstanceID()))
                    continue;

                foreach (var source in behaviour.GetComponentsInChildren<AudioSource>(true))
                {
                    if (source == null)
                        continue;
                    source.Stop();
                    source.mute = true;
                }

                if (message.IndexOf(typeName, StringComparison.OrdinalIgnoreCase) >= 0)
                    behaviour.enabled = false;

                _log?.Invoke("Custom Radio Error Guard isolated " + typeName + " after an audio error.");
            }
        }
        catch (Exception ex)
        {
            _customRadioErrorGuardEnabled = false;
            if (!_radioGuardFailureLogged)
            {
                _radioGuardFailureLogged = true;
                _log?.Invoke("Custom Radio Error Guard disabled after an internal failure: " + ex.Message);
            }
        }
    }

    private void SetFix(string key, bool enabled)
    {
        switch (key)
        {
            case "AntiFallThroughMap":
                _antiFallThroughMapEnabled = enabled;
                if (enabled)
                    RestartStabilizationAfterSceneLoad();
                else
                {
                    if (_stabilizationRoutine != null)
                    {
                        StopCoroutine(_stabilizationRoutine);
                        _stabilizationRoutine = null;
                    }
                    RestoreSpawnLocks();
                }
                break;
            case "AntiPartExplosion":
                _antiPartExplosionEnabled = enabled;
                break;
            case "FuelWeightCalculation":
                _fuelWeightCalculationEnabled = enabled;
                break;
            case "CustomRadioErrorGuard":
                _customRadioErrorGuardEnabled = enabled;
                break;
            case "SteeringInputRecovery":
                _steeringInputRecoveryEnabled = enabled;
                break;
            case "AntiCarStick":
                _antiCarStickEnabled = enabled;
                break;
            case "AntiTrailerWhip":
                _antiTrailerWhipEnabled = enabled;
                break;
            default:
                return;
        }

        SaveSettings();
        if (NeedsSceneCache)
        {
            _sceneScanPaused = false;
            _nextScanAt = Time.unscaledTime;
            RunFixSafely("Scene scan", RefreshSceneObjects, () => _sceneScanPaused = true);
        }
        else
        {
            ClearSceneCache();
        }
        _log?.Invoke(key + (enabled ? " enabled." : " disabled."));
    }

    private HorizonLegacyBugfixesSnapshot CreateSnapshot()
    {
        return new HorizonLegacyBugfixesSnapshot
        {
            AntiFallThroughMapEnabled = _antiFallThroughMapEnabled,
            AntiPartExplosionEnabled = _antiPartExplosionEnabled,
            FuelWeightCalculationEnabled = _fuelWeightCalculationEnabled,
            CustomRadioErrorGuardEnabled = _customRadioErrorGuardEnabled,
            SteeringInputRecoveryEnabled = _steeringInputRecoveryEnabled,
            AntiCarStickEnabled = _antiCarStickEnabled,
            AntiTrailerWhipEnabled = _antiTrailerWhipEnabled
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
            _antiFallThroughMapEnabled = ReadBoolean(json, "LegacyAntiFallThroughMapEnabled");
            _antiPartExplosionEnabled = ReadBoolean(json, "LegacyAntiPartExplosionEnabled");
            _fuelWeightCalculationEnabled = ReadBoolean(json, "LegacyFuelWeightCalculationEnabled");
            _customRadioErrorGuardEnabled = ReadBoolean(json, "LegacyCustomRadioErrorGuardEnabled");
            _steeringInputRecoveryEnabled = ReadBoolean(json, "LegacySteeringInputRecoveryEnabled");
            _antiCarStickEnabled = ReadBoolean(json, "LegacyAntiCarStickEnabled");
            _antiTrailerWhipEnabled = ReadBoolean(json, "LegacyAntiTrailerWhipEnabled");
        }
        catch (Exception ex)
        {
            _log?.Invoke("Could not load legacy bugfix settings: " + ex.Message);
        }
    }

    private void SaveSettings()
    {
        try
        {
            var path = GetConfigPath();
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var json = File.Exists(path) ? File.ReadAllText(path) : "{}";
            if (string.IsNullOrWhiteSpace(json))
                json = "{}";

            json = WriteBoolean(json, "LegacyAntiFallThroughMapEnabled", _antiFallThroughMapEnabled);
            json = WriteBoolean(json, "LegacyAntiPartExplosionEnabled", _antiPartExplosionEnabled);
            json = WriteBoolean(json, "LegacyFuelWeightCalculationEnabled", _fuelWeightCalculationEnabled);
            json = WriteBoolean(json, "LegacyCustomRadioErrorGuardEnabled", _customRadioErrorGuardEnabled);
            json = WriteBoolean(json, "LegacySteeringInputRecoveryEnabled", _steeringInputRecoveryEnabled);
            json = WriteBoolean(json, "LegacyAntiCarStickEnabled", _antiCarStickEnabled);
            json = WriteBoolean(json, "LegacyAntiTrailerWhipEnabled", _antiTrailerWhipEnabled);

            if (json.LastIndexOf('}') >= 0)
                File.WriteAllText(path, json);
        }
        catch (Exception ex)
        {
            _log?.Invoke("Could not save legacy bugfix settings: " + ex.Message);
        }
    }

    private static bool ReadBoolean(string json, string key)
    {
        var pattern = "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)";
        var match = Regex.Match(json, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return match.Success &&
               string.Equals(match.Groups[1].Value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static string WriteBoolean(string json, string key, bool value)
    {
        var property = "\"" + key + "\":" + (value ? "true" : "false");
        var pattern = "\"" + Regex.Escape(key) + "\"\\s*:\\s*(true|false)";
        if (Regex.IsMatch(json, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
        {
            return Regex.Replace(
                json,
                pattern,
                "\"" + key + "\":" + (value ? "true" : "false"),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        var close = json.LastIndexOf('}');
        if (close < 0)
            return json;
        var prefix = json.Substring(0, close).TrimEnd();
        var comma = prefix.Length > 0 && prefix[prefix.Length - 1] != '{';
        return prefix + (comma ? "," : string.Empty) + property + json.Substring(close);
    }

    private static string GetConfigPath()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HorizonLoader",
            "config.json");
    }

    private static MonoBehaviour[] FindSceneBehaviours()
    {
        // Scene-only query avoids scanning prefab/assets from Resources on every refresh.
        return UnityEngine.Object.FindObjectsOfType<MonoBehaviour>();
    }

    private static Rigidbody[] FindSceneRigidbodies()
    {
        return UnityEngine.Object.FindObjectsOfType<Rigidbody>();
    }

    private static bool IsMirrorCamera(Camera camera)
    {
        var descriptor = camera.name + " " + camera.gameObject.name;
        for (var parent = camera.transform.parent; parent != null; parent = parent.parent)
            descriptor += " " + parent.name;
        return ContainsAny(descriptor, "mirror", "rearview", "rear_view", "reflection", "mirrorcam");
    }

    private static bool ContainsAny(string value, params string[] tokens)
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

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        Application.logMessageReceived -= OnApplicationLogMessage;
        if (_stabilizationRoutine != null)
        {
            StopCoroutine(_stabilizationRoutine);
            _stabilizationRoutine = null;
        }
        RestoreSpawnLocks();
        if (ReferenceEquals(_instance, this))
            _instance = null;
    }

    private sealed class VehicleRecord
    {
        public GameObject Root { get; }
        public Rigidbody? RootBody { get; set; }
        public List<Rigidbody> Bodies { get; } = new List<Rigidbody>();
        public List<VehicleJoint> Joints { get; } = new List<VehicleJoint>();
        public VehicleRecord(GameObject root) { Root = root; }
    }

    private sealed class VehicleJoint
    {
        public Joint Joint { get; }
        public Rigidbody TrailerBody { get; }

        public VehicleJoint(Joint joint, Rigidbody trailerBody)
        {
            Joint = joint;
            TrailerBody = trailerBody;
        }
    }

    private struct CollisionWindow
    {
        public float StartedAt;
        public float LastCorrectionAt;
        public CollisionWindow(float startedAt)
        {
            StartedAt = startedAt;
            LastCorrectionAt = float.NegativeInfinity;
        }
    }

    private sealed class LockedBody
    {
        public Rigidbody Body { get; }
        public RigidbodyConstraints OriginalConstraints { get; }
        public LockedBody(Rigidbody body, RigidbodyConstraints original)
        {
            Body = body;
            OriginalConstraints = original;
        }
    }
}

public sealed class HorizonLegacyBugfixesSnapshot
{
    public bool AntiFallThroughMapEnabled { get; set; }
    public bool AntiPartExplosionEnabled { get; set; }
    public bool FuelWeightCalculationEnabled { get; set; }
    public bool CustomRadioErrorGuardEnabled { get; set; }
    public bool SteeringInputRecoveryEnabled { get; set; }
    public bool AntiCarStickEnabled { get; set; }
    public bool AntiTrailerWhipEnabled { get; set; }
}

public sealed class LegacyVehicleCollisionRelay : MonoBehaviour
{
    private HorizonLegacyBugfixes? _owner;
    public void Bind(HorizonLegacyBugfixes owner) { _owner = owner; }
    private void OnCollisionStay(Collision collision)
    {
        _owner?.HandleVehicleCollisionFromRelay(gameObject, collision);
    }
    private void OnDestroy() { _owner = null; }
}
