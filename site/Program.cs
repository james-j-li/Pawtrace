using System.Runtime.InteropServices.JavaScript;
using BlaizioNw.Browser;
using BlaizioNw.Grid.Browser;
using BlaizioNw.Plot.Browser;
using NetWasm.UI;
using NetWasm.UI.Browser;

namespace Site;

public static partial class Program
{
    public static void Main()
    {
    }

    [JSExport("start")]
    public static void Start() =>
        BrowserApp.Start(new App(), new Services().AddBlaizio().AddBlaizioPlot().AddBlaizioGrid(), "#app");
}
