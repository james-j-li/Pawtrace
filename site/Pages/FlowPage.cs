using NetWasm.UI;
using static NetWasm.UI.Html;

namespace Site;

public static class FlowPage
{
    public static Node Build()
    {
        SiteJs.SetTitle("Agent flow demo - Pawtrace");
        return Main(Id("main"), Class("flex-1 p-6"), P("Coming next."));
    }
}
