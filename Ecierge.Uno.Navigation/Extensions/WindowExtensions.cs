namespace Ecierge.Uno.Navigation;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.UI;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;

public static partial class WindowExtensions
{
    /// <summary>
    /// Puts the shell into the window and opens the first page: the page that <paramref name="initialNavigate"/> opens,
    /// or else the page that a link asked for, or else the default page of the application.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="serviceProvider"/> is <see langword="null"/>, or the default page needs data.
    /// </exception>
    /// <exception cref="ArgumentException">A default page below the default page needs data.</exception>
    /// <exception cref="ViewMapNotFoundException">The shell has no view map.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <see cref="NavigationOptions.JournalCapacity"/> is less than one.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// A required service is not registered, or no navigator is registered for the navigation root.
    /// </exception>
    public static async Task NavigateAsync<TShell>(
        [NotNull] this Window window,
        IServiceProvider serviceProvider,
        Func<IServiceProvider, Navigator, Task>? initialNavigate = null,
        Func<TShell, ContentControl>? getNavigationRoot = null)
    where TShell : Control
    {
        serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));

        var appRoot = serviceProvider.GetRequiredService<TShell>();
        window.Content = appRoot;

        bool requiresDelayedActivation = false;
        // TODO: Implement schema activation check
#if WINDOWS10_0_17763_0_OR_GREATER || DESKTOP
        requiresDelayedActivation = Activation.GetProtocolActivationUri() is Uri;
#endif
        var hostLifetime = serviceProvider.GetRequiredService<IHostApplicationLifetime>();
        if (!requiresDelayedActivation) window.Activate();
        else await Task.Run(() => hostLifetime.ApplicationStarted.WaitHandle.WaitOne());

        Control navRoot = default!;
        if (getNavigationRoot is not null)
            navRoot = getNavigationRoot(appRoot);
        else
            navRoot = appRoot;
        var viewRegistry = serviceProvider.GetRequiredService<IViewRegistry>();
        var viewMap = viewRegistry[typeof(TShell)];
        var rootSegment = serviceProvider.GetRequiredService<IRouteRegistry>().RootSegment;
        rootSegment = new NameSegment(Qualifiers.Root, viewMap, isDefault: true, nested: rootSegment.Nested);
#pragma warning disable CA2000 // Dispose objects before losing scope
        var navigationScope = new NavigationScope(serviceProvider.CreateScope(), window, rootSegment, navRoot);
