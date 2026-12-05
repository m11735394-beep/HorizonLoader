using System;
using System.Linq;
using System.Reflection;

namespace HorizonInGameMenu;

/// <summary>
/// Lightweight proxy to the single HorizonRenderScaler owned by HorizonCore.Runtime.
/// HorizonInGameMenu must not instantiate a second scaler on the same Camera.
/// </summary>
internal sealed class HorizonRenderScaler
{
    public const int NativePercent = 100;
    public const int MinimumPercent = 50;
    public const int MaximumPercent = 100;

    private static readonly object Sync = new();
    private Type? _runtimeType;
    private MethodInfo? _ensureMethod;
    private MethodInfo? _setPercentMethod;
    private MethodInfo? _isPresetMethod;
    private PropertyInfo? _percentProperty;
    private PropertyInfo? _resolutionTextProperty;

    public static HorizonRenderScaler Ensure()
    {
        return new HorizonRenderScaler();
    }

    public int Percent => ReadPercent();

    public bool IsActive => Percent < NativePercent;

    public string ResolutionText => ReadResolutionText();

    public void SetPercent(int percent, bool persist = true)
    {
        EnsureRuntimeMethods();
        try
        {
            var target = InvokeEnsure();
            _setPercentMethod?.Invoke(
                target,
                new object[] { Math.Max(MinimumPercent, Math.Min(MaximumPercent, percent)), persist });
        }
        catch
        {
        }
    }

    public bool IsPreset(int percent)
    {
        EnsureRuntimeMethods();
        try
        {
            var target = InvokeEnsure();
            return _isPresetMethod != null &&
                   target != null &&
                   _isPresetMethod.Invoke(target, new object[] { percent }) is bool value &&
                   value;
        }
        catch
        {
            return false;
        }
    }

    private int ReadPercent()
    {
        EnsureRuntimeMethods();

        try
        {
            return _percentProperty?.GetValue(InvokeEnsure(), null) is int value
                ? value
                : NativePercent;
        }
        catch
        {
            return NativePercent;
        }
    }

    private string ReadResolutionText()
    {
        EnsureRuntimeMethods();

        try
        {
            return _resolutionTextProperty?.GetValue(InvokeEnsure(), null) as string
                ?? "Рендер: недоступно";
        }
        catch
        {
            return "Рендер: недоступно";
        }
    }

    private void EnsureRuntimeMethods()
    {
        if (_runtimeType != null)
            return;

        lock (Sync)
        {
            if (_runtimeType != null)
                return;

            _runtimeType = AppDomain.CurrentDomain
                .GetAssemblies()
                .Select(assembly =>
                {
                    try
                    {
                        return assembly.GetType(
                            "HorizonPerformance.HorizonRenderScaler",
                            throwOnError: false);
                    }
                    catch
                    {
                        return null;
                    }
                })
                .FirstOrDefault(type => type != null);

            if (_runtimeType == null)
                return;

            const BindingFlags staticFlags =
                BindingFlags.Public | BindingFlags.Static;

            _ensureMethod = _runtimeType.GetMethod(
                "Ensure",
                staticFlags);
            _setPercentMethod = _runtimeType.GetMethod(
                "SetPercent",
                staticFlags | BindingFlags.Instance);
            _isPresetMethod = _runtimeType.GetMethod(
                "IsPreset",
                staticFlags | BindingFlags.Instance);

            _percentProperty = _runtimeType.GetProperty(
                "Percent",
                BindingFlags.Public | BindingFlags.Instance);
            _resolutionTextProperty = _runtimeType.GetProperty(
                "ResolutionText",
                BindingFlags.Public | BindingFlags.Instance);
        }
    }

    private object? InvokeEnsure()
    {
        try
        {
            return _ensureMethod?.Invoke(null, null);
        }
        catch
        {
            return null;
        }
    }
}
