namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// Takes the links of one source for all the windows of the application, and opens each in the windows that
/// <see cref="IDeepLinkTargetSelector"/> chooses.
/// </summary>
/// <remarks>
/// The source is one for the whole process, so one handler for every window would open a link as many times as there are
/// windows.
/// </remarks>
internal sealed class DeepLinkReceiver
{
    private readonly IDeepLinkSource source;
    private readonly ILogger logger;
    private readonly object gate = new();

    /// <summary>
    /// The root navigators of the windows by the number of the window, so that a window that gets another root navigator
    /// keeps its place among the others.
    /// </summary>
    private readonly SortedList<int, Navigator> windows = new();

    private bool isLaunchTaken;

    /// <summary>
    /// Creates the receiver of a source. It listens to the source while a window is connected.
    /// </summary>
    /// <param name="source">The source of the links.</param>
    /// <param name="logger">The log of the links that could not be opened.</param>
    public DeepLinkReceiver(IDeepLinkSource source, ILogger logger)
    {
        this.source = source;
        this.logger = logger;
    }

    /// <summary>
    /// Takes the link that started the application, so that it is opened once whatever the number of windows.
    /// </summary>
    /// <returns>The link, or <see langword="null"/> if there is none or it was taken.</returns>
    public Uri? TakeLaunch()
    {
        lock (gate)
        {
            if (isLaunchTaken || source.LaunchUri is not { } launch) return null;

            isLaunchTaken = true;
            return launch;
        }
    }

    /// <summary>
    /// Adds a window to those that may open a link.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="window">The number of the window. A window that was connected later has a greater one.</param>
    /// <returns>The action that removes the window.</returns>
    public Action Connect(Navigator root, int window)
    {
        lock (gate)
        {
            if (windows.Count == 0) source.Received += OnReceived;
            windows[window] = root;
        }

        return () => Disconnect(root, window);
    }

    private void Disconnect(Navigator root, int window)
    {
        lock (gate)
        {
            if (!windows.TryGetValue(window, out var current) || !ReferenceEquals(current, root)) return;

            windows.Remove(window);
            if (windows.Count == 0) source.Received -= OnReceived;
        }
    }

#pragma warning disable CA1031 // Do not catch general exception types
    private async void OnReceived(object? sender, Uri link)
    {
        try
        {
            Navigator[] roots;
            lock (gate)
            {
                roots = [.. windows.Values];
            }

            if (roots.Length == 0) return;

            var selector = roots[0].ServiceProvider.GetRequiredService<IDeepLinkTargetSelector>();
            await Task.WhenAll(selector.Select(link, roots).Select(root => OpenAsync(root, link))).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to choose the window for the link {Link}", link.WithoutSecrets());
        }
    }

    private bool IsConnected(Navigator root)
    {
        lock (gate)
        {
            return windows.ContainsValue(root);
        }
    }

    /// <summary>
    /// Opens the link in one window, on the thread of that window: the source raises the link on any thread, and the
    /// navigation closes dialogs and uses the controls of the pages. Its failure does not keep the other windows from
    /// opening the link. A window that is closed or gets another root navigator while the link waits for the thread
    /// does not open it, as the navigator that was chosen drives pages that are gone.
    /// </summary>
    private async Task OpenAsync(Navigator root, Uri link)
    {
        try
        {
            var response = await root.Dispatcher.EnqueueAsync(async ValueTask<NavigationResponse?> () =>
                IsConnected(root) ? await root.NavigateToLinkAsync(source, link).ConfigureAwait(true) : null
            ).ConfigureAwait(true);
            switch (response)
            {
                // A link that going back or forward gave up has not failed
                case { Success: true } or NavigationSupersededResponse:
                    break;
                // The application has the page of the link, but showing it failed, so the log tells the cause
                case NavigationFailedResponse { Error: { } error and not (InvalidRouteException or SegmentMissingException) }:
                    logger.LogError(error, "Failed to open the link {Link}", link.WithoutSecrets());
                    break;
                default:
                    logger.LogWarning("The link {Link} could not be opened", link.WithoutSecrets());
                    break;
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to open the link {Link}", link.WithoutSecrets());
        }
    }
#pragma warning restore CA1031 // Do not catch general exception types
}
