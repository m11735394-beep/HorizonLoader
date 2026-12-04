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

    /// <summary>
    /// Kuri's classic Mount Anything Everywhere mod installs a nested MonoBehaviour
    /// from dbLoad(). Keep that legacy behaviour, but repair missing components
    /// after the callback and report the exact prefab coverage for diagnostics.
    /// </summary>
    public static string EnsureKuriAttachEverythingComponents(Type modType)
    {
        if (!string.Equals(
            modType?.FullName,
            "MountAnythingEverywhere.MountAnythingEverywhere",
            StringComparison.Ordinal))
            return string.Empty;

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
            return "Kuri AttachEverything compatibility pass skipped: Assembly-CSharp is not loaded.";

        var databaseType = gameAssembly.GetType("itemdatabase", false);
        if (databaseType is null)
            return "Kuri AttachEverything compatibility pass skipped: itemdatabase type is missing.";

        object? database;
        GameObject[]? items;
        try
        {
            database = ReadMember(databaseType, null, "d");
            if (!IsUnityObjectAlive(database))
                return "Kuri AttachEverything compatibility pass skipped: itemdatabase.d is null.";

            items = ReadMember(databaseType, database, "items") as GameObject[];
        }
        catch (Exception ex)
        {
            return "Kuri AttachEverything compatibility pass failed to read itemdatabase.d.items: " + ex;
        }

        if (items is null)
            return "Kuri AttachEverything compatibility pass skipped: itemdatabase.d.items is not a GameObject array.";

        var helperType = modType.GetNestedType(
            "mountEverythere",
            BindingFlags.Public | BindingFlags.NonPublic);
        if (helperType is null || !typeof(MonoBehaviour).IsAssignableFrom(helperType))
            return "Kuri AttachEverything compatibility pass skipped: nested mountEverythere MonoBehaviour is missing.";

        var saveType = gameAssembly.GetType("tosaveitemscript", false);
        var pickupType = gameAssembly.GetType("pickupable", false);
        var eligible = 0;
        var excluded = 0;
        var nullEntries = 0;
        var alreadyPresent = 0;
        var added = 0;
        var failed = 0;
        var withSaveScript = 0;
        var withPickupable = 0;
        var firstFailure = string.Empty;

        foreach (var item in items)
        {
            if (item == null)
            {
                nullEntries++;
                continue;
            }

            try
            {
                if ((item.name ?? string.Empty).IndexOf(
                    "utanfuto",
                    StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    excluded++;
                    continue;
                }

                eligible++;

                if (saveType is not null && IsUnityObjectAlive(item.GetComponent(saveType)))
                    withSaveScript++;
                if (pickupType is not null && IsUnityObjectAlive(item.GetComponent(pickupType)))
                    withPickupable++;

                if (IsUnityObjectAlive(item.GetComponent(helperType)))
                {
                    alreadyPresent++;
                    continue;
                }

                item.AddComponent(helperType);
                if (IsUnityObjectAlive(item.GetComponent(helperType)))
                    added++;
                else
                {
                    failed++;
                    if (firstFailure.Length == 0)
                        firstFailure = item.name + ": AddComponent returned no live component.";
                }
            }
            catch (Exception ex)
            {
                failed++;
                if (firstFailure.Length == 0)
                    firstFailure = (item.name ?? "<unnamed>") + ": " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        var covered = alreadyPresent + added;
        var status = failed == 0 && covered == eligible ? "OK" : "PARTIAL";
        var prerequisites = saveType is null || pickupType is null
            ? "game type missing"
            : "eligible prefabs with tosaveitemscript=" +
              withSaveScript.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" +
              eligible.ToString(System.Globalization.CultureInfo.InvariantCulture) +
              ", pickupable=" +
              withPickupable.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" +
              eligible.ToString(System.Globalization.CultureInfo.InvariantCulture);

        return "Kuri AttachEverything compatibility pass [" + status + "]: helper components=" +
               covered.ToString(System.Globalization.CultureInfo.InvariantCulture) + "/" +
               eligible.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               " (already present=" + alreadyPresent.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               ", fallback-added=" + added.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               ", failed=" + failed.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               "); skipped utanfuto=" + excluded.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               ", null entries=" + nullEntries.ToString(System.Globalization.CultureInfo.InvariantCulture) +
               "; " + prerequisites +
               (firstFailure.Length == 0 ? "." : "; first failure=" + firstFailure);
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
