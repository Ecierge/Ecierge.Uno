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
    /// Set while a move of the journal that follows the browser is announced, so that it is not written back to the
    /// browser.
    /// </summary>
    private bool isMirroring;

    /// <summary>
    /// The browser moves some time after it is asked to. What the application writes meanwhile waits for the move: an
    /// entry that is added before would be added at the place that the browser is about to leave.
    /// </summary>
    private readonly Queue<Action> delayedWrites = new();
    private string? awaitedToken;
    private int requestedMoves;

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
        awaitedToken = null;
        delayedWrites.Clear();
    }

    private string TokenOf(JournalEntry entry)
     => journal.SessionId + ":" + entry.Id.ToString(CultureInfo.InvariantCulture);

    private string PathOf(JournalEntry entry) => BrowserHistoryUrl.Create(entry.Path, options.BasePath);

    private void OnJournalChanged(object? sender, JournalChangedEventArgs e)
    {
        if (isMirroring) return;

        switch (e.Change)
        {
            case JournalChange.Pushed when e.Entry is { } pushed:
                var replaces = replaceNext;
                replaceNext = false;
                Write(() =>
                {
                    if (replaces)
                        history.Replace(PathOf(pushed), TokenOf(pushed));
                    else
                        history.Push(PathOf(pushed), TokenOf(pushed));
                });
                break;
            case JournalChange.Replaced when e.Entry is { } replaced:
                replaceNext = false;
                Write(() => history.Replace(PathOf(replaced), TokenOf(replaced)));
                break;
            case JournalChange.Moved when e.Entry is { } reached:
                Move(e.Index - e.PreviousIndex, reached);
                break;
            case JournalChange.Cleared:
                // The browser cannot forget its entries, so the page that follows takes the place of the current one
                replaceNext = true;
                break;
        }
    }

    private void Write(Action write)
    {
        // A page that was loading when the synchronization ended must not move the browser of the next one
        if (isDisposed) return;

        if (awaitedToken is null) write();
        else delayedWrites.Enqueue(write);
    }

    private void Move(int delta, JournalEntry reached)
    {
        var token = TokenOf(reached);
        Write(() =>
        {
            awaitedToken = token;
            var move = ++requestedMoves;
            history.Go(delta);
            GiveUpAfterTimeout(move);
        });
    }

    /// <summary>
    /// Takes the answer of the browser to a move that the application asked for.
    /// </summary>
    private bool TryTakeAnswer(string? token)
    {
        if (awaitedToken is not { } awaited) return false;

        awaitedToken = null;
        if (!string.Equals(token, awaited, StringComparison.Ordinal))
        {
            // The user moved before the browser did: what waited was written for a place that the user has left
            delayedWrites.Clear();
            return false;
        }

        WriteDelayed();
        return true;
    }

    private void WriteDelayed()
    {
        while (awaitedToken is null && delayedWrites.TryDequeue(out var write)) write();
    }

    /// <summary>
    /// A move that the browser cannot make is not answered, and must not hold the writes back for ever.
    /// </summary>
    private async void GiveUpAfterTimeout(int move)
    {
        await Task.Delay(MoveTimeout).ConfigureAwait(true);
        if (move != requestedMoves || awaitedToken is null) return;

        logger.LogWarning("The browser did not answer a move in the history in time");
        awaitedToken = null;
        WriteDelayed();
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
            logger.LogError(ex, "Failed to follow the browser to {Uri}", e.Uri);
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

        var isKnown = TryFindEntry(e.Token, out var entry);
        var delta = isKnown ? journal.IndexOf(entry.Id) - journal.CurrentIndex : 0;
        // The echo of a move that the application made itself, unless a page of another entry is on its way
        if (isKnown && delta == 0 && pagesUnderWay == 0) return;

        var move = ++userMoves;
        bool IsLatest() => move == userMoves && !isDisposed;
        // Set when a move of the application gives up the move that is followed here
        var isGivenUp = false;
        if (isKnown)
        {
            // The journal follows inside the navigation that shows the page, so the change of the route is announced
            // after the journal moved
            var mode = delta < 0 ? NavigationMode.Back : NavigationMode.Forward;
            var shown = await ShowAsync(
                () => navigation.ShowEntryAsync(
                    entry,
                    mode,
                    Mirror,
                    () =>
                    {
                        // A newer move of the user left the browser where it wants to be. A move of the application is
                        // measured from the entry that the journal has, so the browser returns there before that move
                        // is written to it
                        if (!IsLatest()) return;
                        isGivenUp = true;
                        Return(delta);
                    }
                ),
                entry.Path
            ).ConfigureAwait(true);
            if (!shown && !isGivenUp && IsLatest())
            {
                // The page could not be shown, so the browser returns to the entry that the journal still has
                logger.LogWarning("The page {Path} could not be shown, so the browser returns to the current page", entry.Path);
                Return(delta);
                if (journal.Current is { } current) await RestorePageAsync(current.Route, IsLatest).ConfigureAwait(true);
            }

            return;
        }

        // Not an entry of this journal: a reload, an address typed by hand, or an entry of an earlier run
        if (DeepLinkMapper.ToRoutePath(e.Uri, options) is not { } routePath)
        {
            logger.LogDebug("The address {Uri} is not a page of the application", e.Uri);
            await navigation.GiveUpAsync().ConfigureAwait(true);
            if (IsLatest()) await RestoreAsync(IsLatest).ConfigureAwait(true);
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
        if (!opened && !isGivenUp && IsLatest())
        {
            logger.LogWarning("The page {Path} of the address could not be opened", routePath);
            await RestoreAsync(IsLatest).ConfigureAwait(true);
        }
    }

    /// <summary>
    /// Moves the browser back to the entry of the journal. A move by nothing would load the application again.
    /// </summary>
    private void Return(int delta)
    {
        if (delta != 0 && journal.Current is { } current) Move(-delta, current);
    }

    private async Task RestoreAsync(Func<bool> isLatest)
    {
        if (journal.Current is not { } current) return;

        RestoreAddress();
        await RestorePageAsync(current.Route, isLatest).ConfigureAwait(true);
    }

    /// <summary>
    /// A move that failed halfway may have replaced a part of the page, so the page of the journal is shown again. When
    /// that fails too, the history records what is shown instead, so that the address names it.
    /// </summary>
    private async Task RestorePageAsync(Routing.Route route, Func<bool> isLatest)
    {
        var isRestored = await ShowAsync(() => navigation.RestoreAsync(route), route.ToPath()).ConfigureAwait(true);
        if (isRestored || !isLatest()) return;

        var shown = navigation.ShownRoute;
        if (!shown.Segments.IsEmpty) journal.Record(shown, HistoryMode.Replace);
    }

    /// <summary>
    /// A page that throws while it is created is as good as a page that cannot be shown: the browser must not stay at
    /// its address, so the failure is answered like a refusal.
    /// </summary>
    private async Task<bool> ShowAsync(Func<ValueTask<bool>> show, string path)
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
            return false;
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
    /// that is shown, which takes the place of that entry.
    /// </summary>
    private void RestoreAddress()
    {
        if (journal.Current is { } current) journal.Record(current.Route, HistoryMode.Reset);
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
    /// again.
    /// </summary>
    private void Mirror(JournalChangedEventArgs? moved)
    {
        isMirroring = true;
        try
        {
            journal.Announce(moved);
        }
        finally
        {
            isMirroring = false;
        }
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
    /// escapes of the route text first, so that a link of the address reads it back once.
    /// </summary>
    private static string Escape(string segment)
     => segment.StartsWith('!')
        ? "!" + Uri.EscapeDataString(segment[1..])
        : DeepLinkMapper.EscapeSegment(RoutePath.UnescapeValue(segment));
}
