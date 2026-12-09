// Finds the data a spec means: its inline data (capped at ChatDataset.MaxInlineRows) or the dataset its id
// names in a data source.
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Pawtrace.Data;

/// <summary>The data a spec names could not be found or used; the message says why, for people and models.</summary>
public sealed class ChatDataException : Exception
{
    public ChatDataException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>Resolves a spec's data: inline, or by id from an <see cref="IChatDataSource"/>.</summary>
public static class ChatData
{
    /// <summary>Why inline data cannot be used (too many rows), or null when it can.</summary>
    public static string? CheckInline(ChatDataset data) =>
        data is not null && data.RowCount > ChatDataset.MaxInlineRows
            ? string.Format(CultureInfo.InvariantCulture,
                "Inline data has {0:N0} rows; the limit is {1:N0}. Store the rows as a dataset and give its id instead.",
                data.RowCount, ChatDataset.MaxInlineRows)
            : null;

    /// <summary>
    /// The data: <paramref name="inline"/> when given (checked against the inline cap), else the dataset
    /// <paramref name="datasetId"/> from <paramref name="source"/>. Throws <see cref="ChatDataException"/>
    /// with the reason when there is none, it is unknown, too large inline or failed to load.
    /// </summary>
    public static async Task<ChatDataset> ResolveAsync(string? datasetId, ChatDataset? inline, IChatDataSource? source, CancellationToken ct = default)
    {
        if (inline is not null)
        {
            if (!string.IsNullOrWhiteSpace(datasetId))
            {
                throw new ChatDataException("Give either \"dataset\" (an id) or inline \"data\", not both.");
            }

            return CheckInline(inline) is { } problem ? throw new ChatDataException(problem) : inline;
        }

        if (string.IsNullOrWhiteSpace(datasetId))
        {
            throw new ChatDataException("No data: give \"dataset\" (the id of a dataset) or inline \"data\" (up to " +
                ChatDataset.MaxInlineRows.ToString(CultureInfo.InvariantCulture) + " rows).");
        }

        if (source is null)
        {
            throw new ChatDataException($"Dataset \"{datasetId}\" cannot be loaded here: no data source is configured.");
        }

        try
        {
            return await source.GetAsync(datasetId!, ct).ConfigureAwait(false);
        }
        catch (ChatDatasetNotFoundException ex)
        {
            throw new ChatDataException(ex.Message, ex);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not ChatDataException)
        {
            throw new ChatDataException($"Dataset \"{datasetId}\" could not be loaded: {ex.Message}", ex);
        }
    }
}
