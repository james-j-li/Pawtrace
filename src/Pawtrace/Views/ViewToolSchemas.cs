// The JSON Schemas and descriptions of the view tools, written by hand (no reflection) to match
// ViewSpecs.cs and ViewSpecJson. A unit test checks that every property in a schema reads into the spec.
namespace Pawtrace.Views;

/// <summary>What a model reads about each view tool.</summary>
public static class ViewToolSchemas
{
    public const string ChartDescription =
        "Shows the person a chart in the chat. Name a dataset by id and its columns: x along the horizontal axis " +
        "(a date or number column; a text column for up to 200 categories) and y, one or more number columns (one series each, at most 5). " +
        "The rows stay in the app and are never sent to you, so a chart can show millions of points. For a few values you worked out " +
        "yourself, give them inline in data instead (at most 500 rows). Returns what was shown, or what to fix.";

    public const string TableDescription =
        "Shows the person a table of a dataset's rows in the chat (scrollable, sortable). Name the dataset by id, and optionally the " +
        "columns to show, a sort and filters. The rows stay in the app and are never sent to you. Returns what was shown, or what to fix.";

    public const string StatsDescription =
        "Shows the person one to four key figures in the chat, such as a total, an average and a change. Give each a label and a value, " +
        "and optionally a unit and the change as a fraction (0.042 for +4.2%). Returns what was shown, or what to fix.";

    public const string TimelineDescription =
        "Shows the person dated events on a vertical timeline in the chat (up to 50). Give each an ISO 8601 date, a title and " +
        "optionally a detail and a tone. Returns what was shown, or what to fix.";

    // The inline data: typed columns of equal length.
    private const string Data =
        "\"data\": {\n" +
        "      \"type\": \"object\",\n" +
        "      \"description\": \"Inline data instead of a dataset id, at most 500 rows: one array of values per column.\",\n" +
        "      \"properties\": {\n" +
        "        \"columns\": {\n" +
        "          \"type\": \"array\",\n" +
        "          \"items\": {\n" +
        "            \"type\": \"object\",\n" +
        "            \"properties\": {\n" +
        "              \"name\": { \"type\": \"string\" },\n" +
        "              \"type\": { \"type\": \"string\", \"enum\": [\"number\", \"date\", \"text\", \"boolean\"] },\n" +
        "              \"label\": { \"type\": \"string\" },\n" +
        "              \"unit\": { \"type\": \"string\" },\n" +
        "              \"values\": { \"type\": \"array\", \"description\": \"One value per row; dates as ISO 8601 strings; null when missing.\" }\n" +
        "            },\n" +
        "            \"required\": [\"name\", \"type\", \"values\"]\n" +
        "          }\n" +
        "        }\n" +
        "      },\n" +
        "      \"required\": [\"columns\"]\n" +
        "    }";

    private const string Tone = "{ \"type\": \"string\", \"enum\": [\"neutral\", \"positive\", \"negative\", \"warning\", \"info\"] }";

    public const string Chart =
        "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"title\": { \"type\": \"string\", \"description\": \"A short title for the chart.\" },\n" +
        "    \"dataset\": { \"type\": \"string\", \"description\": \"The id of the dataset to draw.\" },\n" +
        "    \"x\": { \"type\": \"string\", \"description\": \"The column along the horizontal axis.\" },\n" +
        "    \"y\": { \"type\": \"array\", \"items\": { \"type\": \"string\" }, \"minItems\": 1, \"maxItems\": 5, \"description\": \"The number columns to draw, one series each.\" },\n" +
        "    \"kind\": { \"type\": \"string\", \"enum\": [\"line\", \"area\", \"bar\", \"scatter\"], \"description\": \"How to draw the series. Defaults to line.\" },\n" +
        "    \"unit\": { \"type\": \"string\", \"description\": \"The unit of the values, such as € or °C. Defaults to the column's unit.\" },\n" +
        "    \"stacked\": { \"type\": \"boolean\", \"description\": \"Stack the series (area and bar charts).\" },\n" +
        "    " + Data + "\n" +
        "  },\n" +
        "  \"required\": [\"x\", \"y\"]\n" +
        "}";

