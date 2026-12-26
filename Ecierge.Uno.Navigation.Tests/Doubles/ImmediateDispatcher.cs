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
    /// interface. An asynchronous function waits only when it comes from another thread, as one from the thread of the
    /// dispatcher runs at once.
    /// </summary>
    public Task? HoldNextAction { get; set; }

    /// <summary>
    /// Gets or sets what the thread of the user interface does right after the next function with a result that another
    /// thread gives it, before that thread goes on.
    /// </summary>
    public Func<Task>? AfterNextFunction { get; set; }

    public ValueTask EnqueueAsync(Action action,DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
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
        if (!HasThreadAccess && AfterNextFunction is not null) return RunOnThread(() => new ValueTask<T>(function()));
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

    private async Task WaitForHoldAsync()
    {
        if (HoldNextAction is not { } hold) return;

        HoldNextAction = null;
        await hold;
    }

    private async ValueTask RunOnThread(Func<ValueTask> function)
    {
        await WaitForHoldAsync();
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
        // Taken before the function runs, so that one that the function sets is for the next one
        var after = AfterNextFunction;
        AfterNextFunction = null;
        await WaitForHoldAsync();
        HasThreadAccess = true;
        try
        {
            var result = await function();
            if (after is not null) await after();
            return result;
        }
        finally
        {
            HasThreadAccess = false;
        }
    }
}
