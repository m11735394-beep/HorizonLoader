using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace HorizonCompatibility;

/// <summary>
/// Waits for the original Assembly-CSharp itemdatabase to be fully populated
/// before running classic TLDLoader.Mod database lifecycle hooks.
/// </summary>
internal static class LegacyTldDatabaseBridge
{
    public static bool IsDatabaseReady(out string reason)
    {
        reason = "Assembly-CSharp is not loaded.";
        var gameAssembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(assembly =>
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
        if (gameAssembly is null)
            return false;

        var databaseType = gameAssembly.GetType("itemdatabase", false);
        if (databaseType is null)
        {
            reason = "Assembly-CSharp.itemdatabase type is not available.";
            return false;
        }

        object? database;
        try
        {
            database = ReadMember(databaseType, null, "d");
        }
        catch (Exception ex)
        {
            reason = "itemdatabase.d is not ready: " + ex.Message;
            return false;
        }

        if (!IsUnityObjectAlive(database))
        {
            reason = "itemdatabase.d is null.";
            return false;
        }

        GameObject[]? items;
        GameObject? template;
        try
        {
            items = ReadMember(databaseType, database, "items") as GameObject[];
            template = ReadMember(databaseType, database, "graklap") as GameObject;
        }
        catch (Exception ex)
        {
            reason = "itemdatabase members could not be read: " + ex.Message;
            return false;
        }

        if (items is null || items.Length == 0)
        {
            reason = "itemdatabase.d.items is not populated yet.";
            return false;
        }

        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] == null)
            {
                reason = "itemdatabase.d.items still contains an uninitialized entry at index " +
                         i.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".";
                return false;
            }
        }

        if (template == null)
        {
            reason = "itemdatabase.d.graklap template is not ready.";
            return false;
        }

        var attachableType = gameAssembly.GetType("attachablescript", false);
        if (attachableType is null || !typeof(Component).IsAssignableFrom(attachableType))
        {
            reason = "Assembly-CSharp.attachablescript type is not available.";
            return false;
        }

        try
        {
            if (template.GetComponent(attachableType) == null)
            {
                reason = "itemdatabase.d.graklap has no attachablescript template.";
                return false;
            }
        }
        catch (Exception ex)
        {
            reason = "The graklap attachablescript template could not be checked: " + ex.Message;
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static bool ShouldLoadInDatabase(Type modType, object instance, out string reason)
    {
        reason = string.Empty;
        var member = FindMember(modType, "LoadInDB");
        if (member is null)
            return true;

        try
        {
            var value = ReadMember(modType, instance, "LoadInDB");
            if (value is null)
                return true;

            if (value is bool enabled)
                return enabled;

            return Convert.ToBoolean(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex)
        {
            reason = "LoadInDB getter failed: " + ex.Message;
            return false;
        }
    }

    private static bool IsUnityObjectAlive(object? value)
    {
        if (value is null)
            return false;
        return value is not UnityEngine.Object unityObject || unityObject != null;
    }

    private static MemberInfo? FindMember(Type ownerType, string name)
    {
        for (var current = ownerType; current is not null; current = current.BaseType)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static |
                                       BindingFlags.DeclaredOnly;
            var field = current.GetField(name, flags);
            if (field is not null)
                return field;

            var property = current.GetProperty(name, flags);
            if (property is not null)
                return property;
        }

        return null;
    }

    private static object? ReadMember(Type ownerType, object? owner, string name)
    {
        var member = FindMember(ownerType, name);
        return member switch
        {
            FieldInfo field => field.GetValue(field.IsStatic ? null : owner),
            PropertyInfo property => property.GetValue(
                property.GetGetMethod(true)?.IsStatic == true ? null : owner,
                null),
            _ => null
        };
    }
}
