namespace Ecierge.Uno.Navigation;

using System;
using System.Runtime.CompilerServices;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.UI.Xaml;

using Windows.UI.Core;

/// <summary>
/// Connects the root navigator of a window with the system around it: the links that open the application, the history
/// of the browser and the back button of the system. The content of the window is told whether it can go back or forward.
/// </summary>
internal static class WindowIntegration
{
    /// <summary>
    /// How to remove what connects a window with the system around it. The sources of the system are one for the whole
    /// process, so a handler that stays when a window gets another root navigator, or is closed, would keep that
    /// navigation alive and drive it.
    /// </summary>
    private static readonly ConditionalWeakTable<Window, List<Action>> Connections = new();

    /// <summary>
    /// The sources whose launch link was taken, so that it is opened once whatever the number of windows.
    /// </summary>
    private static readonly ConditionalWeakTable<IDeepLinkSource, Uri> TakenLaunches = new();

    /// <summary>
    /// Connects the window. It runs before the first navigation, so that the first page is already recorded in the
    /// history of the browser and the link that started the application waits for the code that opens the first page.
    /// </summary>
    /// <param name="root">The root navigator of the window.</param>
    public static void Attach(Navigator root)
    {
        var services = root.ServiceProvider;
        var options = services.GetRequiredService<IOptions<NavigationOptions>>().Value;
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger("Ecierge.Uno.Navigation.SystemIntegration");
        var window = services.GetInstance<Window>();
        var removals = Reconnect(window);
        if (window?.Content is FrameworkElement content) removals.Add(content.TrackJournal(root.Journal).Dispose);
        AttachDeepLinks(root, options, logger, removals);
        AttachBackButton(root, options, logger, removals);
    }

    /// <summary>
    /// Removes what connected the window before, and gives the place for the removals of the new connections, which
    /// are removed when the window has closed.
    /// </summary>
    private static List<Action> Reconnect(Window? window)
    {
        var removals = new List<Action>();
        if (window is null) return removals;

        if (Connections.TryGetValue(window, out var previous)) Disconnect(previous);
        else window.Closed += (_, args) =>
        {
            void Release()
            {
                // Another handler of the event can keep the window open, and an open window keeps its connections
                if (!args.Handled && Connections.TryGetValue(window, out var current)) Disconnect(current);
            }

            // After all the handlers of the event, or at once when the thread takes no more work
            if (!window.DispatcherQueue.TryEnqueue(Release)) Release();
        };
        Connections.AddOrUpdate(window, removals);
        return removals;
    }

    private static void Disconnect(List<Action> removals)
    {
        foreach (var remove in removals) remove();
        removals.Clear();
    }

    private static void AttachDeepLinks(Navigator root, NavigationOptions options, ILogger logger, List<Action> removals)
    {
        if (root.ServiceProvider.GetService<IDeepLinkSource>() is not { } source) return;

        if (source.LaunchUri is { } launch && TakenLaunches.TryAdd(source, launch) && DeepLinkMapper.ToRoutePath(launch, options) is { } path)
        {
            root.ServiceProvider.GetRequiredService<IPendingNavigation>().Set(path);
        }

        async void OnReceived(object? sender, Uri link)
        {
#pragma warning disable CA1031 // Do not catch general exception types
            try
            {
                var response = await root.NavigateToLinkAsync(source, link).ConfigureAwait(true);
                if (!response.Success)
                    logger.LogWarning("The link {Link} could not be opened", link);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to open the link {Link}", link);
            }
#pragma warning restore CA1031 // Do not catch general exception types
        }

        source.Received += OnReceived;
        removals.Add(() => source.Received -= OnReceived);
    }

    private static void AttachBackButton(Navigator root, NavigationOptions options, ILogger logger, List<Action> removals)
    {
        // The browser has its own back button, and the history of the browser is the business of its own service
        if (OperatingSystem.IsBrowser()) return;
        if (!options.UseNativeBackButton) return;

        async void OnBackRequested(object? sender, BackRequestedEventArgs e)
        {
            if (e.Handled || !root.Journal.CanGoBack) return;

            e.Handled = true;
#pragma warning disable CA1031 // Do not catch general exception types
            try
            {
                await root.GoBackAsync(root).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to go back");
            }
#pragma warning restore CA1031 // Do not catch general exception types
        }

        void Listen(bool listen)
        {
#pragma warning disable CA1031 // Do not catch general exception types
            try
            {
                var manager = SystemNavigationManager.GetForCurrentView();
                if (listen) manager.BackRequested += OnBackRequested;
                else manager.BackRequested -= OnBackRequested;
            }
            catch (Exception ex)
            {
                // Some platforms have no system back button for the window
                logger.LogWarning(ex, "The back button of the system is not available");
            }
#pragma warning restore CA1031 // Do not catch general exception types
        }

#pragma warning disable CA2000 // Dispose objects before losing scope
        var subscription = new BackButtonSubscription(root.Journal, root.Dispatcher, Listen);
#pragma warning restore CA2000 // Dispose objects before losing scope
        removals.Add(subscription.Dispose);
    }
}
