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
    /// Shows the page of an entry of the journal and moves the journal to the entry, unless a later move in the
    /// history gave this one up by then. The navigations that are still under way are given up.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="mode">Whether the user went back or forward.</param>
    /// <param name="onMoved">
    /// Announces the move of the journal with <see cref="NavigationJournal.Announce"/>. It runs after the journal has
    /// moved and before the change of the route is announced, so that whoever listens to the change finds the journal
    /// at the page that is shown. The argument is <see langword="null"/> if there is nothing to announce: the journal
    /// was at the entry already, or it dropped the entry while the page was shown, and the page is recorded as a new
    /// one then.
    /// </param>
    /// <param name="onSuperseded">
    /// Runs once when a later move in the history gives this one up before the journal has moved, and before that move
    /// does anything.
    /// </param>
    /// <returns>
    /// Whether the page is shown, could not be shown, or was given up for a later navigation. A navigation that is no move
    /// in the history gives the page up without <paramref name="onSuperseded"/>.
    /// </returns>
    ValueTask<ShowOutcome> ShowEntryAsync(
        JournalEntry entry,
        NavigationMode mode,
        Action<JournalChangedEventArgs?> onMoved,
        Action onSuperseded
    );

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
    /// <returns>
    /// Whether the page is shown, could not be shown, or was given up for a later navigation. A navigation that is no move
    /// in the history gives the page up without <paramref name="onSuperseded"/>.
    /// </returns>
    ValueTask<ShowOutcome> ShowPathAsync(string routePath, Action onSuperseded);

    /// <summary>
    /// Gets the route of what is shown, as the journal records it.
    /// </summary>
    Routing.Route ShownRoute { get; }

    /// <summary>
    /// Gets the route of what is shown, with an open dialog also when the journal records none.
    /// </summary>
    Routing.Route ActualRoute { get; }

    /// <summary>
    /// Shows a page of the journal again after a move that failed and may have replaced a part of it. The journal is
    /// not changed.
    /// </summary>
    /// <param name="route">The route of the page.</param>
    /// <returns>Whether the page is shown, could not be shown, or was given up for a later navigation.</returns>
    ValueTask<ShowOutcome> RestoreAsync(Routing.Route route);

    /// <summary>
    /// Gives up the navigations that are under way, because the user moved to an address that names no page, and announces
    /// that as a change that failed.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <returns>A task that completes when they are given up.</returns>
    ValueTask GiveUpAsync(Uri address);
}

/// <summary>
/// What became of a page that the history of a browser asked for.
/// </summary>
internal enum ShowOutcome
{
    /// <summary>
    /// The page is shown.
    /// </summary>
    Shown,

    /// <summary>
    /// The page could not be shown.
    /// </summary>
    Failed,

    /// <summary>
    /// A later navigation gave the page up, and what is shown is its business.
    /// </summary>
    Superseded
}

/// <summary>
/// Shows the pages through the root navigator of the window.
/// </summary>
internal sealed class RootHistoryNavigation(Navigator root) : IHistoryNavigation
{
    private static ShowOutcome OutcomeOf(NavigationResponse response)
     => response switch
        {
            { Success: true } => ShowOutcome.Shown,
            NavigationSupersededResponse => ShowOutcome.Superseded,
            _ => ShowOutcome.Failed
        };

    /// <inheritdoc />
    public async ValueTask<ShowOutcome> ShowEntryAsync(
        JournalEntry entry,
        NavigationMode mode,
        Action<JournalChangedEventArgs?> onMoved,
        Action onSuperseded
    )
     => OutcomeOf(await root.GoToEntryAsync(this, entry, mode, onMoved, onSuperseded));

    /// <inheritdoc />
    public async ValueTask<ShowOutcome> ShowPathAsync(string routePath, Action onSuperseded)
    {
        // The entries of the journal stand for the entries of the browser at known distances, which the entry of an
        // unknown address breaks, so the journal starts again with the page of the address. The reset is a navigation of
        // its own, because the address may name the page that is shown already, which starts no navigation. The address
        // is read inside it, so that the navigations under way are given up also when it cannot be read
        return OutcomeOf(await root.RunAsNavigationAsync(
            HistoryMode.Reset,
            NavigationMode.New,
            async navigation =>
            {
                // The callback runs as soon as a later move starts, while the page of this one may still load
                using var registration = navigation.Superseded.Register(onSuperseded);
                if (!root.TryResolveRoute(routePath, null, out var resolved, out var error))
                    return new NavigationFailedResponse(root.ActualRoute, root) { Error = error, Errors = [error.Message] };

                var route = DeepLinkExtensions.WithShownHandles(resolved.Route, root);
                var response = await root.NavigateToAsync(this, route, HistoryMode.Reset);
                return navigation.IsSuperseded ? new NavigationSupersededResponse(route, root) : response;
            },
            supersedes: true
        ));
    }

    /// <inheritdoc />
    public Routing.Route ShownRoute
     => root.ServiceProvider.GetRequiredService<IOptions<NavigationOptions>>().Value.DialogsInHistory
        ? root.ActualRoute
        : root.ActualRoute.WithoutDialog();

    /// <inheritdoc />
    public Routing.Route ActualRoute => root.ActualRoute;

    /// <inheritdoc />
    public async ValueTask<ShowOutcome> RestoreAsync(Routing.Route route)
     => OutcomeOf(await root.NavigateToAsync(this, route, HistoryMode.Skip, NavigationMode.Refresh));

    /// <inheritdoc />
    public async ValueTask GiveUpAsync(Uri address)
     => await root.RunAsNavigationAsync(
            HistoryMode.Skip,
            NavigationMode.New,
            _ => new(new NavigationFailedResponse(root.ActualRoute, root)
            {
                Errors = [$"'{address.WithoutSecrets()}' is not an address of a page of the application"]
            }),
            supersedes: true
        );
}
