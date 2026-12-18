namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationAttemptsTests
{
    private static NavigationAttempts.Attempt Begin(NavigationAttempts attempts) => attempts.Begin(() => { }, () => { });

    [TestMethod]
    public void A_navigation_must_record_its_own_page_also_when_a_newer_one_has_shown_its_page_since()
    {
        var attempts = new NavigationAttempts();
        var older = Begin(attempts);
        var newer = Begin(attempts);

        // Each succeeds on a thread of its own, and the newer one does before the older one records its page
        attempts.Succeed(older, isLeft: false);
        attempts.Succeed(newer, isLeft: false);
        var recorded = attempts.Record(older);

        Assert.IsTrue(attempts.IsReplaced(recorded), "Expected the page of the older navigation to count as replaced.");
        Assert.IsTrue(attempts.IsPageLost(older), "Expected the older navigation not to have its page any more.");
        Assert.AreEqual(attempts.Shown, attempts.Record(newer), "Expected the newer navigation to have the page that is shown.");
    }

    [TestMethod]
    public void A_navigation_that_finds_its_page_shown_already_must_record_the_page_that_is_shown()
    {
        var attempts = new NavigationAttempts();
        attempts.Succeed(Begin(attempts), isLeft: false);
        var skipped = Begin(attempts);

        attempts.Abandon(skipped);
        var recorded = attempts.Record(skipped);

        Assert.AreEqual(attempts.Shown, recorded, "Expected the page that is shown.");
        Assert.IsFalse(attempts.IsPageLost(skipped), "Expected the page to be there still.");
    }
}
