namespace Ecierge.Uno.Navigation;

using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// What the history of a browser asks of the application when the user moves in it.
/// </summary>
internal interface IHistoryNavigation
{
    /// <summary>
    /// Shows the page of an entry of the journal. The journal is changed only by <paramref name="onShown"/>. The
    /// navigations that are still under way are given up.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="mode">Whether the user went back or forward.</param>
    /// <param name="onShown">
    /// Moves the journal to the entry, and says whether the journal still has it. It runs when the page is shown and
    /// before the change of the route is announced, so that whoever listens to the change finds the journal at the page
    /// that is shown.
    /// </param>
    /// <param name="onSuperseded">
    /// Runs when a later move in the history gives this one up before its page is shown, and before that move does
    /// anything.
    /// </param>
    /// <returns><see langword="true"/> if the page is shown.</returns>
    ValueTask<bool> ShowEntryAsync(JournalEntry entry, NavigationMode mode, Func<bool> onShown, Action onSuperseded);

    /// <summary>
    /// Opens the page of a route that the application did not record. The journal starts anew from the page, because
    /// the browser moved to a position that the journal knows nothing about. The navigations that are still under way
    /// are given up.
    /// </summary>
    /// <param name="routePath">The text of the route.</param>
    /// <param name="onSuperseded">
    /// Runs when a later move in the history gives this one up before its page is shown, and before that move does
    /// anything.
    /// </param>
    /// <returns><see langword="true"/> if the page is shown.</returns>
    ValueTask<bool> ShowPathAsync(string routePath, Action onSuperseded);

    /// <summary>
    /// Gets the route of what is shown, as the journal records it.
    /// </summary>
    Routing.Route ShownRoute { get; }

    /// <summary>
    /// Shows a page of the journal again after a move that failed and may have replaced a part of it. The journal is
    /// not changed.
    /// </summary>
    /// <param name="route">The route of the page.</param>
    /// <returns><see langword="true"/> if the page is shown.</returns>
    ValueTask<bool> RestoreAsync(Routing.Route route);

    /// <summary>
    /// Gives up the navigations that are under way, because the user moved to an address that shows no page.
    /// </summary>
    /// <returns>A task that completes when they are given up.</returns>
    ValueTask GiveUpAsync();
}

/// <summary>
/// Shows the pages through the root navigator of the window.
/// </summary>
internal sealed class RootHistoryNavigation(Navigator root) : IHistoryNavigation
{
    public async ValueTask<bool> ShowEntryAsync(JournalEntry entry, NavigationMode mode, Func<bool> onShown, Action onSuperseded)
     => (await root.RunAsNavigationAsync(HistoryMode.Skip, mode, async navigation =>
        {
            var response = await ShowAsync(navigation, entry.Route, HistoryMode.Skip, mode, onSuperseded);
            // The entry can be dropped while its page is shown, so the page is recorded as a new one then
            if (response.Success && !onShown()) navigation.RecordShownRoute();
            return response;
        }, supersedes: true)).Success;

    public async ValueTask<bool> ShowPathAsync(string routePath, Action onSuperseded)
    {
        if (!root.TryResolveRoute(routePath, null, out var resolved, out _))
        {
            await GiveUpAsync();
            return false;
        }

        // The entries of the journal stand for the entries of the browser at known distances, which the entry of an
        // unknown address breaks, so the journal starts again with the page of the address. The reset is a navigation of
        // its own, because the address may name the page that is shown already, which starts no navigation
        var route = DeepLinkExtensions.WithShownHandles(resolved.Route, root.ActualRoute, root.ServiceProvider);
        return (await root.RunAsNavigationAsync(
            HistoryMode.Reset,
            NavigationMode.New,
            navigation => ShowAsync(navigation, route, HistoryMode.Reset, NavigationMode.New, onSuperseded),
            supersedes: true)).Success;
    }

    public Routing.Route ShownRoute
     => root.ServiceProvider.GetRequiredService<IOptions<NavigationOptions>>().Value.DialogsInHistory
        ? root.ActualRoute
        : root.ActualRoute.WithoutDialog();

    public async ValueTask<bool> RestoreAsync(Routing.Route route)
     => (await root.NavigateToAsync(this, route, HistoryMode.Skip, NavigationMode.Refresh)).Success;

    public async ValueTask GiveUpAsync()
     => await root.RunAsNavigationAsync(
            HistoryMode.Skip,
            NavigationMode.New,
            _ => new(new NavigationSuccessfulResponse(root.ActualRoute, root)),
            supersedes: true);

    private async ValueTask<NavigationResponse> ShowAsync(
        RouteNavigation navigation,
        Routing.Route route,
        HistoryMode historyMode,
        NavigationMode mode,
        Action onSuperseded)
    {
        // The callback runs as soon as a later move starts, while the page of this one may still load
        using var registration = navigation.Superseded.Register(onSuperseded);
        var response = await root.NavigateToAsync(this, route, historyMode, mode);
        return navigation.IsSuperseded ? new NavigationSupersededResponse(route, root) { Mode = mode } : response;
    }
}
