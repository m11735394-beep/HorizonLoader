using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 1)
        {
            Console.Error.WriteLine("Usage: KuriAttachInspector <assembly.dll> [report.txt]");
            return 2;
        }

        var assemblyPath = Path.GetFullPath(args[0]);
        if (!File.Exists(assemblyPath))
        {
            Console.Error.WriteLine("Assembly not found: " + assemblyPath);
            return 2;
        }

        var report = Inspect(assemblyPath);
        if (args.Length > 1)
        {
            var reportPath = Path.GetFullPath(args[1]);
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            File.WriteAllText(reportPath, report, new UTF8Encoding(false));
        }

        Console.Write(report);
        return 0;
    }

    private static string Inspect(string path)
    {
        var output = new StringBuilder();
        using var assembly = AssemblyDefinition.ReadAssembly(path, new ReaderParameters
        {
            InMemory = true,
            ReadSymbols = false,
            ReadingMode = ReadingMode.Immediate
        });

        var module = assembly.MainModule;
        var types = Flatten(module.Types).ToArray();
        var methodRefs = new SortedSet<string>(StringComparer.Ordinal);
        var fieldRefs = new SortedSet<string>(StringComparer.Ordinal);
        var typeRefs = new SortedSet<string>(StringComparer.Ordinal);
        var strings = new SortedSet<string>(StringComparer.Ordinal);
        var relevantIl = new StringBuilder();

        output.AppendLine("# Kuri_AttachEverything.dll — Mono.Cecil inspection");
        output.AppendLine();
        output.AppendLine("- File: " + Path.GetFileName(path));
        output.AppendLine("- Assembly: " + assembly.Name.FullName);
        output.AppendLine("- Module: " + module.Name);
        output.AppendLine("- Runtime: " + module.RuntimeVersion);
        output.AppendLine("- Architecture: " + module.Architecture);
        output.AppendLine("- Types: " + types.Length);
        output.AppendLine();

        output.AppendLine("## Assembly references");
        foreach (var reference in assembly.MainModule.AssemblyReferences.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase))
            output.AppendLine("- " + reference.FullName);
        output.AppendLine();

        output.AppendLine("## Type definitions and lifecycle methods");
        foreach (var type in types)
        {
            output.AppendLine();
            output.AppendLine("### " + type.FullName);
            output.AppendLine("- Base: " + (type.BaseType?.FullName ?? "(none)"));
            output.AppendLine("- Attributes: " + type.Attributes);

            foreach (var field in type.Fields)
                output.AppendLine("- FIELD " + (field.IsStatic ? "static " : "") + field.FieldType.FullName + " " + field.Name +
                    (field.HasConstant ? " = " + Convert.ToString(field.Constant, System.Globalization.CultureInfo.InvariantCulture) : ""));

            foreach (var property in type.Properties)
            {
                var accessor = property.GetMethod ?? property.SetMethod;
                output.AppendLine("- PROPERTY " + property.PropertyType.FullName + " " + property.Name +
                    " [get=" + (property.GetMethod?.Name ?? "-") +
                    ", set=" + (property.SetMethod?.Name ?? "-") +
                    ", static=" + (accessor?.IsStatic.ToString() ?? "-") + "]");
            }

            foreach (var method in type.Methods)
            {
                output.AppendLine("- METHOD " + FormatMethod(method));
                output.AppendLine("  flags: virtual=" + method.IsVirtual +
                    ", newslot=" + method.IsNewSlot +
                    ", static=" + method.IsStatic +
                    ", public=" + method.IsPublic +
                    ", constructor=" + method.IsConstructor +
                    ", abstract=" + method.IsAbstract);

                foreach (var overridden in method.Overrides)
                    output.AppendLine("  overrides: " + overridden.FullName + " [" + ScopeName(overridden.DeclaringType) + "]");

                if (!method.HasBody)
                    continue;

                var methodIl = new StringBuilder();
                methodIl.AppendLine();
                methodIl.AppendLine("  IL:");
                foreach (var instruction in method.Body.Instructions)
                {
                    var operand = FormatOperand(instruction.Operand);
                    methodIl.Append("    IL_")
                        .Append(instruction.Offset.ToString("x4"))
                        .Append(": ")
                        .Append(instruction.OpCode.Name);
                    if (!string.IsNullOrEmpty(operand))
                        methodIl.Append(' ').Append(operand);
                    methodIl.AppendLine();

                    if (instruction.Operand is MethodReference called)
                    {
                        methodRefs.Add(ScopeName(called.DeclaringType) + " :: " + called.FullName);
                        typeRefs.Add(ScopeName(called.DeclaringType) + " :: " + called.DeclaringType.FullName);
                    }
                    else if (instruction.Operand is FieldReference field)
                    {
                        fieldRefs.Add(ScopeName(field.DeclaringType) + " :: " + field.FullName);
                        typeRefs.Add(ScopeName(field.DeclaringType) + " :: " + field.DeclaringType.FullName);
                    }
                    else if (instruction.Operand is TypeReference referencedType)
                    {
                        typeRefs.Add(ScopeName(referencedType) + " :: " + referencedType.FullName);
                    }
                    else if (instruction.OpCode.Code == Code.Ldstr && instruction.Operand is string literal)
                    {
                        strings.Add(literal);
                    }
                }

                relevantIl.AppendLine("#### " + type.FullName + "::" + method.Name);
                relevantIl.Append(methodIl);
            }
        }

        output.AppendLine();
        output.AppendLine("## All IL method references (resolved from call/callvirt/newobj operands)");
        foreach (var reference in methodRefs)
            output.AppendLine("- " + reference);

        output.AppendLine();
        output.AppendLine("## All IL field references");
        foreach (var reference in fieldRefs)
            output.AppendLine("- " + reference);

        output.AppendLine();
        output.AppendLine("## Type references used by IL");
        foreach (var reference in typeRefs)
            output.AppendLine("- " + reference);

        output.AppendLine();
        output.AppendLine("## String literals");
        foreach (var value in strings)
            output.AppendLine("- `" + value.Replace("`", "\\`") + "`");

        output.AppendLine();
        output.AppendLine("## Complete method IL");
        output.Append(relevantIl);

        return output.ToString();
    }

    private static IEnumerable<TypeDefinition> Flatten(IEnumerable<TypeDefinition> roots)
    {
        foreach (var type in roots)
        {
            yield return type;
            foreach (var nested in Flatten(type.NestedTypes))
                yield return nested;
        }
    }

    private static string FormatMethod(MethodDefinition method)
    {
        var parameters = string.Join(", ", method.Parameters.Select(parameter =>
            parameter.ParameterType.FullName + " " + parameter.Name));
        var generic = method.HasGenericParameters
            ? "<" + string.Join(", ", method.GenericParameters.Select(parameter => parameter.Name)) + ">"
            : string.Empty;
        return method.ReturnType.FullName + " " + method.Name + generic + "(" + parameters + ")";
    }

    private static string ScopeName(TypeReference type)
    {
        while (type is TypeSpecification specification)
            type = specification.ElementType;
        return type.Scope?.Name ?? "(unknown scope)";
    }

    private static string FormatOperand(object? operand)
    {
        if (operand is null)
            return string.Empty;
        if (operand is MethodReference method)
            return method.FullName + " [" + ScopeName(method.DeclaringType) + "]";
        if (operand is FieldReference field)
            return field.FullName + " [" + ScopeName(field.DeclaringType) + "]";
        if (operand is TypeReference type)
            return type.FullName + " [" + ScopeName(type) + "]";
        if (operand is Instruction target)
            return "IL_" + target.Offset.ToString("x4");
        if (operand is Instruction[] targets)
            return "[" + string.Join(", ", targets.Select(target => "IL_" + target.Offset.ToString("x4"))) + "]";
        if (operand is string text)
            return "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        if (operand is byte[] bytes)
            return BitConverter.ToString(bytes);
        return Convert.ToString(operand, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