    public const string Table =
        "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"title\": { \"type\": \"string\", \"description\": \"A short title for the table.\" },\n" +
        "    \"dataset\": { \"type\": \"string\", \"description\": \"The id of the dataset to show.\" },\n" +
        "    \"columns\": { \"type\": \"array\", \"items\": { \"type\": \"string\" }, \"description\": \"The columns to show, in order. All when left out.\" },\n" +
        "    \"sort\": {\n" +
        "      \"type\": \"object\",\n" +
        "      \"properties\": { \"column\": { \"type\": \"string\" }, \"descending\": { \"type\": \"boolean\" } },\n" +
        "      \"required\": [\"column\"]\n" +
        "    },\n" +
        "    \"filter\": {\n" +
        "      \"type\": \"array\",\n" +
        "      \"description\": \"Rows must pass every filter.\",\n" +
        "      \"items\": {\n" +
        "        \"type\": \"object\",\n" +
        "        \"properties\": {\n" +
        "          \"column\": { \"type\": \"string\" },\n" +
        "          \"op\": { \"type\": \"string\", \"enum\": [\"equals\", \"notEquals\", \"contains\", \"greater\", \"greaterOrEqual\", \"less\", \"lessOrEqual\"] },\n" +
        "          \"value\": { \"type\": [\"string\", \"number\", \"boolean\"], \"description\": \"A number, an ISO 8601 date, true/false or text.\" }\n" +
        "        },\n" +
        "        \"required\": [\"column\", \"op\", \"value\"]\n" +
        "      }\n" +
        "    },\n" +
        "    \"pageSize\": { \"type\": \"integer\", \"minimum\": 1, \"maximum\": 500, \"description\": \"Rows per page. Scrolls through all rows when left out.\" },\n" +
        "    " + Data + "\n" +
        "  }\n" +
        "}";

    public const string Stats =
        "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"title\": { \"type\": \"string\" },\n" +
        "    \"stats\": {\n" +
        "      \"type\": \"array\",\n" +
        "      \"minItems\": 1,\n" +
        "      \"maxItems\": 4,\n" +
        "      \"items\": {\n" +
        "        \"type\": \"object\",\n" +
        "        \"properties\": {\n" +
        "          \"label\": { \"type\": \"string\" },\n" +
        "          \"value\": { \"type\": \"number\" },\n" +
        "          \"unit\": { \"type\": \"string\" },\n" +
        "          \"format\": { \"type\": \"string\", \"description\": \"A .NET number format such as N0 or P1. Large values are shortened (1.2M) without it.\" },\n" +
        "          \"delta\": { \"type\": \"number\", \"description\": \"The change as a fraction: 0.042 is +4.2%.\" },\n" +
        "          \"deltaLabel\": { \"type\": \"string\", \"description\": \"What the change compares with, such as 'vs last month'.\" },\n" +
        "          \"tone\": " + Tone + "\n" +
        "        },\n" +
        "        \"required\": [\"label\", \"value\"]\n" +
        "      }\n" +
        "    }\n" +
        "  },\n" +
        "  \"required\": [\"stats\"]\n" +
        "}";

    public const string Timeline =
        "{\n" +
        "  \"type\": \"object\",\n" +
        "  \"properties\": {\n" +
        "    \"title\": { \"type\": \"string\" },\n" +
        "    \"items\": {\n" +
        "      \"type\": \"array\",\n" +
        "      \"minItems\": 1,\n" +
        "      \"maxItems\": 50,\n" +
        "      \"items\": {\n" +
        "        \"type\": \"object\",\n" +
        "        \"properties\": {\n" +
        "          \"date\": { \"type\": \"string\", \"description\": \"ISO 8601: 2026-03-01 or 2026-03-01T14:30:00Z.\" },\n" +
        "          \"title\": { \"type\": \"string\" },\n" +
        "          \"detail\": { \"type\": \"string\" },\n" +
        "          \"tone\": " + Tone + "\n" +
        "        },\n" +
        "        \"required\": [\"date\", \"title\"]\n" +
        "      }\n" +
        "    }\n" +
        "  },\n" +
        "  \"required\": [\"items\"]\n" +
        "}";
}
