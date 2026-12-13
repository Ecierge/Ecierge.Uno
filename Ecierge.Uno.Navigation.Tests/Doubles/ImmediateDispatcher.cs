namespace Ecierge.Uno.Navigation.Tests.Doubles;

using Ecierge.Uno.Navigation;

/// <summary>
/// A dispatcher that runs all the work at once on the calling thread, so a test needs no user interface thread.
/// </summary>
internal sealed class ImmediateDispatcher : INavigationDispatcher
{
    public bool HasThreadAccess => true;

    public bool TryEnqueue(NavigationDispatcherPriority priority, Action action)
    {
        action();
        return true;
    }

    /// <summary>
    /// Gets or sets a task that the next action waits for, like work that waits in the queue of the thread of the user
    /// interface.
    /// </summary>
    public Task? HoldNextAction { get; set; }

    public ValueTask EnqueueAsync(Action action, NavigationDispatcherPriority priority = NavigationDispatcherPriority.Normal)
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

    public ValueTask<T> EnqueueAsync<T>(Func<T> function, NavigationDispatcherPriority priority = NavigationDispatcherPriority.Normal)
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

    public ValueTask EnqueueAsync(Func<ValueTask> function, NavigationDispatcherPriority priority = NavigationDispatcherPriority.Normal)
     => function();

    public ValueTask<T> EnqueueAsync<T>(Func<ValueTask<T>> function, NavigationDispatcherPriority priority = NavigationDispatcherPriority.Normal)
     => function();
}
