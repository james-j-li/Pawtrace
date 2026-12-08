using System.Runtime.InteropServices.JavaScript;

namespace Site;

/// <summary>The [JSImport] declarations for site.interop.mjs.</summary>
internal static partial class SiteJs
{
    private const string Module = "site.interop";

    [JSImport("setTitle", Module)]
    public static partial void SetTitle(string title);

    [JSImport("query", Module)]
    public static partial string Query(string name);
}
