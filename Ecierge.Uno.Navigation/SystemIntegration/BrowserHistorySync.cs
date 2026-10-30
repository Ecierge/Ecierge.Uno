namespace Ecierge.Uno.Navigation;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation.Routing;

using Microsoft.Extensions.Logging;

/// <summary>
/// Keeps the history of a browser in step with the journal of the window, in both directions.
/// </summary>
/// <remarks>
/// <para>
/// What the application records, the browser records: a page that is added to the journal is added to the history of
/// the browser, a page that replaces another one replaces its entry, and a move in the journal, such as the Back
/// button of the application, moves the browser as well. Every entry carries a token that names the journal and the
/// entry, so that the browser history is not confused by the entries of an earlier run of the application.
/// </para>
/// <para>
/// When the user moves in the browser, the page of the entry is shown, and the journal follows once the page is
/// shown. An entry that the application did not make, for example after a reload or an address typed by hand, is
/// opened from its address instead. The journal starts anew from it, because the browser stands at a position that
/// the entries of the journal cannot be measured from any more.
/// </para>
/// <para>
/// Until the page of such a move is shown, the browser and the journal are at different places. What the journal
/// records meanwhile waits: when the page cannot be shown, the browser returns first, and when it is shown, the journal
/// has entries that the browser does not, so it starts anew from the page. The same happens when the user moves on
/// before the browser got what waits for it.
/// </para>
/// </remarks>
internal sealed class BrowserHistorySync : IDisposable
{
    private readonly NavigationJournal journal;
    private readonly IBrowserHistory history;
    private readonly NavigationOptions options;
    private readonly IHistoryNavigation navigation;
    private readonly ILogger logger;

    /// <summary>
    /// The number of the last move of the user: an older one has nothing to say about the browser any more.
    /// </summary>
    private int userMoves;
    private int pagesUnderWay;
    private bool isDisposed;

    /// <summary>
    /// The browser already shows an entry when the application starts, and the first page takes its place.
    /// </summary>
    private bool replaceNext = true;

    /// <summary>
    /// The move of the journal that follows the browser, until the synchronization is told of it, so that it is not
    /// written back to the browser. A change that a listener makes meanwhile is written.
    /// </summary>
    private JournalChangedEventArgs? mirrored;

    /// <summary>
    /// The move of the user whose page is being shown, or <see langword="null"/> when the browser and the journal are
    /// at the same place.
    /// </summary>
    private FollowedMove? followed;

    /// <summary>
    /// The browser moves some time after it is asked to, and the journal follows a move of the user some time after it.
    /// What the application writes meanwhile waits: an entry that is added before would be added at the place that the
    /// browser is about to leave.
    /// </summary>
    private readonly Queue<DelayedWrite> delayedWrites = new();
    private string? awaitedToken;
    private int requestedMoves;

    /// <summary>
    /// The browser is at the place that the user moved to, and the journal is not there yet.
    /// </summary>
    /// <param name="Origin">The entry of the journal that the browser returns to when the page cannot be shown.</param>
    /// <param name="Distance">
    /// The number of the entries from the origin to the browser, negative when the user went back, or
    /// <see langword="null"/> when the journal has no entry for the place of the browser.
    /// </param>
    private sealed record FollowedMove(JournalEntry Origin, int? Distance);

    /// <summary>
    /// A change of the browser history that waits for the browser and the journal to be at the same place.
    /// </summary>
    /// <param name="Run">Makes the change.</param>
    /// <param name="ChangesEntries">Whether an entry is added or replaced, and not only the position moves.</param>
    private readonly record struct DelayedWrite(Action Run, bool ChangesEntries);

