namespace Ecierge.Uno.Navigation.Tests;

using System.Runtime.CompilerServices;

using Ecierge.Uno.Navigation;

/// <summary>
/// How <see cref="Navigation.CanGoBackProperty"/> and <see cref="Navigation.CanGoForwardProperty"/> of a window follow
/// its history, and how they let it go.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class JournalTrackingTests
{
    private static Routing.Route RouteOf(string name) => Routing.Route.Empty.Add(new NameSegment(name));

    [TestMethod]
    public void The_state_of_the_history_must_be_read_at_once_and_after_every_change()
    {
        var journal = new NavigationJournal();
        var canGoBack = new List<bool>();
        using var tracking = new JournalTracking(journal, () => canGoBack.Add(journal.CanGoBack));

        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { false, false, true }, canGoBack, "Expected one value at the start and one for each page.");
    }

    [TestMethod]
    public void A_history_that_is_not_followed_any_more_must_not_be_read()
    {
        var journal = new NavigationJournal();
        var updateCount = 0;
        var tracking = new JournalTracking(journal, () => updateCount++);

        tracking.Dispose();
        journal.Record(RouteOf("A"), HistoryMode.Push);

        Assert.AreEqual(1, updateCount, "Expected only the update at the start, so that a closed window is not kept alive by its history.");
    }

    [TestMethod]
    public void A_target_that_lives_must_be_updated_after_every_change()
    {
        var journal = new NavigationJournal();
        var updates = new List<int>();
        using var tracking = JournalTracking.WhileAlive(journal, updates, static target => target.Add(target.Count));
        Collect();

        journal.Record(RouteOf("A"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { 0, 1 }, updates, "Expected the target, which is held elsewhere, to be updated at the start and after the change.");
    }

    [TestMethod]
    public void The_history_must_let_go_of_the_tracking_of_a_target_that_is_collected()
    {
        var journal = new NavigationJournal();
        var tracking = TrackTargetThatIsNotHeld(journal);
        Collect();

        journal.Record(RouteOf("A"), HistoryMode.Push);
        Collect();

        Assert.IsFalse(tracking.TryGetTarget(out _), "Expected the history to keep no listener for a target that is gone, like a view that was dropped without its region detached.");
        // An optimizing JIT could collect the history together with its listeners, which would pass the test by itself
        GC.KeepAlive(journal);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<JournalTracking> TrackTargetThatIsNotHeld(NavigationJournal journal)
     => new(JournalTracking.WhileAlive(journal, new object(), static _ => { }));

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}