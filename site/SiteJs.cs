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

    [JSImport("resetScroll", Module)]
    public static partial void ResetScroll();

    [JSImport("origin", Module)]
    public static partial string Origin();

    [JSImport("navigate", Module)]
    public static partial void Navigate(string relativeUrl);

    [JSImport("guardKeyboardScroll", Module)]
    public static partial void GuardKeyboardScroll();
}
