namespace Ecierge.Uno.Navigation.Tests;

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
}