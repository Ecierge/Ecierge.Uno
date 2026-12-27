namespace Ecierge.Uno.Navigation;

using System;
using System.Threading.Tasks;

using Microsoft.UI.Dispatching;

/// <summary>
/// Announces the start and the end of every navigation of a route, wherever it was started from.
/// </summary>
public interface INavigationStatus
{
    /// <summary>
    /// Raised when a route starts to be navigated, before the pages of its segments are created.
    /// </summary>
    event EventHandler<Routing.Route> NavigationStarted;

    /// <summary>
    /// Raised when a route has been navigated or the navigation failed.
    /// </summary>
    /// <remarks>
    /// A navigation that a listener starts is one of its own: the history gets what the ended one showed first.
    /// </remarks>
    event EventHandler<NavigationResponse> NavigationFinished;

    /// <summary>
    /// Raised, after <see cref="NavigationFinished"/>, when the navigation failed or was refused, also when a listener of
    /// <see cref="NavigationFinished"/> throws while it is told of that failure.
    /// </summary>
    /// <remarks>
    /// A listener of <see cref="NavigationFinished"/> that throws when it is told of a navigation that succeeded does not
    /// raise it: the exception reaches the code that started the navigation.
    /// </remarks>
    event EventHandler<NavigationFailedResponse> NavigationFailed;

    /// <summary>
    /// Raised when a navigation waits for an entity that is not loaded, before it creates the pages below the data
    /// segment of the entity. A page that shows progress can follow the task.
    /// </summary>
    event EventHandler<NavigationEntityLoadingEventArgs> EntityLoading;
}

/// <summary>
/// Describes an entity that a navigation waits for.
/// </summary>
public sealed class NavigationEntityLoadingEventArgs : EventArgs
{
    /// <summary>
    /// Describes the load of an entity.
    /// </summary>
    /// <param name="navigator">The navigator that the navigation was started on.</param>
    /// <param name="entity">The handle of the entity.</param>
    /// <param name="task">The task that loads the entity.</param>
    internal NavigationEntityLoadingEventArgs(Navigator navigator, INavigationEntity entity, Task task)
    {
        Navigator = navigator;
        Entity = entity;
        Task = task;
    }

    /// <summary>
    /// Gets the navigator that the navigation was started on.
    /// </summary>
    public Navigator Navigator { get; }

    /// <summary>
    /// Gets the handle of the entity.
    /// </summary>
    public INavigationEntity Entity { get; }

    /// <summary>
    /// Gets the task that loads the entity; it faults if the load fails.
    /// </summary>
    public Task Task { get; }
}

internal class NavigationStatus : INavigationStatus
{
    /// <inheritdoc />
    public event EventHandler<Routing.Route>? NavigationStarted;

    /// <inheritdoc />
    public event EventHandler<NavigationResponse>? NavigationFinished;

    /// <inheritdoc />
    public event EventHandler<NavigationFailedResponse>? NavigationFailed;

    /// <inheritdoc />
    public event EventHandler<NavigationEntityLoadingEventArgs>? EntityLoading;

    /// <summary>
    /// Raises <see cref="EntityLoading"/>.
    /// </summary>
    /// <param name="args">The entity that the navigation waits for.</param>
    public void OnEntityLoading(NavigationEntityLoadingEventArgs args) => EntityLoading?.Invoke(this, args);

    /// <summary>
    /// Raises <see cref="NavigationStarted"/>.
    /// </summary>
    /// <param name="route">The route that starts to be navigated.</param>
    public void OnNavigationStarted(Routing.Route route) => NavigationStarted?.Invoke(this, route);

    /// <summary>
    /// Raises <see cref="NavigationFinished"/> and, after a failure, <see cref="NavigationFailed"/>.
    /// </summary>
    /// <param name="response">The response of the navigation.</param>
    public void OnNavigationCompleted(NavigationResponse response)
    {
        try
        {
            NavigationFinished?.Invoke(this, response);
        }
        finally
        {
            if (response is NavigationFailedResponse failed) NavigationFailed?.Invoke(this, failed);
        }
    }
}

internal static class NavigationStatusExtensions
{
    /// <summary>
    /// Announces the start of a navigation on the thread of the user interface.
    /// </summary>
    /// <param name="navigator">The navigator that the navigation was started on.</param>
    /// <param name="route">The route that starts to be navigated.</param>
    /// <returns>A task that completes when the listeners have heard of it, and fails when one of them fails.</returns>
    public static ValueTask RaiseNavigationStarted(this Navigator navigator, Routing.Route route)
    {
        var status = (NavigationStatus)navigator.NavigationStatus;
        return navigator.RaiseAsync(() => status.OnNavigationStarted(route));
    }


    /// <summary>
    /// Announces on the thread of the user interface that a navigation waits for an entity.
    /// </summary>
    /// <param name="navigator">The navigator that the navigation was started on.</param>
    /// <param name="entity">The handle of the entity.</param>
    /// <param name="task">The task that loads the entity.</param>
    /// <returns>A task that completes when the listeners have heard of it, and fails when one of them fails.</returns>
    public static ValueTask RaiseEntityLoading(this Navigator navigator, INavigationEntity entity, Task task)
    {
        var status = (NavigationStatus)navigator.NavigationStatus;
        var args = new NavigationEntityLoadingEventArgs(navigator, entity, task);
        return navigator.RaiseAsync(() => status.OnEntityLoading(args));
    }

    /// <summary>
    /// Announces the end of a navigation on the thread of the user interface.
    /// </summary>
    /// <param name="navigator">The navigator that the navigation was started on.</param>
    /// <param name="response">The response of the navigation.</param>
    /// <returns>A task that completes when the listeners have heard of it, and fails when one of them fails.</returns>
    public static ValueTask RaiseNavigationCompleted(this Navigator navigator, NavigationResponse response)
    {
        var status = (NavigationStatus)navigator.NavigationStatus;
        return navigator.RaiseAsync(() => status.OnNavigationCompleted(response));
    }

    // Waited for off the thread of the user interface, so that a listener that fails there fails the navigation as it
    // does on the thread: nobody catches an exception that is left on that thread
    private static ValueTask RaiseAsync(this Navigator navigator, Action raise)
    {
        var dispatcher = navigator.Dispatcher;
        if (!dispatcher.HasThreadAccess) return dispatcher.EnqueueAsync(raise, DispatcherQueuePriority.High);

        raise();
        return ValueTask.CompletedTask;
    }
}
