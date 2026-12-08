// netstandard2.1 has no IsExternalInit; records and init accessors need it.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
