using NetWasm.UI;
using Pawtrace.Demos;
using static NetWasm.UI.Html;

namespace Site;

/// <summary>
/// "Ask your data": a scripted analyst that answers with views (a chart over a million rows, a bar chart
/// and a table, figures, a timeline, an error card it then corrects) in the same workspace as /flow, so
/// each show_* call is also a tool on the agent's flow. The data is made in the browser. The demo itself
/// is <see cref="DataAnalystDemo"/> (samples/Pawtrace.Demos).
/// </summary>
public static class DataPage
{
    public static Node Build()
    {
        SiteJs.SetTitle("Ask your data - Pawtrace");
        SiteJs.GuardKeyboardScroll();
        return Main(Id("main"), Attr("data-page", "data"), Attr("data-mode", "scripted"),
            Class("flex h-[calc(100dvh-var(--site-header))] min-h-0 min-w-0 flex-col overflow-clip"),
            DataAnalystDemo.Render(FlowPage.Options(null)));
    }
}
