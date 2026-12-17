namespace Ecierge.Uno.Navigation.Tests.Doubles;

using Ecierge.Uno.Navigation;

using Microsoft.UI.Dispatching;

/// <summary>
/// A dispatcher that runs all the work at once on the calling thread, so a test needs no user interface thread.
/// </summary>
internal sealed class ImmediateDispatcher : INavigationDispatcher
{
    /// <summary>
    /// Gets or sets whether the calling code runs on the thread of the dispatcher. A test sets it to
    /// <see langword="false"/> to play code that runs on another thread: the asynchronous functions that are given to the
    /// dispatcher run on its thread, where it is <see langword="true"/> until they end.
    /// </summary>
    public bool HasThreadAccess { get; set; } = true;

    /// <summary>
    /// Gets the exceptions of the queued actions. On the thread of the user interface nobody catches them.
    /// </summary>
    public List<Exception> Unhandled { get; } = new();

    public bool TryEnqueue(DispatcherQueuePriority priority, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Unhandled.Add(ex);
        }

        return true;
    }

    /// <summary>
    /// Gets or sets a task that the next action waits for, like work that waits in the queue of the thread of the user
    /// interface.
    /// </summary>
    public Task? HoldNextAction { get; set; }

    public ValueTask EnqueueAsync(Action action, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (HoldNextAction is { } hold)
        {
            HoldNextAction = null;
            return new(RunAfter(hold, action));
        }

        action();
        return ValueTask.CompletedTask;
    }

    private static async Task RunAfter(Task hold, Action action)
    {
        await hold;
        action();
    }

    public ValueTask<T> EnqueueAsync<T>(Func<T> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (HoldNextAction is not { } hold) return ValueTask.FromResult(function());

        HoldNextAction = null;
        return new(RunAfter(hold, function));
    }

    private static async Task<T> RunAfter<T>(Task hold, Func<T> function)
    {
        await hold;
        return function();
    }

    public ValueTask EnqueueAsync(Func<ValueTask> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
     => HasThreadAccess ? function() : RunOnThread(function);

    private async ValueTask RunOnThread(Func<ValueTask> function)
    {
        HasThreadAccess = true;
        try
        {
            await function();
        }
        finally
        {
            HasThreadAccess = false;
        }
    }

    public ValueTask<T> EnqueueAsync<T>(Func<ValueTask<T>> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
     => HasThreadAccess ? function() : RunOnThread(function);

    private async ValueTask<T> RunOnThread<T>(Func<ValueTask<T>> function)
    {
        HasThreadAccess = true;
        try
        {
            return await function();
        }
        finally
        {
            HasThreadAccess = false;
        }
    }
}
