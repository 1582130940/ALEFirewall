// ReSharper disable once CheckNamespace
namespace System.Runtime.CompilerServices
{
    /// <summary>
    /// Lets C# 9+ features that depend on <c>init</c> accessors (records, object
    /// initialisers with <c>init</c>) compile for .NET Framework 4.8, which
    /// predates the type. The compiler only needs the attribute to exist.
    /// </summary>
    internal static class IsExternalInit
    {
    }
}
