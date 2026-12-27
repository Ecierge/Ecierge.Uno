namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The browser history and the journal, kept in step: what the application records the browser records, and a move of
/// the user in the browser shows the page of the entry.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class BrowserHistorySyncTests
{
    public TestContext TestContext { get; set; } = null!;

    private readonly NavigationJournal journal = new();
    private readonly FakeHistoryNavigation navigation;

    public BrowserHistorySyncTests() => navigation = new(journal);

    private static Routing.Route RouteOf(string name) => Routing.Route.Empty.Add(new NameSegment(name));

    private BrowserHistorySync Start(FakeBrowserHistory browser, NavigationOptions? options = null, ILogger? logger = null)
     => new(journal, browser, options ?? new NavigationOptions(), navigation, logger ?? NullLogger.Instance);

    private void Visit(params string[] names)
    {
        foreach (var name in names) journal.Record(RouteOf(name), HistoryMode.Push);
    }

    [TestMethod]
    public void The_first_page_must_replace_the_entry_the_browser_started_with()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);

        Visit("A");

        Assert.AreSequenceEqual(new[] { "replace /A" }, browser.Log, "Expected the page the application starts with to take the place of the entry it was loaded at.");
        Assert.AreSequenceEqual(new[] { "/A" }, browser.Paths, "Expected the browser to hold one entry.");
    }

    [TestMethod]
    public void The_next_pages_must_be_added_to_the_browser_history()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);

        Visit("A", "B", "C");

        Assert.AreSequenceEqual(new[] { "/A", "/B", "/C" }, browser.Paths, "Expected an entry for every page, so that Back and Forward work.");
        Assert.AreEqual(2, browser.Index, "Expected the browser to be at the last page.");
    }

    [TestMethod]
    public void A_page_that_replaces_another_must_replace_its_entry()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("Login");

        journal.Record(RouteOf("Home"), HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "/Home" }, browser.Paths, "Expected Back not to lead to the login page.");
    }

    [TestMethod]
    public void The_page_after_a_cleared_journal_must_take_the_place_of_the_current_entry()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "Login");

        journal.Clear();
        journal.Record(RouteOf("Home"), HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "/A", "/Home" }, browser.Paths, "Expected the browser, which cannot forget entries, to replace the current one.");
    }

    [TestMethod]
    public void The_address_must_be_written_under_the_base_path_with_escaped_values()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser, new NavigationOptions { BasePath = "/console/" });
        var data = new DataSegment("BuildingInfo", null, true);
        _ = new NameSegment("Building", null, data);

        journal.Record(Routing.Route.Empty.Add(data, "a b"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "/console/Building/a%20b" }, browser.Paths, "Expected the address to be under the base path and the value to be escaped.");
    }

    [TestMethod]
    public void A_move_of_the_journal_must_move_the_browser_and_ignore_the_echo()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B");

        journal.Move(-1);
        browser.DeliverPops();

        Assert.AreEqual(0, browser.Index, "Expected the browser to follow the in-app Back button.");
        Assert.IsEmpty(navigation.Shown, "Expected the pop that the move caused not to show a page again.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal to stay where the application moved it.");
    }

    [TestMethod]
    public void A_page_that_follows_a_move_must_be_written_after_the_browser_has_moved()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B");

        journal.Move(-1);
        Visit("C");
        Assert.AreSequenceEqual(new[] { "replace /A", "push /B", "go -1" }, browser.Log, "Expected the new page to wait for the browser.");
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "/A", "/C" }, browser.Paths, "Expected the new page after the entry that the application went back to.");
        Assert.AreEqual(1, browser.Index, "Expected the browser to be at the new page.");
        Assert.IsEmpty(navigation.Shown, "Expected the answer of the browser not to show a page.");
    }

    [TestMethod]
    public void A_move_of_the_user_before_a_page_is_written_must_start_the_history_anew()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");

        journal.Move(-1);
        Visit("D");
        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "path A" }, navigation.Shown, "Expected the page to be opened from its address, as the browser never got the page D of the journal.");
        Assert.AreEqual("A", Assert.ContainsSingle(journal.Entries, "Expected no entry that the browser does not have.").Path, "Expected the page that the user went to.");
        Assert.AreEqual("/A", browser.Paths[browser.Index], "Expected the browser to stay where the user moved it.");
    }

    [TestMethod]
    public void A_move_of_the_user_before_a_second_move_is_written_must_keep_the_history()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C", "D");

        journal.Move(-1);
        journal.Move(-1);
        browser.UserGoes(-3);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "Back A" }, navigation.Shown, "Expected the page of the entry that the user went to.");
        Assert.AreSequenceEqual(new[] { "A", "B", "C", "D" }, journal.Entries.Select(entry => entry.Path), "Expected the entries, which the browser has as well, to stay.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal to follow the browser.");
    }

    [TestMethod]
    public async Task A_move_of_the_user_after_a_page_was_recorded_during_the_last_one_must_start_the_history_anew()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        var release = HoldFirstPage();
        browser.UserGoes(-1);
        var first = sync.HandlePopAsync(browser.TakeNextPop());
        Visit("D");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        release.SetResult();
        await first;

        Assert.AreSequenceEqual(new[] { "Back B", "path A" }, navigation.Shown, "Expected the page to be opened from its address, as the browser never got the page D of the journal.");
        Assert.AreEqual("A", Assert.ContainsSingle(journal.Entries, "Expected no entry that the browser does not have.").Path, "Expected the page that the user went to.");
        Assert.AreEqual("/A", browser.Paths[browser.Index], "Expected the browser to stay where the user moved it.");
    }

    [TestMethod]
    public async Task A_move_that_the_browser_does_not_answer_must_not_hold_the_page_back_for_ever()
    {
        var browser = new FakeBrowserHistory { IgnoresMoves = true };
        using var sync = new BrowserHistorySync(journal, browser, new NavigationOptions(), navigation, NullLogger.Instance)
        {
            MoveTimeout = TimeSpan.FromMilliseconds(20)
        };
        Visit("A", "B");

        journal.Move(-1);
        Visit("C");
        // The page is written on another thread, so the test waits for the browser to have done it
        var isWritten = await browser.WaitForAsync("replace /C", TimeSpan.FromSeconds(5), TestContext.CancellationToken);

        Assert.IsTrue(isWritten, "Expected the page to take the place of the entry where the browser stayed.");
        Assert.AreEqual("replace /C", browser.Log[^1], "Expected nothing to be written after the page.");
        Assert.AreSequenceEqual(new[] { "/A", "/C" }, browser.Paths, "Expected Back of the browser to lead where the journal does not.");
        Assert.AreEqual("C", Assert.ContainsSingle(journal.Entries, "Expected the journal to start anew where the browser is.").Path, "Expected the page that is shown.");
    }

    [TestMethod]
    public void A_page_after_a_move_that_the_browser_refuses_must_be_written_at_once()
    {
        var browser = new FakeBrowserHistory { RefusesMoves = true };
        using var sync = Start(browser);
        Visit("A", "B");

        journal.Move(-1);
        var addressAfterMove = browser.Paths[browser.Index];
        Visit("C");

        Assert.AreEqual("/A", addressAfterMove, "Expected the address of the page that is shown in the entry where the browser stayed.");
        Assert.AreEqual("/C", browser.Paths[browser.Index], "Expected the next page not to wait for an answer that never comes.");
        Assert.AreSequenceEqual(new[] { "/A", "/A", "/C" }, browser.Paths, "Expected the page to come after the one that it was opened from.");
        Assert.AreSequenceEqual(new[] { "A", "C" }, journal.Entries.Select(entry => entry.Path), "Expected the journal to start anew where the browser stayed.");
    }

    [TestMethod]
    public async Task A_browser_that_refuses_to_return_must_get_the_page_that_was_recorded_meanwhile()
    {
        var browser = new FakeBrowserHistory { RefusesMoves = true };
        using var sync = Start(browser);
        Visit("A", "B");
        var release = HoldFirstPage();
        navigation.CanShowEntry = _ => false;
        browser.UserGoes(-1);
        var move = sync.HandlePopAsync(browser.TakeNextPop());

        Visit("C");
        release.SetResult();
        await move;

        Assert.AreEqual("/C", browser.Paths[browser.Index], "Expected the page that waited for the browser to get the entry where it stayed.");
        Assert.AreEqual("C", Assert.ContainsSingle(journal.Entries, "Expected the journal to start anew where the browser is.").Path, "Expected the page that was recorded last.");
    }

    // A listener of the application that fails when the history starts anew, as it does when the address is restored
    private void FailWhenTheHistoryStartsAnew()
     => journal.Changed += (_, e) =>
        {
            if (e.Change == JournalChange.Cleared) throw new InvalidOperationException("The listener failed");
        };

    [TestMethod]
    public void A_listener_that_throws_when_an_unanswered_move_is_given_up_must_not_fail_where_nobody_catches_it()
    {
        var browser = new FakeBrowserHistory { IgnoresMoves = true };
        var thread = new QueuedSynchronizationContext();
        using var sync = new BrowserHistorySync(journal, browser, new NavigationOptions(), navigation, NullLogger.Instance)
        {
            MoveTimeout = TimeSpan.FromMilliseconds(20)
        };
        Visit("A", "B");
        FailWhenTheHistoryStartsAnew();

        thread.Run(() => journal.Move(-1));
        var isGivenUp = thread.TryRunNext(TimeSpan.FromSeconds(5), TestContext.CancellationToken);
        while (thread.TryRunNext(TimeSpan.Zero, TestContext.CancellationToken)) { }

        Assert.IsTrue(isGivenUp, "Expected the move to be given up.");
        Assert.IsEmpty(thread.Unhandled, "Expected the failure of the listener not to leave the timeout, which nobody waits for.");
        Assert.AreSequenceEqual(new[] { "/A", "/A" }, browser.Paths, "Expected the page to take the place of the entry where the browser stayed.");
    }

    [TestMethod]
    public void A_listener_that_throws_while_the_address_is_restored_must_not_keep_the_page_from_being_shown_again()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        using var sync = Start(browser);
        Visit("A");
        navigation.CanShowPath = _ => false;
        FailWhenTheHistoryStartsAnew();

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "A" }, navigation.Restored, "Expected the page that was left halfway to be shown again.");
        Assert.AreEqual("/A", browser.Paths[browser.Index], "Expected the address of the page that is shown.");
    }

    [TestMethod]
    public void A_restored_address_must_start_the_journal_again_with_the_page_that_is_shown()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        using var sync = Start(browser);
        Visit("A", "B");
        navigation.CanShowPath = _ => false;

        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreEqual("B", Assert.ContainsSingle(journal.Entries, "Expected one entry.").Path, "Expected the page that is shown.");
        Assert.IsFalse(journal.CanGoBack, "Expected no entry that the browser cannot move to.");
        Assert.AreEqual("/B", browser.Paths[browser.Index], "Expected the address of the page that is shown.");
    }

    [TestMethod]
    public void A_user_going_back_in_the_browser_must_show_the_page_and_move_the_journal_without_writing_back()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        browser.Log.Clear();

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "Back B" }, navigation.Shown, "Expected the page of the entry to be shown.");
        Assert.AreEqual(1, journal.CurrentIndex, "Expected the journal to follow the browser.");
        Assert.IsEmpty(browser.Log, "Expected the move of the journal not to be written back to the browser.");
    }

    [TestMethod]
    public void A_user_going_forward_in_the_browser_must_show_the_page_of_the_entry()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        browser.UserGoes(-2);
        browser.DeliverPops();
        navigation.Shown.Clear();

        browser.UserGoes(1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "Forward B" }, navigation.Shown, "Expected the forward page to be shown.");
        Assert.AreEqual(1, journal.CurrentIndex, "Expected the journal to follow the browser.");
    }

    [TestMethod]
    public void A_user_going_several_entries_back_must_show_the_page_of_the_entry_reached()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");

        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "Back A" }, navigation.Shown, "Expected only the page that was reached to be shown.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal to follow the browser over both entries.");
    }

    [TestMethod]
    public void A_page_that_cannot_be_shown_must_return_the_browser_to_the_current_entry()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        navigation.CanShowEntry = _ => false;

        browser.UserGoes(-1);
        browser.DeliverPops();
        browser.DeliverPops();

        Assert.AreEqual(2, journal.CurrentIndex, "Expected the journal to stay at the page that is shown.");
        Assert.AreEqual(2, browser.Index, "Expected the browser to return to the page that is shown.");
        Assert.ContainsSingle(navigation.Shown, "Expected the return not to be taken for a new move.");
    }

    [TestMethod]
    public async Task A_page_that_throws_while_it_is_shown_must_return_the_browser_to_the_current_entry()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        navigation.CanShowEntry = _ => throw new InvalidOperationException("The view cannot be created");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        browser.DeliverPops();

        Assert.AreEqual(2, journal.CurrentIndex, "Expected the journal to stay at the page that is shown.");
        Assert.AreEqual(2, browser.Index, "Expected the browser to return to the page that is shown, as when the page is refused.");
        Assert.ContainsSingle(navigation.Shown, "Expected the return not to be taken for a new move.");
    }

    [TestMethod]
    public async Task A_browser_that_refuses_to_return_must_not_keep_the_current_page_from_being_shown_again()
    {
        var browser = new FakeBrowserHistory { RefusesMoves = true };
        using var sync = Start(browser);
        Visit("A", "B", "C");
        navigation.CanShowEntry = _ => false;

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreSequenceEqual(new[] { "C" }, navigation.Restored, "Expected the page that was left halfway to be shown again.");
    }

    [TestMethod]
    public async Task A_page_of_an_address_that_throws_while_it_is_opened_must_restore_the_address_of_the_current_page()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        using var sync = Start(browser);
        Visit("A");
        navigation.CanShowPath = _ => throw new InvalidOperationException("The view cannot be created");

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());

        Assert.AreEqual("/A", browser.Paths[browser.Index], "Expected the address bar not to show a page that failed.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal not to move.");
    }

    [TestMethod]
    public void An_entry_the_application_did_not_make_must_be_opened_from_its_address()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        using var sync = Start(browser);
        Visit("A");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "path Building/b1/Assets" }, navigation.Shown, "Expected the page of the address to be opened, as the journal knows nothing of the entry.");
    }

    [TestMethod]
    public void An_entry_of_an_earlier_run_must_be_opened_from_its_address()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Menu", "an-earlier-run:3"));
        using var sync = Start(browser);
        Visit("A");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "path Building/b1/Menu" }, navigation.Shown, "Expected the entries of an earlier run to be told from the entries of this one.");
    }

    [TestMethod]
    public void An_entry_that_left_the_journal_must_be_opened_from_its_address()
    {
        var browser = new FakeBrowserHistory();
        var tiny = new NavigationJournal(2);
        var pages = new FakeHistoryNavigation(tiny);
        using var sync = new BrowserHistorySync(tiny, browser, new NavigationOptions(), pages, NullLogger.Instance);
        foreach (var name in new[] { "A", "B", "C" }) tiny.Record(RouteOf(name), HistoryMode.Push);

        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "path A" }, pages.Shown, "Expected an entry that the journal dropped to be opened from the address, not to fail.");
    }

    [TestMethod]
    public void A_page_that_is_recorded_while_a_move_fails_must_be_added_after_the_browser_has_returned()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        browser.Log.Clear();
        navigation.CanShowEntry = _ =>
        {
            Visit("Login");
            return false;
        };

        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "go 2", "push /Login" }, browser.Log, "Expected the browser to return to the entry that the new page follows.");
        Assert.AreSequenceEqual(new[] { "/A", "/B", "/C", "/Login" }, browser.Paths, "Expected the browser to have the entries of the journal.");
        Assert.AreEqual(journal.CurrentIndex, browser.Index, "Expected the browser and the journal at the same place.");
    }

    [TestMethod]
    public void A_page_that_is_recorded_while_a_move_is_followed_must_start_the_history_anew()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        browser.Log.Clear();
        navigation.CanShowEntry = _ =>
        {
            Visit("Login");
            return true;
        };

        browser.UserGoes(-2);
        browser.DeliverPops();

        Assert.AreEqual("A", Assert.ContainsSingle(journal.Entries, "Expected no entry that the browser does not have.").Path, "Expected the page that the user went back to.");
        Assert.AreSequenceEqual(new[] { "replace /A" }, browser.Log, "Expected the entry of the browser to get the token of the new entry.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to stay where the user moved it.");
    }

    [TestMethod]
    public void An_entry_that_the_journal_drops_while_its_page_is_shown_must_take_the_place_where_the_browser_is()
    {
        var browser = new FakeBrowserHistory();
        var tiny = new NavigationJournal(2);
        var pages = new FakeHistoryNavigation(tiny);
        using var sync = new BrowserHistorySync(tiny, browser, new NavigationOptions(), pages, NullLogger.Instance);
        foreach (var name in new[] { "A", "B" }) tiny.Record(RouteOf(name), HistoryMode.Push);
        browser.Log.Clear();
        pages.CanShowEntry = _ =>
        {
            tiny.Record(RouteOf("C"), HistoryMode.Push);
            return true;
        };

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreEqual("A", Assert.ContainsSingle(tiny.Entries, "Expected no entry that the browser does not have.").Path, "Expected the page that the user went back to.");
        Assert.AreSequenceEqual(new[] { "replace /A" }, browser.Log, "Expected the page to take the place where the browser is.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to stay where the user moved it.");
    }

    [TestMethod]
    public void An_address_that_is_not_a_page_of_the_application_must_be_ignored()
    {
        var browser = new FakeBrowserHistory(("/", null));
        using var sync = Start(browser);
        Visit("A");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.IsEmpty(navigation.Shown, "Expected the root of the site, which names no page, not to be opened.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal not to move.");
        Assert.AreSequenceEqual(new[] { "/A" }, browser.Paths[^1..], "Expected the address bar to show the page that is shown again.");
    }

    [TestMethod]
    public void A_received_address_must_be_logged_without_its_secrets()
    {
        var log = new RecordingLogger();
        var browser = new FakeBrowserHistory(("/?code=secret#id_token=secret", null));
        using var sync = Start(browser, logger: log);
        Visit("A");
        navigation.GivingUp = () => throw new InvalidOperationException("The navigations cannot be given up");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(
            new[] { "The address https://example.com/ is not a page of the application", "Failed to follow the browser to https://example.com/" },
            log.Messages,
            "Expected the address to be named without what can hold a secret."
        );
    }

    [TestMethod]
    public void A_page_of_an_address_that_cannot_be_opened_must_restore_the_address_of_the_current_page()
    {
        var browser = new FakeBrowserHistory(("/Building/b1/Assets", null));
        using var sync = Start(browser);
        Visit("A");
        navigation.CanShowPath = _ => false;

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "path Building/b1/Assets" }, navigation.Shown, "Expected the page of the address to be tried.");
        Assert.AreEqual("/A", browser.Paths[browser.Index], "Expected the address bar not to show a page that is not shown, for example one the rules refuse.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal not to move.");
    }

    // The first page that is asked for waits, the next ones are shown at once
    private TaskCompletionSource HoldFirstPage()
    {
        var release = new TaskCompletionSource();
        var asked = 0;
        navigation.Delay = () => ++asked == 1 ? release.Task : Task.CompletedTask;
        return release;
    }

    [TestMethod]
    public async Task A_newer_move_of_the_browser_must_not_wait_for_the_page_that_loads()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C", "D");
        browser.Log.Clear();
        var release = HoldFirstPage();
        navigation.CanShowEntry = entry => entry.Path != "B";
        browser.UserGoes(-2);
        var first = sync.HandlePopAsync(browser.TakeNextPop());

        browser.UserGoes(-1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        release.SetResult();
        await first;

        Assert.AreSequenceEqual(new[] { "Back B", "Back A" }, navigation.Shown, "Expected the newer page to be asked for at once.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal at the last entry the user reached.");
        Assert.IsEmpty(browser.Log, "Expected the page that was left not to move the browser.");
    }

    [TestMethod]
    public async Task Returning_to_the_shown_entry_must_give_up_the_page_that_loads()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        browser.Log.Clear();
        var release = HoldFirstPage();
        browser.UserGoes(-1);
        var first = sync.HandlePopAsync(browser.TakeNextPop());

        browser.UserGoes(1);
        await sync.HandlePopAsync(browser.TakeNextPop());
        release.SetResult();
        await first;

        Assert.AreSequenceEqual(new[] { "Back B", "Forward C" }, navigation.Shown, "Expected the page of the entry that the user returned to.");
        Assert.AreEqual(2, journal.CurrentIndex, "Expected the journal where the browser is.");
        Assert.IsEmpty(browser.Log, "Expected no move of the browser.");
    }

    [TestMethod]
    public async Task A_stopped_synchronization_must_not_move_the_browser_for_a_page_that_was_loading()
    {
        var browser = new FakeBrowserHistory();
        var sync = Start(browser);
        Visit("A", "B");
        browser.Log.Clear();
        var release = HoldFirstPage();
        navigation.CanShowEntry = _ => false;
        browser.UserGoes(-1);
        var pending = sync.HandlePopAsync(browser.TakeNextPop());

        sync.Dispose();
        release.SetResult();
        await pending;

        Assert.IsEmpty(browser.Log, "Expected the browser to be left to whoever follows it now.");
    }

    [TestMethod]
    public void A_page_that_cannot_be_shown_must_show_the_current_page_again()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B");
        navigation.CanShowEntry = _ => false;

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "B" }, navigation.Restored, "Expected the page that was left halfway to be shown again.");
    }

    [TestMethod]
    public void A_page_that_cannot_be_restored_must_leave_the_address_of_what_is_shown()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B");
        navigation.CanShowEntry = _ => false;
        navigation.Restoring = ShowOutcome.Failed;
        navigation.ShownRoute = RouteOf("Shell");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreEqual("Shell", journal.Current!.Path, "Expected the journal to record what is shown.");
        Assert.AreEqual("/Shell", browser.Paths[browser.Index], "Expected the address of what is shown.");
        Assert.AreEqual(1, browser.Index, "Expected the browser at the entry of the page that failed to stay.");
    }

    [TestMethod]
    public void A_page_that_a_later_move_gave_up_while_it_was_shown_again_must_not_be_recorded()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        navigation.CanShowEntry = _ => false;
        navigation.Restoring = ShowOutcome.Superseded;
        navigation.ShownRoute = RouteOf("Shell");

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "A", "B", "C" }, journal.Entries.Select(entry => entry.Path), "Expected the entry of the page to stay for Forward.");
        Assert.AreEqual("C", journal.Current!.Path, "Expected the journal to be left to the later move.");
    }

    [TestMethod]
    public void A_move_that_a_listener_makes_while_the_journal_follows_the_browser_must_move_the_browser()
    {
        var browser = new FakeBrowserHistory();
        using var sync = Start(browser);
        Visit("A", "B", "C");
        var isMoved = false;
        journal.Changed += (_, e) =>
        {
            if (isMoved || e.Change != JournalChange.Moved) return;
            isMoved = true;
            journal.Move(-1);
        };

        browser.UserGoes(-1);
        browser.DeliverPops();

        Assert.AreEqual(0, journal.CurrentIndex, "Expected the listener to move the journal on.");
        Assert.AreEqual(0, browser.Index, "Expected the browser to follow the move of the listener.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void A_browser_page_that_a_listener_of_the_journal_completes_must_not_move_the_browser_again(bool isToldBeforeTheSynchronization)
    {
        var browser = new FakeBrowserHistory();
        var page = new TaskCompletionSource();
        void CompletePage(object? sender, JournalChangedEventArgs e)
        {
            if (e.Change == JournalChange.Moved) page.TrySetResult();
        }
        if (isToldBeforeTheSynchronization) journal.Changed += CompletePage;
        using var sync = Start(browser);
        if (!isToldBeforeTheSynchronization) journal.Changed += CompletePage;
        Visit("A", "B", "C");
        navigation.Delay = () => page.Task;
        browser.UserGoes(-2);
        browser.DeliverPops();

        journal.Move(-1);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "replace /A", "push /B", "push /C" }, browser.Log, "Expected the move that follows the browser not to be written back to it.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the journal to follow the browser.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void A_page_recorded_by_the_time_a_listener_completes_the_browser_page_must_start_the_history_anew(bool isToldBeforeTheSynchronization)
    {
        var browser = new FakeBrowserHistory();
        var page = new TaskCompletionSource();
        void CompletePage(object? sender, JournalChangedEventArgs e)
        {
            if (e.Entry?.Path == "B2") page.TrySetResult();
        }
        if (isToldBeforeTheSynchronization) journal.Changed += CompletePage;
        using var sync = Start(browser);
        if (!isToldBeforeTheSynchronization) journal.Changed += CompletePage;
        Visit("A", "B");
        navigation.Delay = () => page.Task;
        browser.UserGoes(-1);
        browser.DeliverPops();

        journal.Record(RouteOf("B2"), HistoryMode.Replace);
        browser.DeliverPops();

        Assert.AreSequenceEqual(new[] { "replace /A", "push /B", "replace /A" }, browser.Log, "Expected the history to start anew at the entry of the browser.");
        Assert.AreEqual("A", Assert.ContainsSingle(journal.Entries, "Expected no entry that the browser does not have.").Path, "Expected the page of the browser.");
    }

    [TestMethod]
    public void A_page_that_a_listener_records_while_another_page_is_announced_must_be_written_after_that_page()
    {
        var browser = new FakeBrowserHistory();
        // It is told before the synchronization is, so the page of the listener is announced inside the announcement of B
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path == "B") journal.Record(RouteOf("C"), HistoryMode.Push);
        };
        using var sync = Start(browser);

        Visit("A", "B");

        Assert.AreSequenceEqual(new[] { "/A", "/B", "/C" }, browser.Paths, "Expected the pages in the order of the journal, so that Back and Forward lead where the journal does.");
        Assert.AreEqual(2, browser.Index, "Expected the browser at the page that the listener recorded.");
    }

    [TestMethod]
    public void A_page_that_a_listener_records_must_reach_the_browser_when_another_listener_throws()
    {
        var browser = new FakeBrowserHistory();
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path == "B") journal.Record(RouteOf("C"), HistoryMode.Push);
        };
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path == "B") throw new InvalidOperationException("The listener failed");
        };
        using var sync = Start(browser);
        Visit("A");

        Assert.ThrowsExactly<InvalidOperationException>(() => Visit("B"));

        Assert.AreSequenceEqual(new[] { "/A", "/B", "/C" }, browser.Paths, "Expected the browser to hold the pages of the journal.");
    }

    [TestMethod]
    public void A_stopped_synchronization_must_not_touch_the_browser()
    {
        var browser = new FakeBrowserHistory();
        var sync = Start(browser);
        sync.Dispose();

        Visit("A");

        Assert.IsEmpty(browser.Log, "Expected a window that closed to leave the browser alone.");
    }

    [TestMethod]
    [DataRow("A/B", "/", "/A/B")]
    [DataRow("A/B", "/console/", "/console/A/B")]
    [DataRow("A/B", "/console", "/console/A/B")]
    [DataRow("Building/a b/!AddAsset", "/", "/Building/a%20b/!AddAsset")]
    [DataRow("Building/a%2Fb/Menu", "/", "/Building/a%2Fb/Menu")]
    public void BrowserHistoryUrl_must_write_the_route_under_the_base_path(string route, string basePath, string expected)
    {
        Assert.AreEqual(expected, BrowserHistoryUrl.Create(route, basePath), "Expected the path of the address.");
    }

    [TestMethod]
    [DataRow("Building/a%2Fb/Menu")]
    [DataRow("Building/50%25/Menu")]
    [DataRow("Building/why%3F/Menu")]
    [DataRow("Building/%21x/Menu")]
    [DataRow("Building/%21!private/Menu")]
    [DataRow("Building/%21/Menu")]
    [DataRow("Building/a b/Menu/!AddAsset")]
    [DataRow("Building/./Menu")]
    [DataRow("Building/../Menu")]
    [DataRow("Building/*./Menu")]
    public void The_address_of_a_route_must_read_back_as_the_same_route(string route)
    {
        var address = new Uri("https://console.example.com" + BrowserHistoryUrl.Create(route, "/"));

        var read = DeepLinkMapper.ToRoutePath(address, new NavigationOptions());

        Assert.AreEqual(route, read, "Expected the link of the address to name the same pages and values, and a value that starts with the dialog qualifier not to become a dialog.");
    }
}
