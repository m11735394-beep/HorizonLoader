namespace System.Runtime.CompilerServices
{
    // Compatibility shim for C# 9 init-only/record metadata when targeting
    // netstandard2.1, whose reference assemblies do not define IsExternalInit.
    internal static class IsExternalInit
    {
    }
}
