namespace Ecierge.Uno.Navigation;

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.UI;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.UI.Xaml.Controls;

public static partial class WindowExtensions
{
    /// <summary>
    /// Puts the shell into the window and opens the first page: the page that <paramref name="initialNavigate"/> opens,
    /// or else the page that a link asked for, or else the default page of the application.
    /// </summary>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="serviceProvider"/> is <see langword="null"/>.
    /// </exception>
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
#if WINDOWS10_0_17763_0_OR_GREATER
        requiresDelayedActivation = Activation.IsAppInstanceActivationSupported() && Activation.GetProtocolActivationUriWithWindowsRuntime() is Uri;
#elif DESKTOP
        requiresDelayedActivation = Activation.GetProtocolActivationUriFromCommandLineArguments(Environment.GetCommandLineArgs()) is Uri;
#else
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
        ((FrameworkElement)window.Content!).TrackJournal(navigator.Journal);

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
            var firstPage = OpenFirstPageAsync(navigator, rootSegment);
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
    /// Opens the page that a link asked for, or the default page of the application when there is no link or the
    /// link names no page.
    /// </summary>
    private static async Task OpenFirstPageAsync(Navigator navigator, RouteSegment rootSegment)
    {
        var pending = navigator.ServiceProvider.GetRequiredService<IPendingNavigation>();
        if (pending.Consume() is { } path && navigator.TryParseRoute(path, null, out var route))
        {
            var response = await navigator.NavigateRouteAsync(Application.Current, route, HistoryMode.Replace).ConfigureAwait(true);
            if (response.Success) return;
        }

        await navigator.NavigateDefaultAsync(Application.Current, rootSegment).ConfigureAwait(true);
    }

    public static Navigator GetRootNavigator([NotNull] this Window window)
    {
        return Navigation.GetRootNavigator((FrameworkElement)window.Content!);
    }

    public static XamlRoot? GetXamlRoot([NotNull] this Window window) => window.Content?.XamlRoot;
    public static void SetXamlRootTo([NotNull] this Window window, [NotNull] UIElement element) => element.XamlRoot = window.Content?.XamlRoot;
}
