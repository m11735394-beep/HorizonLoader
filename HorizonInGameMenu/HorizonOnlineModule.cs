using System;
using System.Linq;
using System.Reflection;

namespace HorizonInGameMenu;

internal sealed class HorizonOnlineModule
{
    private Type? _runtimeType;
    private MethodInfo? _getSnapshot;
    private MethodInfo? _setSettings;
    private object? _snapshot;

    public HorizonOnlineModule()
    {
        RefreshRuntimeType();
    }

    public HorizonOnlineStatus? Status
    {
        get
        {
            Refresh();
            return _snapshot is null ? null : ReadStatus(_snapshot);
        }
    }

    public void Refresh()
    {
        if (_runtimeType is null || _getSnapshot is null)
            RefreshRuntimeType();

        if (_getSnapshot is null)
            return;

        try
        {
            _snapshot = _getSnapshot.Invoke(null, null);
        }
        catch
        {
            _snapshot = null;
        }
    }

    public void SetSettings(bool enabled, string smoothingMode)
    {
        if (_runtimeType is null || _setSettings is null)
            RefreshRuntimeType();

        if (_setSettings is null)
            return;

        try
        {
            _setSettings.Invoke(null, new object[] { enabled, smoothingMode });
            Refresh();
        }
        catch
        {
        }
    }

    private void RefreshRuntimeType()
    {
        _runtimeType = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(GetLoadableTypes)
            .FirstOrDefault(type =>
                string.Equals(type.FullName, "HorizonCore.HorizonOnlineModule", StringComparison.Ordinal));

        if (_runtimeType is null)
        {
            _getSnapshot = null;
            _setSettings = null;
            return;
        }

        _getSnapshot = _runtimeType.GetMethod(
            "GetSnapshot",
            BindingFlags.Public | BindingFlags.Static);

        _setSettings = _runtimeType.GetMethod(
            "SetSettings",
            BindingFlags.Public | BindingFlags.Static);
    }

    private static HorizonOnlineStatus ReadStatus(object snapshot)
    {
        return new HorizonOnlineStatus(
            Read<bool>(snapshot, "Enabled"),
            Read<string>(snapshot, "SmoothingMode") ?? "Medium",
            Read<bool>(snapshot, "IsMultiplayerSession"),
            Read<int>(snapshot, "PlayerCount"),
            Read<int>(snapshot, "RemoteVehicleCount"),
            Read<int>(snapshot, "ProtectedRigidbodyCount"),
            Read<string>(snapshot, "ProtectionStatus") ?? "Захист: очікування");
    }

    private static T Read<T>(object target, string propertyName)
    {
        try
        {
            var value = target.GetType().GetProperty(propertyName)?.GetValue(target, null);
            if (value is T typed)
                return typed;
            if (value is null)
                return default!;
            return (T)Convert.ChangeType(value, typeof(T));
        }
        catch
        {
            return default!;
        }
    }

    private static System.Collections.Generic.IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(type => type != null).Cast<Type>();
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }
}

internal sealed class HorizonOnlineStatus
{
    public bool Enabled { get; }
    public string SmoothingMode { get; }
    public bool IsMultiplayerSession { get; }
    public int PlayerCount { get; }
    public int RemoteVehicleCount { get; }
    public int ProtectedRigidbodyCount { get; }
    public string ProtectionStatus { get; }

    public HorizonOnlineStatus(
        bool enabled,
        string smoothingMode,
        bool isMultiplayerSession,
        int playerCount,
        int remoteVehicleCount,
        int protectedRigidbodyCount,
        string protectionStatus)
    {
        Enabled = enabled;
        SmoothingMode = smoothingMode;
        IsMultiplayerSession = isMultiplayerSession;
        PlayerCount = playerCount;
        RemoteVehicleCount = remoteVehicleCount;
        ProtectedRigidbodyCount = protectedRigidbodyCount;
        ProtectionStatus = protectionStatus;
    }
}
