namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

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
    private static readonly ConditionalWeakTable<Window, Connection> Connections = new();

    /// <summary>
    /// What takes the links of a source for all the windows.
    /// </summary>
    private static readonly ConditionalWeakTable<IDeepLinkSource, DeepLinkReceiver> Receivers = new();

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
        var connection = Reconnect(window);
        if (window?.Content is FrameworkElement content) connection.Removals.Add(content.TrackJournal(root.Journal).Dispose);
        AttachDeepLinks(root, options, logger, connection);
        AttachBrowserHistory(root, options, logger);
        AttachBackButton(root, options, logger, connection.Removals);
    }

    /// <summary>
    /// What connects one window with the system around it. The window keeps it when it gets another root navigator.
    /// </summary>
    private sealed class Connection
    {
        private static int lastNumber;

        /// <summary>
        /// Gets the number of the window. A window that was connected later has a greater one.
        /// </summary>
        public int Number { get; } = Interlocked.Increment(ref lastNumber);

        /// <summary>
        /// Gets the actions that remove what connects the window.
        /// </summary>
        public List<Action> Removals { get; } = new();

        /// <summary>
        /// Removes what connects the window.
        /// </summary>
        public void Remove()
        {
            foreach (var remove in Removals) remove();
            Removals.Clear();
        }
    }

    /// <summary>
    /// Removes what connected the window before, and gives the place for the removals of the new connections, which
    /// are removed when the window has closed.
    /// </summary>
    private static Connection Reconnect(Window? window)
    {
        if (window is null) return new Connection();

        if (Connections.TryGetValue(window, out var connection))
        {
            connection.Remove();
            return connection;
        }

        connection = new Connection();
        Connections.Add(window, connection);
        window.Closed += (_, args) =>
        {
            void Release()
            {
                // Another handler of the event can keep the window open, and an open window keeps its connections
                if (!args.Handled) connection.Remove();
            }

            // After all the handlers of the event, or at once when the thread takes no more work
            if (!window.DispatcherQueue.TryEnqueue(Release)) Release();
        };
        return connection;
    }

    private static void AttachDeepLinks(Navigator root, NavigationOptions options, ILogger logger, Connection connection)
    {
        if (root.ServiceProvider.GetService<IDeepLinkSource>() is not { } source) return;

        var receiver = Receivers.GetValue(source, key => new DeepLinkReceiver(key, logger));
        if (receiver.TakeLaunch() is { } launch && DeepLinkMapper.ToRoutePath(launch, options) is { } path)
        {
            root.ServiceProvider.GetRequiredService<IPendingNavigation>().Set(path);
        }

        connection.Removals.Add(receiver.Connect(root, connection.Number));
    }

    private static void AttachBrowserHistory(Navigator root, NavigationOptions options, ILogger logger)
    {
        if (!options.AddressBarUpdateEnabled) return;
        if (root.ServiceProvider.GetService<IBrowserHistory>() is not { } history) return;

        // The journal of the window holds the handler of the synchronization, so the synchronization lives as long as the window
#pragma warning disable CA2000 // Dispose objects before losing scope
        _ = new BrowserHistorySync(root.Journal, history, options, new RootHistoryNavigation(root), logger);
#pragma warning restore CA2000 // Dispose objects before losing scope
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
