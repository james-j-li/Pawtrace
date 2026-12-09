// A server-sent-events reader (the WHATWG "text/event-stream" format): reads a byte stream as it
// arrives and yields each event's data. "data:" lines make up an event (joined with "\n"), a blank line
// ends it, lines starting with ":" are comments (keep-alives), "event:", "id:" and "retry:" are read
// and ignored. Line ends may be "\n", "\r\n" or "\r". Works on netstandard2.1 and in NetWasm.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace Pawtrace.AgUi;

internal static class SseReader
{
    public static async IAsyncEnumerable<string> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct)
    {
        var decoder = new UTF8Encoding(false).GetDecoder();
        var bytes = new byte[8192];
        var chars = new char[Encoding.UTF8.GetMaxCharCount(bytes.Length)];
        var line = new StringBuilder();
        var data = new StringBuilder();
        var hasData = false;
        var lastWasCr = false;
        var first = true;

        while (true)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(0, bytes.Length), ct).ConfigureAwait(false);
            var count = read == 0 ? decoder.GetChars(bytes, 0, 0, chars, 0, flush: true) : decoder.GetChars(bytes, 0, read, chars, 0, flush: false);
            var events = new List<string>();
            for (var i = 0; i < count; i++)
            {
                var c = chars[i];
                if (first)
                {
                    first = false;
                    if (c == '﻿')
                    {
                        continue;
                    }
                }

                if (c == '\n' && lastWasCr)
                {
                    lastWasCr = false;
                    continue;
                }

                lastWasCr = c == '\r';
                if (c is '\n' or '\r')
                {
                    if (Line(line.ToString(), data, ref hasData) is { } completed)
                    {
                        events.Add(completed);
                    }

                    line.Clear();
                }
                else
                {
                    line.Append(c);
                }
            }

            foreach (var e in events)
            {
                yield return e;
            }

            if (read == 0)
            {
                // The stream ended: an event without its blank line still counts.
                if (line.Length > 0)
                {
                    Line(line.ToString(), data, ref hasData);
                }

                if (hasData)
                {
                    yield return data.ToString();
                }

                yield break;
            }
        }
    }

    // One line; returns an event's data when the line is blank and ends one.
    private static string? Line(string line, StringBuilder data, ref bool hasData)
    {
        if (line.Length == 0)
        {
            if (!hasData)
            {
                return null;
            }

            var e = data.ToString();
            data.Clear();
            hasData = false;
            return e;
        }

        if (line[0] == ':')
        {
            return null;
        }

        var colon = line.IndexOf(':');
        var field = colon < 0 ? line : line.Substring(0, colon);
        if (field != "data")
        {
            return null;
        }

        var value = colon < 0 ? "" : line.Substring(colon + 1);
        if (value.Length > 0 && value[0] == ' ')
        {
            value = value.Substring(1);
        }

        if (hasData)
        {
            data.Append('\n');
        }

        data.Append(value);
        hasData = true;
        return null;
    }
}
