namespace Ecierge.Uno.Navigation.Tests.Doubles;

using Ecierge.Uno.Navigation;

/// <summary>
/// A browser: a stack of entries with a position, an address bar and the Back and Forward buttons. Like a real browser
/// it moves when it is asked to only after the code that asked has returned, and raises the pop event then, so a test
/// delivers the moves when it wants. A move of the user has happened when the application hears of it.
/// </summary>
internal sealed class FakeBrowserHistory : IBrowserHistory
{
    private readonly List<(string Path, string? Token)> entries = new();
    private readonly Queue<Func<BrowserHistoryPopEventArgs?>> pending = new();

    /// <summary>
    /// Creates a browser that shows the page the application was loaded at, after entries that other pages made.
    /// </summary>
    /// <param name="earlier">The entries that were there before the application was loaded, the oldest first.</param>
    public FakeBrowserHistory(params (string Path, string? Token)[] earlier)
    {
        entries.AddRange(earlier);
        entries.Add(("/", null));
        Index = entries.Count - 1;
    }

    /// <summary>Gets what the application asked the browser to do, in order.</summary>
    public List<string> Log { get; } = new();

    /// <summary>Gets the position in the stack.</summary>
    public int Index { get; private set; }

    /// <summary>Gets the paths of the entries of the stack.</summary>
    public string[] Paths => entries.Select(entry => entry.Path).ToArray();

    /// <inheritdoc />
    public Uri CurrentUri => new("https://example.com" + entries[Index].Path);

    /// <inheritdoc />
    public event EventHandler<BrowserHistoryPopEventArgs>? PopState;

    /// <inheritdoc />
    public void Push(string path, string token)
    {
        Log.Add("push " + path);
        entries.RemoveRange(Index + 1, entries.Count - Index - 1);
        entries.Add((path, token));
        Index = entries.Count - 1;
    }

    /// <inheritdoc />
    public void Replace(string path, string token)
    {
        Log.Add("replace " + path);
        entries[Index] = (path, token);
    }

    /// <summary>Gets or sets a value that makes the browser leave the moves it is asked for unanswered.</summary>
    public bool IgnoresMoves { get; set; }

    /// <inheritdoc />
    public void Go(int delta)
    {
        Log.Add("go " + delta);
        if (!IgnoresMoves) pending.Enqueue(() => MoveBy(delta));
    }

    /// <summary>The user presses the Back or Forward button, or picks an entry of the history menu.</summary>
    /// <param name="delta">The number of entries; negative goes back.</param>
    public void UserGoes(int delta)
    {
        var pop = MoveBy(delta);
        pending.Enqueue(() => pop);
    }

    /// <summary>Takes the pop event of the next move, for a test that handles it itself and waits for the page.</summary>
    /// <returns>The event.</returns>
    public BrowserHistoryPopEventArgs TakeNextPop() => pending.Dequeue()()!;

    /// <summary>Makes the moves and raises their pop events, as the browser does when the code has returned.</summary>
    public void DeliverPops()
    {
        while (pending.Count > 0)
        {
            if (pending.Dequeue()() is { } pop) PopState?.Invoke(this, pop);
        }
    }

    private BrowserHistoryPopEventArgs? MoveBy(int delta)
    {
        var target = Index + delta;
        if (target < 0 || target >= entries.Count) return null;

        Index = target;
        return new BrowserHistoryPopEventArgs(CurrentUri, entries[Index].Token);
    }
}

/// <summary>
/// The application side of the browser history: it records the pages it was asked to show, and says whether it could.
/// </summary>
/// <param name="journal">The journal that follows the pages that are shown.</param>
internal sealed class FakeHistoryNavigation(NavigationJournal journal) : IHistoryNavigation
{
    /// <summary>Gets the pages that were shown, in order.</summary>
    public List<string> Shown { get; } = new();

    /// <summary>Gets or sets what decides whether the page of an entry can be shown.</summary>
    public Func<JournalEntry, bool> CanShowEntry { get; set; } = _ => true;

    /// <summary>Gets or sets what decides whether the page of an address can be shown.</summary>
    public Func<string, bool> CanShowPath { get; set; } = _ => true;

    /// <summary>Gets or sets a task that a page waits for before it is shown, to hold a navigation back.</summary>
    public Func<Task>? Delay { get; set; }

    /// <summary>Gets the routes of the pages that were shown again after a move that failed.</summary>
    public List<string> Restored { get; } = new();

    /// <summary>Gets or sets what becomes of a page that is shown again.</summary>
    public RestoreOutcome Restoring { get; set; } = RestoreOutcome.Shown;

    /// <inheritdoc />
    public Routing.Route ShownRoute { get; set; } = Routing.Route.Empty;

    // Cancelled when a newer page is asked for, as the navigators give up the one under way
    private CancellationTokenSource underWay = new();

    private CancellationToken Supersede()
    {
        var previous = underWay;
        underWay = new();
        var token = underWay.Token;
        previous.Cancel();
        return token;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ShowEntryAsync(
        JournalEntry entry,
        NavigationMode mode,
        Action<JournalChangedEventArgs?> onMoved,
        Action onSuperseded
    )
    {
        Shown.Add($"{mode} {entry.Path}");
        var superseded = Supersede();
        using var registration = superseded.Register(onSuperseded);
        if (Delay is { } delay) await delay();
        if (superseded.IsCancellationRequested || !CanShowEntry(entry)) return false;

        var isFound = journal.TryMoveQuietlyTo(entry.Id, out var moved);
        onMoved(moved);
        if (!isFound) journal.Record(entry.Route, HistoryMode.Push);
        return true;
    }

    /// <inheritdoc />
    public async ValueTask<bool> ShowPathAsync(string routePath, Action onSuperseded)
    {
        Shown.Add("path " + routePath);
        var superseded = Supersede();
        using var registration = superseded.Register(onSuperseded);
        if (Delay is { } delay) await delay();
        if (superseded.IsCancellationRequested || !CanShowPath(routePath)) return false;

        journal.Record(Routing.Route.Empty.Add(new NameSegment(routePath)), HistoryMode.Reset);
        return true;
    }

    /// <inheritdoc />
    public ValueTask<RestoreOutcome> RestoreAsync(Routing.Route route)
    {
        Restored.Add(route.ToPath());
        return ValueTask.FromResult(Restoring);
    }

    /// <inheritdoc />
    public ValueTask GiveUpAsync()
    {
        Supersede();
        return ValueTask.CompletedTask;
    }
}
