using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Mono.Cecil;
using Mono.Cecil.Cil;
using HorizonCompatibility;
using UnityEngine;

namespace HorizonInGameMenu;

public static class LegacyEmulator
{
    private static readonly string[] LegacyGameTypes =
    {
        "mainscript",
        "carscript",
        "settingsscript"
    };

    public static bool Is2024OrNewer(string? version)
    {
        var versionText = version ?? string.Empty;
        if (versionText.Length == 0)
            return false;

        for (var year = 2024; year <= 2039; year++)
        {
            if (versionText.IndexOf(year.ToString(), StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    public static byte[] RewriteAssembly(
        byte[] assemblyBytes,
        string sourcePath,
        out int rewrittenReferenceCount,
        Action<string>? log = null)
    {
        if (assemblyBytes is null || assemblyBytes.Length == 0)
            throw new InvalidDataException("Legacy mod assembly is empty: " + sourcePath);

        rewrittenReferenceCount = 0;
        using var input = new MemoryStream(assemblyBytes, writable: false);
        using var resolver = new DefaultAssemblyResolver();

        var gameRoot = Directory.GetParent(Application.dataPath)?.FullName
            ?? Application.dataPath;
        resolver.AddSearchDirectory(Path.Combine(gameRoot, "BepInEx", "core"));
        resolver.AddSearchDirectory(Path.Combine(Application.dataPath, "Managed"));

        using var assembly = AssemblyDefinition.ReadAssembly(
            input,
            new ReaderParameters
            {
                AssemblyResolver = resolver,
                InMemory = true,
                ReadWrite = false,
                ReadingMode = ReadingMode.Immediate
            });

        var module = assembly.MainModule;
        var gameAssembly = FindGameAssembly();
        if (gameAssembly is null)
        {
            log?.Invoke("HorizonLoader Compatibility: Assembly-CSharp.dll is not loaded; no game-member rewriting was applied to " + Path.GetFileName(sourcePath) + ".");
        }
        else
        {
            foreach (var type in AllTypes(module.Types))
            {
                foreach (var method in type.Methods)
                {
                    if (!method.HasBody)
                        continue;

                    var instructions = method.Body.Instructions;
                    for (var index = 0; index < instructions.Count; index++)
                    {
                        var instruction = instructions[index];
                        if (instruction.Operand is FieldReference field &&
                            IsLegacyGameType(field.DeclaringType) &&
                            !FieldExists(gameAssembly, field))
                        {
                            if (TryRewriteMissingField(module, method, instruction, field, out var rule))
                            {
                                rewrittenReferenceCount++;
                                log?.Invoke("HorizonLoader Compatibility: " + rule + " in " + type.FullName + "::" + method.Name + ".");
                            }

                            continue;
                        }

                        if (instruction.Operand is MethodReference methodReference &&
                            (instruction.OpCode.Code == Code.Call || instruction.OpCode.Code == Code.Callvirt) &&
                            IsLegacyGameType(methodReference.DeclaringType) &&
                            !MethodExists(gameAssembly, methodReference))
                        {
                            if (TryRewriteMissingMethod(module, method, instruction, methodReference))
                            {
                                rewrittenReferenceCount++;
                                log?.Invoke("HorizonLoader Compatibility: missing method " + methodReference.FullName + " replaced with a safe default in " + type.FullName + "::" + method.Name + ".");
                            }
                        }
                    }
                }
            }
        }

        // Type.GetMethod(string) throws AmbiguousMatchException when a legacy
        // mod reflects against a game type that now exposes overloaded members.
        // Redirect the two name-only lookup forms to a deterministic safe shim.
        foreach (var type in AllTypes(module.Types))
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody)
                    continue;

                foreach (var instruction in method.Body.Instructions)
                {
                    if (instruction.Operand is not MethodReference lookup ||
                        (instruction.OpCode.Code != Code.Call && instruction.OpCode.Code != Code.Callvirt) ||
                        !string.Equals(lookup.DeclaringType.FullName, typeof(Type).FullName, StringComparison.Ordinal) ||
                        !string.Equals(lookup.Name, "GetMethod", StringComparison.Ordinal) ||
                        !string.Equals(lookup.ReturnType.FullName, typeof(MethodInfo).FullName, StringComparison.Ordinal))
                        continue;

                    Type[] shimParameters;
                    if (lookup.Parameters.Count == 1 &&
                        string.Equals(lookup.Parameters[0].ParameterType.FullName, typeof(string).FullName, StringComparison.Ordinal))
                    {
                        shimParameters = new[] { typeof(Type), typeof(string) };
                    }
                    else if (lookup.Parameters.Count == 2 &&
                             string.Equals(lookup.Parameters[0].ParameterType.FullName, typeof(string).FullName, StringComparison.Ordinal) &&
                             string.Equals(lookup.Parameters[1].ParameterType.FullName, typeof(BindingFlags).FullName, StringComparison.Ordinal))
                    {
                        shimParameters = new[] { typeof(Type), typeof(string), typeof(BindingFlags) };
                    }
                    else
                    {
                        continue;
                    }

                    var shim = typeof(LegacyReflectionShim).GetMethod(
                        nameof(LegacyReflectionShim.GetMethodSafe),
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        shimParameters,
                        null);
                    if (shim is null)
                        continue;

                    instruction.OpCode = OpCodes.Call;
                    instruction.Operand = module.ImportReference(shim);
                    rewrittenReferenceCount++;
                    log?.Invoke(
                        "HorizonLoader Compatibility: ambiguous Type.GetMethod lookup redirected to LegacyReflectionShim in " +
                        type.FullName + "::" + method.Name + ".");
                }
            }
        }

        using var output = new MemoryStream();
        assembly.Write(output, new WriterParameters { WriteSymbols = false });
        log?.Invoke(
            "HorizonLoader Compatibility: IL translation finished for " +
            Path.GetFileName(sourcePath) +
            "; rewritten references=" +
            rewrittenReferenceCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".");
        return output.ToArray();
    }

    private static IEnumerable<TypeDefinition> AllTypes(IEnumerable<TypeDefinition> roots)
    {
        foreach (var type in roots)
        {
            yield return type;
            foreach (var nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static Assembly? FindGameAssembly()
    {
        return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
        {
            try
            {
                return string.Equals(assembly.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        });
    }

    private static bool IsLegacyGameType(TypeReference type)
    {
        var name = type.Name ?? string.Empty;
        return LegacyGameTypes.Any(candidate => string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase));
    }

    private static Type? FindGameType(Assembly gameAssembly, TypeReference reference)
    {
        var fullName = (reference.FullName ?? string.Empty).Replace('/', '+');
        try
        {
            var exact = gameAssembly.GetType(fullName, throwOnError: false, ignoreCase: false);
            if (exact is not null)
                return exact;
        }
        catch
        {
        }

        try
        {
            return gameAssembly.GetTypes().FirstOrDefault(type =>
                string.Equals(type.Name, reference.Name, StringComparison.OrdinalIgnoreCase));
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types
                .Where(type => type is not null)
                .Cast<Type>()
                .FirstOrDefault(type => string.Equals(type.Name, reference.Name, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static FieldInfo? FindField(Type type, string name)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            var field = current.GetField(
                name,
                BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.Static |
                BindingFlags.DeclaredOnly);
            if (field is not null)
                return field;
        }

        return null;
    }

    private static bool FieldExists(Assembly gameAssembly, FieldReference field)
    {
        var type = FindGameType(gameAssembly, field.DeclaringType);
        if (type is null)
            return true;

        return FindField(type, field.Name) is not null;
    }

    private static bool MethodExists(Assembly gameAssembly, MethodReference method)
    {
        var type = FindGameType(gameAssembly, method.DeclaringType);
        if (type is null || method.Name == ".ctor" || method.Name == ".cctor")
            return true;

        for (var current = type; current is not null; current = current.BaseType)
        {
            MethodInfo[] methods;
            try
            {
                methods = current.GetMethods(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static |
                    BindingFlags.DeclaredOnly);
            }
            catch
            {
                continue;
            }

            foreach (var candidate in methods)
            {
                if (!string.Equals(candidate.Name, method.Name, StringComparison.Ordinal) ||
                    candidate.IsStatic == method.HasThis)
                    continue;

                var parameters = candidate.GetParameters();
                if (parameters.Length != method.Parameters.Count)
                    continue;

                var signatureMatches = true;
                for (var i = 0; i < parameters.Length; i++)
                {
                    var reflectionName = parameters[i].ParameterType.FullName ?? parameters[i].ParameterType.Name;
                    var cecilName = method.Parameters[i].ParameterType.FullName ?? method.Parameters[i].ParameterType.Name;
                    if (!string.Equals(reflectionName, cecilName, StringComparison.Ordinal))
                    {
                        signatureMatches = false;
                        break;
                    }
                }

                if (signatureMatches)
                    return true;
            }
        }

        return false;
    }

    private static bool TryRewriteMissingField(
        ModuleDefinition module,
        MethodDefinition owner,
        Instruction instruction,
        FieldReference field,
        out string rule)
    {
        rule = string.Empty;
        var processor = owner.Body.GetILProcessor();
        var code = instruction.OpCode.Code;

        if (code == Code.Ldsfld &&
            string.Equals(field.DeclaringType.Name, "mainscript", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(field.Name, "M", StringComparison.OrdinalIgnoreCase) &&
            IsUnityObjectType(field.DeclaringType))
        {
            var shim = MakeGenericShimCall(module, nameof(LegacyShim.GetMainScriptInstance), module.ImportReference(field.FieldType));
            instruction.OpCode = OpCodes.Call;
            instruction.Operand = shim;
            rule = "mainscript.M redirected to LegacyShim.GetMainScriptInstance";
            return true;
        }

        if (code == Code.Ldfld)
        {
            var shim = MakeGenericShimCall(module, nameof(LegacyShim.GetMissingFieldValue), module.ImportReference(field.FieldType));
            instruction.OpCode = OpCodes.Ldstr;
            instruction.Operand = field.Name;
            processor.InsertAfter(instruction, Instruction.Create(OpCodes.Call, shim));
            rule = "missing instance field " + field.DeclaringType.FullName + "::" + field.Name + " replaced with a default";
            return true;
        }

        if (code == Code.Ldsfld)
        {
            var shim = MakeGenericShimCall(module, nameof(LegacyShim.GetMissingFieldValue), module.ImportReference(field.FieldType));
            instruction.OpCode = OpCodes.Ldnull;
            instruction.Operand = null;
            var fieldName = Instruction.Create(OpCodes.Ldstr, field.Name);
            processor.InsertAfter(instruction, fieldName);
            processor.InsertAfter(fieldName, Instruction.Create(OpCodes.Call, shim));
            rule = "missing static field " + field.DeclaringType.FullName + "::" + field.Name + " replaced with a default";
            return true;
        }

        if (code == Code.Ldflda || code == Code.Ldsflda)
        {
            var local = new VariableDefinition(module.ImportReference(field.FieldType));
            owner.Body.Variables.Add(local);
            owner.Body.InitLocals = true;
            if (code == Code.Ldflda)
            {
                instruction.OpCode = OpCodes.Pop;
                instruction.Operand = null;
                processor.InsertAfter(instruction, Instruction.Create(OpCodes.Ldloca, local));
            }
            else
            {
                instruction.OpCode = OpCodes.Ldloca;
                instruction.Operand = local;
            }

            rule = "missing field address " + field.DeclaringType.FullName + "::" + field.Name + " redirected to a zero-initialized local";
            return true;
        }

        if (code == Code.Stfld)
        {
            instruction.OpCode = OpCodes.Pop;
            instruction.Operand = null;
            processor.InsertAfter(instruction, Instruction.Create(OpCodes.Pop));
            rule = "write to missing instance field " + field.DeclaringType.FullName + "::" + field.Name + " ignored safely";
            return true;
        }

        if (code == Code.Stsfld)
        {
            instruction.OpCode = OpCodes.Pop;
            instruction.Operand = null;
            rule = "write to missing static field " + field.DeclaringType.FullName + "::" + field.Name + " ignored safely";
            return true;
        }

        return false;
    }

    private static bool IsUnityObjectType(TypeReference type)
    {
        var gameAssembly = FindGameAssembly();
        if (gameAssembly is null)
            return false;

        var resolved = FindGameType(gameAssembly, type);
        return resolved is not null && typeof(UnityEngine.Object).IsAssignableFrom(resolved);
    }

    private static GenericInstanceMethod MakeGenericShimCall(
        ModuleDefinition module,
        string methodName,
        TypeReference genericArgument)
    {
        var method = typeof(LegacyShim).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static);
        if (method is null)
            throw new MissingMethodException(typeof(LegacyShim).FullName, methodName);

        var imported = module.ImportReference(method);
        var instance = new GenericInstanceMethod(imported);
        instance.GenericArguments.Add(module.ImportReference(genericArgument));
        return instance;
    }

    private static bool TryRewriteMissingMethod(
        ModuleDefinition module,
        MethodDefinition owner,
        Instruction instruction,
        MethodReference missingMethod)
    {
        var returnType = missingMethod.ReturnType;
        if (returnType.IsByReference || returnType.IsPointer || returnType is GenericParameter)
            return false;

        var processor = owner.Body.GetILProcessor();
        var popCount = missingMethod.Parameters.Count + (missingMethod.HasThis ? 1 : 0);
        var cursor = instruction;

        if (popCount > 0)
        {
            instruction.OpCode = OpCodes.Pop;
            instruction.Operand = null;
            for (var i = 1; i < popCount; i++)
            {
                var pop = Instruction.Create(OpCodes.Pop);
                processor.InsertAfter(cursor, pop);
                cursor = pop;
            }
        }
        else
        {
            instruction.OpCode = OpCodes.Nop;
            instruction.Operand = null;
        }

        if (returnType.MetadataType != MetadataType.Void)
        {
            if (returnType.IsValueType)
            {
                var local = new VariableDefinition(module.ImportReference(returnType));
                owner.Body.Variables.Add(local);
                owner.Body.InitLocals = true;
                var loadAddress = Instruction.Create(OpCodes.Ldloca, local);
                var initialize = Instruction.Create(OpCodes.Initobj, module.ImportReference(returnType));
                var loadValue = Instruction.Create(OpCodes.Ldloc, local);
                processor.InsertAfter(cursor, loadAddress);
                processor.InsertAfter(loadAddress, initialize);
                processor.InsertAfter(initialize, loadValue);
            }
            else
            {
                processor.InsertAfter(cursor, Instruction.Create(OpCodes.Ldnull));
            }
        }

        return true;
    }
}

public static class LegacyShim
{
    public static T? GetMainScriptInstance<T>() where T : UnityEngine.Object
    {
        try
        {
            var current = UnityEngine.Object.FindObjectOfType<T>();
            if (current != null)
                return current;
        }
        catch
        {
        }

        try
        {
            return Resources.FindObjectsOfTypeAll<T>().FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    public static T? GetMissingFieldValue<T>(object? target, string fieldName)
    {
        if (target is not null && !string.IsNullOrWhiteSpace(fieldName))
        {
            for (var current = target.GetType(); current is not null; current = current.BaseType)
            {
                try
                {
                    var field = current.GetField(
                        fieldName,
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.DeclaredOnly);
                    if (field is not null)
                    {
                        var value = field.GetValue(field.IsStatic ? null : target);
                        if (value is T typed)
                            return typed;
                    }

                    var property = current.GetProperty(
                        fieldName,
                        BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.Instance | BindingFlags.Static |
                        BindingFlags.DeclaredOnly);
                    if (property is not null)
                    {
                        var getter = property.GetGetMethod(true);
                        var value = property.GetValue(getter?.IsStatic == true ? null : target, null);
                        if (value is T propertyValue)
                            return propertyValue;
                    }
                }
                catch
                {
                }
            }
        }

        if (typeof(T) == typeof(string))
            return (T)(object)string.Empty;

        return default;
    }
}
