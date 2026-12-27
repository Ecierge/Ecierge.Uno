namespace Ecierge.Uno.Navigation;

using System;
using System.Threading.Tasks;

using Microsoft.UI.Dispatching;

/// <summary>
/// Runs navigation work on the thread of the user interface.
/// </summary>
/// <remarks>
/// <para>
/// The navigators go through this service instead of the <see cref="DispatcherQueue"/> of a control, so that a
/// navigator without a control, such as the navigator of a dialog that is not shown yet or a navigator in a unit
/// test, has a thread to run on. An application gets the service of its window; a test replaces it with one that
/// runs the work at once.
/// </para>
/// </remarks>
public interface INavigationDispatcher
{
    /// <summary>
    /// Gets a value that tells whether the calling code runs on the thread of the dispatcher.
    /// </summary>
    bool HasThreadAccess { get; }

    /// <summary>
    /// Queues the action without waiting for it.
    /// </summary>
    /// <param name="priority">The priority of the action.</param>
    /// <param name="action">The action to run.</param>
    /// <returns><see langword="true"/> if the action was queued, <see langword="false"/> if the dispatcher is closed.</returns>
    bool TryEnqueue(DispatcherQueuePriority priority, Action action);

    /// <summary>
    /// Runs the action on the thread of the dispatcher, at once when the caller is already on it.
    /// </summary>
    /// <param name="action">The action to run.</param>
    /// <param name="priority">The priority of the action when it has to be queued.</param>
    /// <returns>A task that completes when the action has run.</returns>
    ValueTask EnqueueAsync(Action action, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal);

    /// <summary>
    /// Runs the function on the thread of the dispatcher, at once when the caller is already on it.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="function">The function to run.</param>
    /// <param name="priority">The priority of the function when it has to be queued.</param>
    /// <returns>A task with the result of the function.</returns>
    ValueTask<T> EnqueueAsync<T>(Func<T> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal);

    /// <summary>
    /// Runs the asynchronous function on the thread of the dispatcher and waits for it.
    /// </summary>
    /// <param name="function">The function to run.</param>
    /// <param name="priority">The priority of the function when it has to be queued.</param>
    /// <returns>A task that completes when the function has completed.</returns>
    ValueTask EnqueueAsync(Func<ValueTask> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal);

    /// <summary>
    /// Runs the asynchronous function on the thread of the dispatcher and waits for its result.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="function">The function to run.</param>
    /// <param name="priority">The priority of the function when it has to be queued.</param>
    /// <returns>A task with the result of the function.</returns>
    ValueTask<T> EnqueueAsync<T>(Func<ValueTask<T>> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal);
}

/// <summary>
/// The dispatcher of a window, backed by its <see cref="DispatcherQueue"/>.
/// </summary>
internal sealed class DispatcherQueueNavigationDispatcher : INavigationDispatcher
{
    private readonly DispatcherQueue queue;

    /// <summary>
    /// Creates the dispatcher of a queue.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="queue"/> is <see langword="null"/>.</exception>
    public DispatcherQueueNavigationDispatcher(DispatcherQueue queue)
     => this.queue = queue ?? throw new ArgumentNullException(nameof(queue));

    /// <inheritdoc />
    public bool HasThreadAccess => queue.HasThreadAccess;

    /// <inheritdoc />
    public bool TryEnqueue(DispatcherQueuePriority priority, Action action)
     => queue.TryEnqueue(priority, () => action());

    /// <inheritdoc />
    public ValueTask EnqueueAsync(Action action, DispatcherQueuePriority priority)
     => queue.EnqueueAsync(action, priority);

    /// <inheritdoc />
    public ValueTask<T> EnqueueAsync<T>(Func<T> function, DispatcherQueuePriority priority)
     => queue.EnqueueAsync(function, priority);

    /// <inheritdoc />
    public ValueTask EnqueueAsync(Func<ValueTask> function, DispatcherQueuePriority priority)
     => queue.EnqueueAsync(function, priority);

    /// <inheritdoc />
    public ValueTask<T> EnqueueAsync<T>(Func<ValueTask<T>> function, DispatcherQueuePriority priority)
     => queue.EnqueueAsync(function, priority);
}
