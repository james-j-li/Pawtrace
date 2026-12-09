using System.Collections.Concurrent;

namespace Pawtrace.Tests;

// Components that load data yield before they start; in the browser that is the one UI thread. Here the
// test runs on one thread too, with its continuations queued to it, so the fake DOM is never touched
// from two threads at once.
internal sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Work, object? State)> _queue = new();

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public static void Run(Func<Task> body)
    {
        var previous = Current;
        var context = new OneThread();
        SetSynchronizationContext(context);
        try
        {
            var task = body();
            task.ContinueWith(_ => context._queue.CompleteAdding(), TaskScheduler.Default);
            foreach (var (work, state) in context._queue.GetConsumingEnumerable())
            {
                work(state);
            }

            task.GetAwaiter().GetResult();
        }
        finally
        {
            SetSynchronizationContext(previous);
        }
    }
}
