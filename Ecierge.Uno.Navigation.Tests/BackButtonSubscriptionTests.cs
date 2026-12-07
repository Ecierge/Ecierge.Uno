namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class BackButtonSubscriptionTests
{
    private static Routing.Route RouteOf(string name) => Routing.Route.Empty.Add(new NameSegment(name));

    [TestMethod]
    public void The_back_button_must_be_listened_to_only_while_there_is_an_entry_to_go_back_to()
    {
        var journal = new NavigationJournal();
        var calls = new List<bool>();
        using var subscription = new BackButtonSubscription(journal, new ImmediateDispatcher(), calls.Add);
        journal.Record(RouteOf("A"), HistoryMode.Push);
        Assert.IsEmpty(calls, "Expected the first page to leave Back to the system.");

        journal.Record(RouteOf("B"), HistoryMode.Push);
        journal.Move(-1);
        journal.Move(1);
        journal.Record(RouteOf("C"), HistoryMode.Reset);

        Assert.AreSequenceEqual(new[] { true, false, true, false }, calls, "Expected the handler to follow the history.");
    }

    [TestMethod]
    public void A_disposed_subscription_must_stop_listening_and_following_the_history()
    {
        var journal = new NavigationJournal();
        var calls = new List<bool>();
        var subscription = new BackButtonSubscription(journal, new ImmediateDispatcher(), calls.Add);
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);

        subscription.Dispose();
        journal.Move(-1);
        journal.Move(1);

        Assert.AreSequenceEqual(new[] { true, false }, calls, "Expected the handler to be removed once and for good.");
    }
}
