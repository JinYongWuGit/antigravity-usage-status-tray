#if NETFRAMEWORK
namespace System.Runtime.CompilerServices
{
    /// <summary>Lets the C# compiler emit records and init-only setters when targeting .NET Framework.</summary>
    internal static class IsExternalInit
    {
    }
}
#endif