    /// <summary>
    /// Gets how long the writes wait for the browser to answer a move.
    /// </summary>
    internal TimeSpan MoveTimeout { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Starts to keep the browser history and the journal in step.
    /// </summary>
    /// <param name="journal">The journal of the window.</param>
    /// <param name="history">The history of the browser.</param>
    /// <param name="options">The options, which say where the application is hosted.</param>
    /// <param name="navigation">Shows the pages that the browser history asks for.</param>
    /// <param name="logger">The logger.</param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="journal"/>, <paramref name="history"/>, <paramref name="options"/>,
    /// <paramref name="navigation"/> or <paramref name="logger"/> is <see langword="null"/>.
    /// </exception>
    public BrowserHistorySync(
        NavigationJournal journal,
        IBrowserHistory history,
        NavigationOptions options,
        IHistoryNavigation navigation,
        ILogger logger
    )
    {
        this.journal = journal ?? throw new ArgumentNullException(nameof(journal));
        this.history = history ?? throw new ArgumentNullException(nameof(history));
        this.options = options ?? throw new ArgumentNullException(nameof(options));
        this.navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
        this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
        journal.Changed += OnJournalChanged;
        history.PopState += OnPopState;
    }

    /// <summary>
    /// Stops to keep the browser history and the journal in step.
    /// </summary>
    public void Dispose()
    {
        isDisposed = true;
        journal.Changed -= OnJournalChanged;
        history.PopState -= OnPopState;
        followed = null;
        awaitedToken = null;
        delayedWrites.Clear();
    }

    private string TokenOf(JournalEntry entry)
     => journal.SessionId + ":" + entry.Id.ToString(CultureInfo.InvariantCulture);

    private string PathOf(JournalEntry entry) => BrowserHistoryUrl.Create(entry.RequestedPath ?? entry.Path, options.BasePath);

    private void OnJournalChanged(object? sender, JournalChangedEventArgs e)
    {
        if (ReferenceEquals(e, mirrored))
        {
            mirrored = null;
            FinishFollowing();
            return;
        }

        switch (e.Change)
        {
            case JournalChange.Pushed when e.Entry is { } pushed:
                var replaces = replaceNext;
                replaceNext = false;
                Write(new(
                    () =>
                    {
                        if (replaces)
                            history.Replace(PathOf(pushed), TokenOf(pushed));
                        else
                            history.Push(PathOf(pushed), TokenOf(pushed));
                    },
                    ChangesEntries: true
                ));
                break;
            case JournalChange.Replaced when e.Entry is { } replaced:
                replaceNext = false;
                Write(new(() => history.Replace(PathOf(replaced), TokenOf(replaced)), ChangesEntries: true));
                break;
            case JournalChange.Moved when e.Entry is { } reached:
                var delta = e.Index - e.PreviousIndex;
                // The browser has left the entry that the journal leaves, as when a dialog is closed before the page
                // that the user went back to is shown. It is not moved, only its way back changes
                if (followed is { } move && delayedWrites.Count == 0)
                    followed = new(reached, move.Distance - delta);
                else
                    Write(new(() => Go(delta, TokenOf(reached)), ChangesEntries: false));
                break;
            case JournalChange.Cleared:
                // The browser cannot forget its entries, so the page that follows takes the place of the current one,
                // wherever the browser is
                replaceNext = true;
                if (followed is not null) StopFollowing();
                break;
        }
    }

    private void Write(DelayedWrite write)
    {
        // A page that was loading when the synchronization ended must not move the browser of the next one
        if (isDisposed) return;

        if (awaitedToken is null && followed is null) write.Run();
        else delayedWrites.Enqueue(write);
    }

    /// <summary>
    /// Asks the browser to move. What is written meanwhile waits for its answer. A browser that refuses to move gives no
    /// answer and stays where it is, so the journal starts anew there at once, as after a move that is not answered.
    /// </summary>
    private void Go(int delta, string token)
    {
        awaitedToken = token;
        var move = ++requestedMoves;
#pragma warning disable CA1031 // Do not catch general exception types
        try
        {
            history.Go(delta);
        }
        catch (Exception ex)
        {
            // The caller goes on, as the page that it shows does not depend on the browser
            logger.LogError(ex, "The browser refused to move by {Delta} entries in its history", delta);
            awaitedToken = null;
            RestoreAddress();
            return;
        }
#pragma warning restore CA1031 // Do not catch general exception types
        GiveUpAfterTimeout(move);
    }

    /// <summary>
    /// Takes the answer of the browser to a move that the application asked for.
    /// </summary>
    private bool TryTakeAnswer(string? token)
    {
        if (awaitedToken is null || !string.Equals(token, awaitedToken, StringComparison.Ordinal)) return false;

        awaitedToken = null;
        WriteDelayed();
        return true;
    }

    private void WriteDelayed()
    {
        while (awaitedToken is null && delayedWrites.TryDequeue(out var write)) write.Run();
    }

    /// <summary>
    /// The journal is at the place of the browser from here on, so what it records next is written at once.
    /// </summary>
    /// <returns>
    /// <see langword="true"/> if something waited that the browser will not get, so that the journal has entries that
    /// the browser does not have.
    /// </returns>
    private bool StopFollowing()
    {
        followed = null;
        var isAhead = delayedWrites.Any(write => write.ChangesEntries);
        delayedWrites.Clear();
        return isAhead;
    }

    /// <summary>
    /// A move that the browser cannot make is not answered, and must not hold the writes back for ever. The browser is
    /// not where the writes were meant for, so they are dropped, and the journal starts anew with the page that it has,
    /// which takes the place of the entry where the browser stayed.
    /// </summary>
    private async void GiveUpAfterTimeout(int move)
    {
        await Task.Delay(MoveTimeout).ConfigureAwait(true);
        if (move != requestedMoves || awaitedToken is null) return;

        logger.LogWarning("The browser did not answer a move in the history in time");
        awaitedToken = null;
        RestoreAddress();
    }

    private async void OnPopState(object? sender, BrowserHistoryPopEventArgs e)
    {
#pragma warning disable CA1031 // Do not catch general exception types
        try
        {
            await HandlePopAsync(e).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to follow the browser to {Uri}", e.Uri.WithoutSecrets());
        }
#pragma warning restore CA1031 // Do not catch general exception types
    }

    /// <summary>
    /// Follows the browser to the entry it moved to. A move that arrives while a page is being shown gives that page
    /// up: the browser is at the place of the newer move, so only that move is answered.
    /// </summary>
    /// <param name="e">The entry.</param>
    /// <returns>A task that completes when the application has followed.</returns>
    internal async Task HandlePopAsync(BrowserHistoryPopEventArgs e)
    {
        // The answer is not a move of the user, and what waits for it does not wait for a page that is being shown
        if (TryTakeAnswer(e.Token)) return;

        // The user moved on before the browser did what it was asked to, so what waits was written for a place that the
        // user has left. When a page is lost with it, the journal has an entry that the browser does not have, and the
        // distances between the entries are not true any more: the entry is opened from its address like one that the
        // journal does not know, and the journal starts anew from it
        awaitedToken = null;
        var isAhead = StopFollowing();
        var isKnown = TryFindEntry(e.Token, out var entry) && !isAhead;
        var delta = isKnown ? journal.IndexOf(entry.Id) - journal.CurrentIndex : 0;
        // The echo of a move that the application made itself, unless a page of another entry is on its way
        if (isKnown && delta == 0 && pagesUnderWay == 0) return;

        var move = ++userMoves;
        bool IsLatest() => move == userMoves && !isDisposed;
        var shownBefore = navigation.ActualRoute;
        // Set when a move of the application gives up the move that is followed here
        var isGivenUp = false;
        if (isKnown)
        {
            // The journal follows inside the navigation that shows the page, so the change of the route is announced
            // after the journal moved
            var mode = delta < 0 ? NavigationMode.Back : NavigationMode.Forward;
            followed = new(journal.Current!, delta);
            var outcome = await ShowAsync(
                () => navigation.ShowEntryAsync(
                    entry,
                    mode,
                    moved => Arrive(entry, moved),
                    () =>
                    {
                        // A newer move of the user left the browser where it wants to be. A move of the application is
                        // measured from the entry that the journal has, so the browser returns there before that move
                        // is written to it
                        if (!IsLatest()) return;
                        isGivenUp = true;
                        Return();
                    }
                ),
                entry.Path
            ).ConfigureAwait(true);
            if (isGivenUp || !IsLatest()) return;

            switch (outcome)
            {
                case ShowOutcome.Failed:
                    // The page could not be shown, so the browser returns to the entry that the journal still has
                    logger.LogWarning("The page {Path} could not be shown, so the browser returns to the current page", entry.Path);
                    Return();
                    if (journal.Current is { } current) await RestorePageAsync(current.Route, shownBefore, IsLatest).ConfigureAwait(true);
                    break;
                case ShowOutcome.Superseded:
                    // The application went on to another page meanwhile, which stays. It comes after the entry that the
                    // journal still has, so the browser returns there before that page is written
                    Return();
                    break;
            }

            return;
        }

        // Not an entry of this journal: a reload, an address typed by hand, or an entry of an earlier run
        followed = journal.Current is { } left ? new(left, null) : null;
        if (DeepLinkMapper.ToRoutePath(e.Uri, options) is not { } routePath)
        {
            logger.LogDebug("The address {Uri} is not a page of the application", e.Uri.WithoutSecrets());
            await navigation.GiveUpAsync(e.Uri).ConfigureAwait(true);
            if (IsLatest()) await RestoreAsync(shownBefore, IsLatest).ConfigureAwait(true);
            return;
        }

        // A move of the application cannot be measured from an unknown entry, so the journal starts again at once
        var opened = await ShowAsync(
            () => navigation.ShowPathAsync(
                routePath,
                () =>
                {
                    if (!IsLatest()) return;
                    isGivenUp = true;
                    RestoreAddress();
                }
            ),
            routePath
        ).ConfigureAwait(true);
        if (isGivenUp || !IsLatest()) return;

        switch (opened)
        {
            case ShowOutcome.Failed:
                logger.LogWarning("The page {Path} of the address could not be opened", routePath);
                await RestoreAsync(shownBefore, IsLatest).ConfigureAwait(true);
                break;
            case ShowOutcome.Superseded:
                // The application went on to another page meanwhile, which stays. It comes after the current page, which
                // takes the place of the unknown entry
                RestoreAddress();
                break;
            case ShowOutcome.Shown when followed is not null:
                // The journal has not recorded what was opened: a dialog over no page, when the history keeps no dialogs
                RestoreAddress();
                break;
        }
    }

    /// <summary>
    /// Moves the browser back to the entry that the journal still has, and writes what the journal recorded meanwhile.
    /// A move by nothing would load the application again.
    /// </summary>
    private void Return()
    {
        // The journal started anew at the place of the browser, so there is nowhere to return to
        if (isDisposed || followed is not { } move) return;

        followed = null;
        if (move.Distance is { } distance && distance != 0) Go(-distance, TokenOf(move.Origin));
        else WriteDelayed();
    }

    private async Task RestoreAsync(Routing.Route shownBefore, Func<bool> isLatest)
    {
        if (journal.Current is not { } current) return;

        RestoreAddress();
        await RestorePageAsync(current.Route, shownBefore, isLatest).ConfigureAwait(true);
    }

    /// <summary>
    /// A move that failed halfway may have replaced a part of the page, so the page of the journal is shown again. When
    /// that fails too, the history records what is shown instead, so that the address names it, unless a later
    /// navigation gave the page up.
    /// </summary>
    /// <param name="route">The route of the page of the journal.</param>
    /// <param name="shownBefore">What was shown before the move that failed.</param>
    /// <param name="isLatest">Tells whether the browser has not moved again since.</param>
    private async Task RestorePageAsync(Routing.Route route, Routing.Route shownBefore, Func<bool> isLatest)
    {
        // The move was refused before it changed anything. Showing the page again would close a dialog that is open over
        // it and that the history does not keep, with what the user has typed into it
        if (navigation.ShownRoute.IsSameLocationAs(route) && navigation.ActualRoute.IsSameLocationAs(shownBefore)) return;

        var outcome = await ShowAsync(() => navigation.RestoreAsync(route), route.ToPath()).ConfigureAwait(true);
        // A later navigation that gave the page up records what it shows itself
        if (outcome != ShowOutcome.Failed || !isLatest()) return;

        var shown = navigation.ShownRoute;
        if (!shown.Segments.IsEmpty) journal.RecordShown(shown, HistoryMode.Replace);
    }

    /// <summary>
    /// A page that throws while it is created is as good as a page that cannot be shown: the browser must not stay at
    /// its address, so the failure is answered like a refusal.
    /// </summary>
    private async Task<ShowOutcome> ShowAsync(Func<ValueTask<ShowOutcome>> show, string path)
    {
        pagesUnderWay++;
#pragma warning disable CA1031 // Do not catch general exception types
        try
        {
            return await show().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The page {Path} failed while it was shown", path);
            return ShowOutcome.Failed;
        }
        finally
        {
            pagesUnderWay--;
        }
#pragma warning restore CA1031 // Do not catch general exception types
    }

    /// <summary>
    /// The browser stands at an entry whose address the application did not open, so the address bar would lie about
    /// the page, and the entries of the journal cannot be measured from there. The journal starts again with the page
    /// that is shown, which takes the place of that entry. A listener of the journal that fails is logged here: the
    /// timeout of a move has nobody to throw it to, and the page that is restored afterwards must still be shown.
    /// </summary>
    private void RestoreAddress()
    {
        _ = StopFollowing();
        if (journal.Current is not { } current) return;

#pragma warning disable CA1031 // Do not catch general exception types
        try
        {
            journal.RecordShown(current.Route, HistoryMode.Reset, requestedPath: current.RequestedPath);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to start the history anew at the page {Path}", current.Path);
        }
#pragma warning restore CA1031 // Do not catch general exception types
    }

    private bool TryFindEntry(string? token, out JournalEntry entry)
    {
        entry = null!;
        if (token is null) return false;

        var separator = token.IndexOf(':', StringComparison.Ordinal);
        if (separator < 0
            || !string.Equals(token[..separator], journal.SessionId, StringComparison.Ordinal)
            || !long.TryParse(token[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            return false;

        var found = journal.Entries.FirstOrDefault(candidate => candidate.Id == id);
        if (found is null) return false;

        entry = found;
        return true;
    }

    /// <summary>
    /// Announces that the journal has moved to the entry that the browser moved to, which must not move the browser
    /// again. When a listener of the journal let the page be shown while it was told of a change, the announcement waits
    /// until every listener has been told of that change. The browser therefore counts as followed only when the
    /// synchronization is told of the move: what was changed before the move was changed while the browser was ahead.
    /// </summary>
    private void Arrive(JournalEntry entry, JournalChangedEventArgs? moved)
    {
        if (journal.IndexOf(entry.Id) < 0)
        {
            // The journal dropped the entry while its page was shown. The page is recorded as a new one after this, and
            // takes the place where the browser is
            _ = StopFollowing();
            journal.Clear();
            return;
        }

        if (moved is null)
        {
            // The journal was at the entry already, so there is no move to be told of
            FinishFollowing();
            return;
        }

        mirrored = moved;
        journal.Announce(moved);
    }

    /// <summary>
    /// The browser and the journal are at the same entry. The journal starts anew when it has entries that the browser
    /// does not have.
    /// </summary>
    private void FinishFollowing()
    {
        if (StopFollowing()) RestoreAddress();
    }
}

/// <summary>
/// Writes the path of the address that a route has in the browser.
/// </summary>
internal static class BrowserHistoryUrl
{
    /// <summary>
    /// Writes the path of the address for a route.
    /// </summary>
    /// <param name="routePath">The text of the route.</param>
    /// <param name="basePath">The path under which the application is hosted.</param>
    /// <returns>The path of the address, from the root of the site.</returns>
    public static string Create(string routePath, string basePath)
    {
        var prefix = "/" + basePath.Trim('/');
        if (prefix != "/") prefix += "/";

        var segments = routePath.Split('/').Select(Escape);
        return prefix + string.Join('/', segments);
    }

    /// <summary>
    /// The dialog qualifier is written as it is, as the browser does not need it escaped. A value is decoded from the
    /// escapes of the route text first, so that a link of the address reads it back once. The qualifier at the start of
    /// a value is escaped again, as <c>%21</c>, so that the link reads the value and not a dialog.
    /// </summary>
    private static string Escape(string segment)
     => segment.StartsWith('!')
        ? "!" + Uri.EscapeDataString(segment[1..])
        : DeepLinkMapper.EscapeSegment(RoutePath.UnescapeValue(segment));
}