#pragma warning restore CA2000 // Dispose objects before losing scope
        navRoot.AttachRootNavigationRegion(navigationScope);

        // Activate the window after the application has started
        hostLifetime.ApplicationStarted.Register(() => window.Activate());

        var navigator = navigationScope.ServiceProvider.GetRequiredService<Navigator>();
        Navigation.SetRootNavigator(window.Content!, navigator);

        // Before the first navigation, so that the first page is recorded in the history of the browser and the link
        // that started the application waits for the code that opens the first page
        WindowIntegration.Attach(navigator);
        if (initialNavigate is not null)
        {
            await initialNavigate.Invoke(navigationScope.ServiceProvider, navigator).ConfigureAwait(true);
            ShowContent();
        }
        else
        {
            // A splash screen shows its content only after its source has loaded, and the navigator of its region waits
            // until the first page is loaded: waiting for the page before the source is set would never end
            var firstPage = OpenFirstPageAsync(navigator, rootSegment, Application.Current);
            ShowContent();
            await firstPage.ConfigureAwait(true);
        }

        void ShowContent()
        {
            if (navRoot is LoadingView loadingView)
            {
                loadingView.Source = new LoadingTask(hostLifetime.ApplicationStarted, navRoot);
            }
        }
    }

    /// <summary>
    /// Opens the page that a link asked for, or the default page of the application when there is no link, the link
    /// names no page or its page cannot be shown, so that the application never starts empty because of a link. A link
    /// that names only a dialog opens it over the default page. A link that going back or forward gave up has not failed,
    /// and what the user went to stays. When a dialog of a link that failed refuses to close, the page under it stays too,
    /// as for any other navigation. A link that fails is logged, and the pages that it opened before it failed do not stay
    /// in the history.
    /// </summary>
    /// <param name="navigator">The root navigator of the window.</param>
    /// <param name="rootSegment">The segment whose default nested segment is the default page.</param>
    /// <param name="initiator">The object that starts the navigation.</param>
    /// <returns>The task that ends when a page is shown.</returns>
    internal static async Task OpenFirstPageAsync(Navigator navigator, RouteSegment rootSegment, object initiator)
    {
        var historyMode = HistoryMode.Push;
        var pending = navigator.ServiceProvider.GetRequiredService<IPendingNavigation>();
        if (pending.Consume() is { } path)
        {
            var logger = navigator.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(WindowExtensions));
            // What became of the default page that the dialog of the link is opened over
            NavigationResponse? below = null;
#pragma warning disable CA1031 // Do not catch general exception types
            try
            {
                // Reading the route creates the data maps of its values, which can fail too
                if (!navigator.TryResolveRoute(path, null, out var resolved, out var error))
                {
                    logger.LogWarning(error, "The application was started with {Path}, which is no page of it", path);
                }
                else
                {
                    var route = resolved.Route;
                    if (route.Segments is [{ IsDialog: true }, ..])
                    {
                        below = await navigator.NavigateDefaultAsync(initiator, rootSegment).ConfigureAwait(true);
                        if (below is NavigationSupersededResponse) return;
                    }

                    // The dialog comes after the default page in the history, and a page takes the place of the first entry
                    var linkMode = below is { Success: true } ? HistoryMode.Push : HistoryMode.Replace;
                    var response = await navigator.NavigateRouteAsync(initiator, route, linkMode).ConfigureAwait(true);
                    if (response is { Success: true } or NavigationSupersededResponse) return;

                    var failed = response as NavigationFailedResponse;
                    logger.LogWarning(
                        failed?.Error,
                        "The page {Path} that the application was started with could not be opened: {Reasons}",
                        path,
                        string.Join("; ", failed?.Errors ?? [])
                    );
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to open the page {Path} that the application was started with", path);
            }
#pragma warning restore CA1031 // Do not catch general exception types

            // The route can fail after it opened its dialog, which must not stay over the default page. A dialog that
            // refuses to close keeps the dialogs around it, which it would leave the tree of the navigators with, and the
            // page under it, so the default page does not ask it again
            if (await Navigator.CloseDialogsAsync(navigator.DialogsBelow()).ConfigureAwait(true) is { } reason)
            {
                logger.LogWarning("The default page is not opened in the place of {Path}: {Reason}", path, reason);
                return;
            }

            // The history has what the link opened before it failed, and nothing may lead back to that
            historyMode = HistoryMode.Reset;
            if (below is not null)
            {
                // The default page was opened already, or could not be
                if (below.Success) navigator.Journal.Record(navigator.ActualRoute, historyMode);
                return;
            }
        }

        await navigator.NavigateDefaultAsync(initiator, rootSegment, historyMode).ConfigureAwait(true);
    }

    /// <summary>
    /// Gets the navigator of the shell that <see cref="NavigateAsync{TShell}"/> has put into the window.
    /// </summary>
    /// <param name="window">The window.</param>
    /// <returns>The root navigator of the window.</returns>
    /// <exception cref="RootNavigationRegionMissingException">
    /// The content of the window is no shell of the navigation.
    /// </exception>
    public static Navigator GetRootNavigator([NotNull] this Window window)
    {
        return Navigation.GetRootNavigator((FrameworkElement)window.Content!);
    }

    public static XamlRoot? GetXamlRoot([NotNull] this Window window) => window.Content?.XamlRoot;
    public static void SetXamlRootTo([NotNull] this Window window, [NotNull] UIElement element) => element.XamlRoot = window.Content?.XamlRoot;
}
