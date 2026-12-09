// The data a view in a chat reply draws: typed columns of equal length, referenced by id. The model
// names a dataset and its columns; the rows come from the app (IChatDataSource), so a reply can chart a
// million points the model never sees. Small data may come inline in a spec (up to MaxInlineRows).
using System;
using System.Collections.Generic;
using System.Linq;

namespace Pawtrace.Data;

/// <summary>A table of typed columns (<see cref="ChatColumn"/>) of equal length, with an id.</summary>
public sealed class ChatDataset
{
    /// <summary>The most rows a spec may carry inline; more must come from a data source, by id.</summary>
    public const int MaxInlineRows = 500;

    /// <summary>The id given to data that came inline in a spec.</summary>
    public const string InlineId = "inline";

    private readonly Dictionary<string, ChatColumn> _byName;

    public ChatDataset(string id, IEnumerable<ChatColumn> columns, string? title = null)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("A dataset needs an id.", nameof(id));
        }

        Id = id;
        Title = string.IsNullOrWhiteSpace(title) ? null : title;
        Columns = (columns ?? throw new ArgumentNullException(nameof(columns))).ToArray();
        _byName = new Dictionary<string, ChatColumn>(StringComparer.Ordinal);
        foreach (var column in Columns)
        {
            if (column is null)
            {
                throw new ArgumentException("A column is null.", nameof(columns));
            }

            if (_byName.ContainsKey(column.Name))
            {
                throw new ArgumentException($"Two columns are named \"{column.Name}\".", nameof(columns));
            }

            _byName[column.Name] = column;
        }

        RowCount = Columns.Count == 0 ? 0 : Columns[0].Length;
        if (Columns.FirstOrDefault(c => c.Length != RowCount) is { } odd)
        {
            throw new ArgumentException($"Column \"{odd.Name}\" has {odd.Length} values; \"{Columns[0].Name}\" has {RowCount}. Every column needs one value per row.", nameof(columns));
        }
    }

    /// <summary>The id specs name it by ("orders").</summary>
    public string Id { get; }

    /// <summary>What it is, for people ("Orders, 2026"). Optional.</summary>
    public string? Title { get; }

    public IReadOnlyList<ChatColumn> Columns { get; }

    public int RowCount { get; }

    /// <summary>Came inline in a spec rather than from a data source.</summary>
    public bool IsInline => Id == InlineId;

    /// <summary>The column named <paramref name="name"/>, or null.</summary>
    public ChatColumn? Column(string name) => name is not null && _byName.TryGetValue(name, out var c) ? c : null;

    /// <summary>Whether it has a column named <paramref name="name"/>.</summary>
    public bool HasColumn(string name) => Column(name) is not null;

    /// <summary>The columns as "name (type)", for messages: "region (text), revenue (number)".</summary>
    public string Describe() => string.Join(", ", Columns.Select(c => c.Name + " (" + ChatColumn.TypeName(c.Type) + ")"));

    /// <summary>The data as CSV (RFC 4180), up to <paramref name="maxRows"/> rows; see <see cref="ChatCsv"/>.</summary>
    public ChatCsvResult ToCsv(IReadOnlyList<string>? columns = null, int maxRows = ChatCsv.DefaultMaxRows) =>
        ChatCsv.Write(this, columns, null, maxRows);
}
