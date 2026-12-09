// Where datasets come from: IChatDataSource resolves an id to a ChatDataset (from memory, a server, a
// database), asynchronously, so a view shows a loading state while a large set arrives.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Pawtrace.Data;

/// <summary>Resolves the dataset ids that view specs name.</summary>
public interface IChatDataSource
{
    /// <summary>
    /// The dataset with this id. Throws <see cref="ChatDatasetNotFoundException"/> when there is none;
    /// other exceptions (a network error) are shown as the view's error.
    /// </summary>
    Task<ChatDataset> GetAsync(string id, CancellationToken ct);
}

/// <summary>No dataset has the id a spec names.</summary>
public sealed class ChatDatasetNotFoundException : KeyNotFoundException
{
    public ChatDatasetNotFoundException(string id, IReadOnlyList<string>? known = null)
        : base(Describe(id, known))
    {
        Id = id;
        Known = known ?? Array.Empty<string>();
    }

    /// <summary>The id asked for.</summary>
    public string Id { get; }

    /// <summary>The ids the source has, when it can say; else empty.</summary>
    public IReadOnlyList<string> Known { get; }

    private static string Describe(string id, IReadOnlyList<string>? known) =>
        $"Unknown dataset \"{id}\"." + (known is { Count: > 0 } ? " Known datasets: " + string.Join(", ", known) + "." : "");
}

/// <summary>
/// Datasets kept in memory, added as they are or as a factory that runs on the first request (and once:
/// the result is kept). Thread-safe.
/// </summary>
public sealed class InMemoryChatDataSource : IChatDataSource
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Func<CancellationToken, Task<ChatDataset>>> _factories = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<ChatDataset>> _loaded = new(StringComparer.Ordinal);
    private readonly List<string> _order = new();

    /// <summary>The ids, in the order they were added.</summary>
    public IReadOnlyList<string> Ids
    {
        get
        {
            lock (_gate)
            {
                return _order.ToArray();
            }
        }
    }

    /// <summary>Adds (or replaces) a dataset under its own id.</summary>
    public InMemoryChatDataSource Add(ChatDataset dataset)
    {
        if (dataset is null)
        {
            throw new ArgumentNullException(nameof(dataset));
        }

        lock (_gate)
        {
            Remember(dataset.Id);
            _factories.Remove(dataset.Id);
            _loaded[dataset.Id] = Task.FromResult(dataset);
        }

        return this;
    }

    /// <summary>
    /// Adds (or replaces) a dataset made on the first request: a large set that should not be built
    /// before anyone asks for it. A factory that fails is tried again on the next request.
    /// </summary>
    public InMemoryChatDataSource Add(string id, Func<CancellationToken, Task<ChatDataset>> factory)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new ArgumentException("A dataset needs an id.", nameof(id));
        }

        lock (_gate)
        {
            Remember(id);
            _loaded.Remove(id);
            _factories[id] = factory ?? throw new ArgumentNullException(nameof(factory));
        }

        return this;
    }

    /// <summary>Whether a dataset with this id was added.</summary>
    public bool Contains(string id)
    {
        lock (_gate)
        {
            return id is not null && (_loaded.ContainsKey(id) || _factories.ContainsKey(id));
        }
    }

    /// <summary>Removes a dataset; false when there was none.</summary>
    public bool Remove(string id)
    {
        lock (_gate)
        {
            _order.Remove(id);
            return _loaded.Remove(id) | _factories.Remove(id);
        }
    }

    public Task<ChatDataset> GetAsync(string id, CancellationToken ct)
    {
        Task<ChatDataset> task;
        lock (_gate)
        {
            if (id is not null && _loaded.TryGetValue(id, out var loaded) && !loaded.IsFaulted && !loaded.IsCanceled)
            {
                return loaded;
            }

            if (id is null || !_factories.TryGetValue(id, out var factory))
            {
                return Task.FromException<ChatDataset>(new ChatDatasetNotFoundException(id ?? "", _order.ToArray()));
            }

            // The factory runs once for every caller; a caller's cancellation does not cancel it for the others.
            task = Run(id, factory);
            _loaded[id] = task;
        }

        return ct.CanBeCanceled ? WithCancellation(task, ct) : task;
    }

    private static async Task<ChatDataset> Run(string id, Func<CancellationToken, Task<ChatDataset>> factory)
    {
        var dataset = await factory(CancellationToken.None).ConfigureAwait(false);
        if (dataset is null || dataset.Id != id)
        {
            throw new InvalidOperationException($"The factory for dataset \"{id}\" returned " + (dataset is null ? "nothing." : $"dataset \"{dataset.Id}\"."));
        }

        return dataset;
    }

    private static async Task<ChatDataset> WithCancellation(Task<ChatDataset> task, CancellationToken ct)
    {
        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (ct.Register(() => cancelled.TrySetResult(true)))
        {
            if (await Task.WhenAny(task, cancelled.Task).ConfigureAwait(false) != task)
            {
                throw new OperationCanceledException(ct);
            }
        }

        return await task.ConfigureAwait(false);
    }

    private void Remember(string id)
    {
        if (!_order.Contains(id))
        {
            _order.Add(id);
        }
    }
}
