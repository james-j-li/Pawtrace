using System;
using System.Globalization;

namespace Pawtrace;

/// <summary>How the flow writes durations, token counts and results.</summary>
public static class FlowText
{
    /// <summary>"380 ms", "4.6 s", "1 min 3 s".</summary>
    public static string Duration(TimeSpan span)
    {
        var ms = span.TotalMilliseconds;
        if (ms < 0)
        {
            ms = 0;
        }

        if (ms < 1000)
        {
            return Math.Round(ms).ToString("0", CultureInfo.InvariantCulture) + " ms";
        }

        if (ms < 60_000)
        {
            return (ms / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s";
        }

        var minutes = (int)(ms / 60_000);
        var seconds = (int)Math.Round((ms - minutes * 60_000) / 1000);
        return minutes.ToString(CultureInfo.InvariantCulture) + " min " + seconds.ToString(CultureInfo.InvariantCulture) + " s";
    }

    /// <summary>Seconds with one decimal, for the replay clock: "2.4 s".</summary>
    public static string Seconds(double milliseconds) =>
        (Math.Max(0, milliseconds) / 1000).ToString("0.0", CultureInfo.InvariantCulture) + " s";

    /// <summary>"860", "1.2k", "3.4M".</summary>
    public static string Count(long count) => count switch
    {
        < 1000 => count.ToString(CultureInfo.InvariantCulture),
        < 1_000_000 => (count / 1000d).ToString(count < 10_000 ? "0.#" : "0", CultureInfo.InvariantCulture) + "k",
        _ => (count / 1_000_000d).ToString("0.#", CultureInfo.InvariantCulture) + "M",
    };

    /// <summary>The first line of <paramref name="text"/>, cut to <paramref name="max"/> characters.</summary>
    public static string? FirstLine(string? text, int max = 120)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var line = text!.Trim();
        var newline = line.IndexOf('\n');
        if (newline >= 0)
        {
            line = line.Substring(0, newline).TrimEnd();
        }

        return line.Length <= max ? line : line.Substring(0, max - 1).TrimEnd() + "…";
    }
}
