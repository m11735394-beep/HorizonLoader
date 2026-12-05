using System;
using System.Linq;
using System.Reflection;

namespace HorizonInGameMenu;

internal sealed class HorizonLegacyBugfixesProxy
{
    private Type? _runtimeType;
    private MethodInfo? _getSnapshot;
    private MethodInfo? _setFixEnabled;
    private MethodInfo? _recoverSteeringInput;
    private MethodInfo? _separateNearbyVehicles;
    private HorizonLegacyBugfixesStatus? _status;

    public HorizonLegacyBugfixesStatus? Status => _status;

    public void Refresh()
    {
        EnsureRuntimeMethods();
        if (_getSnapshot == null)
            return;

        try
        {
            var snapshot = _getSnapshot.Invoke(null, null);
            if (snapshot == null)
                return;

            _status = new HorizonLegacyBugfixesStatus(
                ReadBoolean(snapshot, "AntiFallThroughMapEnabled"),
                ReadBoolean(snapshot, "AntiPartExplosionEnabled"),
                ReadBoolean(snapshot, "FuelWeightCalculationEnabled"),
                ReadBoolean(snapshot, "CustomRadioErrorGuardEnabled"),
                ReadBoolean(snapshot, "SteeringInputRecoveryEnabled"),
                ReadBoolean(snapshot, "AntiCarStickEnabled"),
                ReadBoolean(snapshot, "AntiTrailerWhipEnabled"));
        }
        catch
        {
            _status = null;
        }
    }

    public void SetEnabled(string key, bool enabled)
    {
        EnsureRuntimeMethods();
        try
        {
            _setFixEnabled?.Invoke(null, new object[] { key, enabled });
            Refresh();
        }
        catch
        {
        }
    }

    public void RecoverSteeringInput()
    {
        EnsureRuntimeMethods();
        try { _recoverSteeringInput?.Invoke(null, null); }
        catch { }
    }

    public void SeparateNearbyVehicles()
    {
        EnsureRuntimeMethods();
        try { _separateNearbyVehicles?.Invoke(null, null); }
        catch { }
    }

    private void EnsureRuntimeMethods()
    {
        if (_runtimeType != null)
            return;

        _runtimeType = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly =>
            {
                try { return assembly.GetType("HorizonCore.HorizonLegacyBugfixes", false); }
                catch { return null; }
            })
            .FirstOrDefault(type => type != null);

        if (_runtimeType == null)
            return;

        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        _getSnapshot = _runtimeType.GetMethod("GetSnapshot", flags);
        _setFixEnabled = _runtimeType.GetMethod("SetFixEnabled", flags);
        _recoverSteeringInput = _runtimeType.GetMethod("RecoverSteeringInput", flags);
        _separateNearbyVehicles = _runtimeType.GetMethod("SeparateNearbyVehicles", flags);
    }

    private static bool ReadBoolean(object target, string propertyName)
    {
        try
        {
            var value = target.GetType().GetProperty(propertyName)?.GetValue(target, null);
            return value is bool result && result;
        }
        catch { return false; }
    }
}

internal sealed class HorizonLegacyBugfixesStatus
{
    public bool AntiFallThroughMapEnabled { get; }
    public bool AntiPartExplosionEnabled { get; }
    public bool FuelWeightCalculationEnabled { get; }
    public bool CustomRadioErrorGuardEnabled { get; }
    public bool SteeringInputRecoveryEnabled { get; }
    public bool AntiCarStickEnabled { get; }
    public bool AntiTrailerWhipEnabled { get; }

    public HorizonLegacyBugfixesStatus(
        bool antiFallThroughMapEnabled,
        bool antiPartExplosionEnabled,
        bool fuelWeightCalculationEnabled,
        bool customRadioErrorGuardEnabled,
        bool steeringInputRecoveryEnabled,
        bool antiCarStickEnabled,
        bool antiTrailerWhipEnabled)
    {
        AntiFallThroughMapEnabled = antiFallThroughMapEnabled;
        AntiPartExplosionEnabled = antiPartExplosionEnabled;
        FuelWeightCalculationEnabled = fuelWeightCalculationEnabled;
        CustomRadioErrorGuardEnabled = customRadioErrorGuardEnabled;
        SteeringInputRecoveryEnabled = steeringInputRecoveryEnabled;
        AntiCarStickEnabled = antiCarStickEnabled;
        AntiTrailerWhipEnabled = antiTrailerWhipEnabled;
    }
}
