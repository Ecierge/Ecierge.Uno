namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationAttemptsTests
{
    private static NavigationAttempts.Attempt Begin(NavigationAttempts attempts) => attempts.Begin(Routing.Route.Empty, () => { }, () => { });

    [TestMethod]
    public void The_page_of_a_navigation_must_count_as_replaced_once_a_newer_one_has_shown_its_page()
    {
        var attempts = new NavigationAttempts();
        var older = Begin(attempts);
        var newer = Begin(attempts);
        attempts.Succeed(older, isLeft: false, out _);
        var recorded = attempts.Record(older);

        attempts.Succeed(newer, isLeft: false, out _);

        Assert.IsTrue(attempts.IsReplaced(recorded), "Expected the page of the older navigation to count as replaced.");
        Assert.IsTrue(attempts.IsPageLost(older), "Expected the older navigation not to have its page any more.");
        Assert.AreEqual(attempts.Shown, attempts.Record(newer), "Expected the newer navigation to have the page that is shown.");
    }

    [TestMethod]
    public void A_navigation_that_finds_its_page_shown_already_must_record_the_page_that_is_shown()
    {
        var attempts = new NavigationAttempts();
        attempts.Succeed(Begin(attempts), isLeft: false, out _);
        var skipped = Begin(attempts);

        attempts.Abandon(skipped);
        var recorded = attempts.Record(skipped);

        Assert.AreEqual(attempts.Shown, recorded, "Expected the page that is shown.");
        Assert.IsFalse(attempts.IsPageLost(skipped), "Expected the page to be there still.");
    }

    [TestMethod]
    public void A_page_that_no_navigation_has_shown_must_count_as_replaced_when_the_region_is_emptied()
    {
        var attempts = new NavigationAttempts();
        // As a page that the control restored, which a navigation finds shown already
        var skipped = Begin(attempts);
        attempts.Abandon(skipped);
        var recorded = attempts.Record(skipped);

        attempts.Overtake();

        Assert.IsTrue(attempts.IsReplaced(recorded), "Expected the emptied page to count as replaced, as it was not taken back.");
    }

    [TestMethod]
    public void A_navigation_that_waits_for_the_thread_must_be_overtaken_by_a_newer_page_or_by_emptying_the_region()
    {
        var attempts = new NavigationAttempts();
        var older = Begin(attempts);
        var started = attempts.Started;

        attempts.Succeed(older, isLeft: false, out _);
        Assert.IsFalse(attempts.IsOvertakenSince(started), "Expected an older navigation not to overtake it.");

        attempts.Succeed(Begin(attempts), isLeft: false, out _);
        Assert.IsTrue(attempts.IsOvertakenSince(started), "Expected the page of a newer navigation to overtake it.");

        started = attempts.Started;
        attempts.Overtake();
        Assert.IsTrue(attempts.IsOvertakenSince(started), "Expected the emptying of the region to overtake it.");
    }

    [TestMethod]
    public void A_navigation_that_waits_for_the_thread_must_go_on_after_a_page_that_was_not_loaded_is_taken_back()
    {
        var attempts = new NavigationAttempts();
        attempts.Succeed(Begin(attempts), isLeft: false, out _);
        var started = attempts.Started;

        attempts.Withdraw(attempts.Shown, () => true);
        attempts.TakeWithdrawal()!();

        Assert.IsFalse(attempts.IsOvertakenSince(started), "Expected the region to be free for the navigation.");
    }

    [TestMethod]
    public void A_page_that_stays_although_its_view_was_not_loaded_must_be_put_back_with_the_page_that_replaces_it()
    {
        var attempts = new NavigationAttempts();
        var putBack = new List<string>();
        void ShowUnloaded(string page)
        {
            attempts.Succeed(attempts.Begin(Routing.Route.Empty, () => { }, () => putBack.Add(page)), isLeft: false, out _);
            attempts.Withdraw(attempts.Shown, () => true);
        }

        ShowUnloaded("first");
        attempts.KeepUnloaded();
        var isDue = attempts.IsWithdrawalDue;
        ShowUnloaded("second");
        attempts.TakeWithdrawal()!();

        Assert.IsFalse(isDue, "Expected a page that stays not to be taken back.");
        Assert.AreSequenceEqual(new[] { "second", "first" }, putBack, "Expected the state from before both pages, the newer one first.");
    }
}
