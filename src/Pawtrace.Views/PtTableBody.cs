// A table view: BlaizioNw's data grid (virtualised rows and columns) over the dataset's row indexes, with
// the spec's columns, sort, filters and page size. In the card the grid scrolls inside its own box, so a
// wide table never widens the page; the large view adds the grid's toolbar (search, columns, export).
using System;
using System.Collections.Generic;
using System.Linq;
using BlaizioNw.Grid;
using NetWasm.UI;
using Pawtrace.Data;
using static NetWasm.UI.Html;

namespace Pawtrace.Views;

internal static class PtTableBody
{
    public static Node Build(TableSpec spec, ChatDataset data, bool expanded, string title, Action<GridModel<int>> created)
    {
        var model = Model(spec, data);
        model.Density.Value = expanded ? GridDensity.Normal : GridDensity.Compact;
        created(model);
        return Div(
            Attr("data-slot", "pt-table"),
            Class(expanded ? "flex min-h-0 min-w-0 flex-1 flex-col" : "h-80 min-w-0"),
            new BzDataGrid<int>
            {
                Model = model,
                Toolbar = expanded,
                StatusBar = true,
                AriaLabel = title,
            });
    }

    internal static GridModel<int> Model(TableSpec spec, ChatDataset data)
    {
        var names = spec.Columns ?? data.Columns.Select(c => c.Name).ToArray();
        var columns = names.Select(n => data.Column(n)!).Select(Column).ToList();
        var model = new GridModel<int>(new GridListSource<int>(new RowRange(data.RowCount)), columns);
        if (spec.Sort is { } sort)
        {
            model.Sorts.Value = new[] { new GridSort(sort.Column, sort.Descending) };
        }

        if (spec.Filter is { Count: > 0 } filters)
        {
            model.Filters.Value = filters.Select(f => new GridFilter(f.Column, Op(f.Op), f.Value)).ToArray();
        }

        if (spec.PageSize is { } size)
        {
            model.PageSize.Value = size;
        }

        return model;
    }

    internal static GridFilterOp Op(TableFilterOp op) => op switch
    {
        TableFilterOp.NotEquals => GridFilterOp.NotEquals,
        TableFilterOp.Contains => GridFilterOp.Contains,
        TableFilterOp.Greater => GridFilterOp.Greater,
        TableFilterOp.GreaterOrEqual => GridFilterOp.GreaterOrEqual,
        TableFilterOp.Less => GridFilterOp.Less,
        TableFilterOp.LessOrEqual => GridFilterOp.LessOrEqual,
        _ => GridFilterOp.Equals,
    };

    private static GridColumn<int> Column(ChatColumn c)
    {
        var title = c.Unit is { } unit ? c.Label + " (" + unit + ")" : c.Label;
        switch (c.Type)
        {
            case ChatColumnType.Number:
                return new GridColumn<int>(GridColumns.Number<int>(c.Name, title, r => c.NumberAt(r), c.Format ?? (Integral(c) ? "N0" : "N2")))
                {
                    Width = Math.Max(96, Math.Min(180, title.Length * 7.5 + 40)),
                };
            case ChatColumnType.Date:
                var timed = HasTime(c);
                return new GridColumn<int>(GridColumns.Date<int>(c.Name, title, r => c.DateAt(r)?.UtcDateTime, c.Format ?? (timed ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd")))
                {
                    Width = timed ? 150 : 116,
                };
            case ChatColumnType.Boolean:
                return GridColumns.Boolean<int>(c.Name, title, r => c.BooleanAt(r) == true);
            default:
                var longest = title.Length;
                for (var i = 0; i < Math.Min(c.Length, 200); i++)
                {
                    longest = Math.Max(longest, c.TextAt(i)?.Length ?? 0);
                }

                return new GridColumn<int>(GridColumns.Text<int>(c.Name, title, r => c.TextAt(r)))
                {
                    Width = Math.Max(96, Math.Min(280, longest * 7.5 + 32)),
                };
        }
    }

    private static bool Integral(ChatColumn c)
    {
        var values = c.GetNumbers();
        for (var i = 0; i < Math.Min(values.Length, 1000); i++)
        {
            if (!double.IsNaN(values[i]) && Math.Abs(values[i] % 1) > 1e-9)
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasTime(ChatColumn c)
    {
        var values = c.GetNumbers();
        for (var i = 0; i < Math.Min(values.Length, 1000); i++)
        {
            if (!double.IsNaN(values[i]) && values[i] % 86_400_000d != 0)
            {
                return true;
            }
        }

        return false;
    }
}
