namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationJournalTests
{
    public TestContext TestContext { get; set; } = null!;

    private static Routing.Route RouteOf(string name) => Routing.Route.Empty.Add(new NameSegment(name));

    private static List<JournalChangedEventArgs> Listen(NavigationJournal journal)
    {
        var changes = new List<JournalChangedEventArgs>();
        journal.Changed += (_, args) => changes.Add(args);
        return changes;
    }

    [TestMethod]
    public void A_new_journal_must_be_empty()
    {
        var journal = new NavigationJournal();

        Assert.IsEmpty(journal.Entries, "Expected no entries before the first visit.");
        Assert.AreEqual(-1, journal.CurrentIndex, "Expected no position in an empty journal.");
        Assert.IsNull(journal.Current, "Expected no current entry in an empty journal.");
        Assert.IsFalse(journal.CanGoBack, "Expected nothing to go back to.");
        Assert.IsFalse(journal.CanGoForward, "Expected nothing to go forward to.");
    }

    [TestMethod]
    public void Record_must_push_the_first_entry_and_make_it_current()
    {
        var journal = new NavigationJournal();
        var changes = Listen(journal);

        var entry = journal.Record(RouteOf("A"), HistoryMode.Push);

        Assert.IsNotNull(entry, "Expected the recorded entry.");
        Assert.AreEqual("A", entry.Path, "Expected the entry to hold the text of the route.");
        Assert.AreSame(entry, journal.Current, "Expected the new entry to be current.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the position of the first entry.");
        Assert.AreEqual(JournalChange.Pushed, Assert.ContainsSingle(changes, "Expected one change.").Change, "Expected the change to be a push.");
        Assert.IsFalse(journal.CanGoBack, "Expected nothing before the first entry.");
    }

    [TestMethod]
    public void Record_must_tell_pages_apart_whose_names_differ_only_in_case()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("login"), HistoryMode.Push);

        journal.Record(RouteOf("Login"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "login", "Login" }, journal.Entries.Select(e => e.Path), "Expected two pages, because the names of segments are told apart by case.");
    }

    [TestMethod]
    public void Record_must_push_entries_in_the_order_of_the_visits()
    {
        var journal = new NavigationJournal();

        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        journal.Record(RouteOf("C"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "A", "B", "C" }, journal.Entries.Select(e => e.Path), "Expected the oldest entry first.");
        Assert.AreEqual(2, journal.CurrentIndex, "Expected the last visit to be current.");
        Assert.IsTrue(journal.CanGoBack, "Expected entries before the current one.");
        Assert.IsFalse(journal.CanGoForward, "Expected no entries after the current one.");
    }

    [TestMethod]
    public void Record_must_keep_the_current_entry_when_the_path_is_equal_and_use_the_fresher_route()
    {
        var journal = new NavigationJournal();
        var first = journal.Record(RouteOf("A"), HistoryMode.Push);
        var changes = Listen(journal);
        var fresher = RouteOf("A");

        var again = journal.Record(fresher, HistoryMode.Push);

        Assert.IsNotNull(first, "Expected the first entry.");
        Assert.IsNotNull(again, "Expected the entry to be returned.");
        Assert.AreEqual(first.Id, again.Id, "Expected the same entry, not a new one.");
        Assert.HasCount(1, journal.Entries, "Expected the journal not to grow for the same location.");
        Assert.AreSame(fresher, journal.Current!.Route, "Expected the entry to hold the route of the last visit.");
        Assert.IsEmpty(changes, "Expected the browser history to need no change for the same location.");
    }

    [TestMethod]
    public void Record_must_treat_paths_that_differ_in_case_only_as_the_same_location()
    {
        var journal = new NavigationJournal();
        var data = new DataSegment("BuildingInfo", null, true);
        _ = new NameSegment("Building", null, data);
        journal.Record(Routing.Route.Empty.Add(data, "3F2A"), HistoryMode.Push);

        journal.Record(Routing.Route.Empty.Add(data, "3f2a"), HistoryMode.Push);

        Assert.HasCount(1, journal.Entries, "Expected an id in another case to be the same location.");
    }

    [TestMethod]
    public void Record_with_Replace_must_swap_the_current_entry()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("Login"), HistoryMode.Push);
        var changes = Listen(journal);

        var entry = journal.Record(RouteOf("Home"), HistoryMode.Replace);

        Assert.AreSequenceEqual(new[] { "Home" }, journal.Entries.Select(e => e.Path), "Expected the redirect to leave no trace of the page it replaced.");
        Assert.AreSame(entry, journal.Current, "Expected the new entry to be current.");
        Assert.AreEqual(JournalChange.Replaced, Assert.ContainsSingle(changes).Change, "Expected the change to be a replacement.");
        Assert.IsFalse(journal.CanGoBack, "Expected Back not to return to the replaced page.");
    }

    [TestMethod]
    public void Record_with_Replace_must_push_into_an_empty_journal()
    {
        var journal = new NavigationJournal();
        var changes = Listen(journal);

        journal.Record(RouteOf("Home"), HistoryMode.Replace);

        Assert.HasCount(1, journal.Entries, "Expected the first entry.");
        Assert.AreEqual(JournalChange.Pushed, Assert.ContainsSingle(changes).Change, "Expected a push, as there was nothing to replace.");
    }

    [TestMethod]
    public void Record_with_Skip_must_leave_the_journal_alone()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        var changes = Listen(journal);

        var entry = journal.Record(RouteOf("B"), HistoryMode.Skip);

        Assert.IsNull(entry, "Expected no entry for a navigation that is not kept.");
        Assert.HasCount(1, journal.Entries, "Expected the journal not to change.");
        Assert.IsEmpty(changes, "Expected no change to be announced.");
    }

    [TestMethod]
    public void Record_with_Reset_must_leave_only_the_new_entry()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        journal.MoveTo(0);

        var entry = journal.Record(RouteOf("Login"), HistoryMode.Reset);

        Assert.AreSequenceEqual(new[] { "Login" }, journal.Entries.Select(e => e.Path), "Expected the pages before and after the position to be gone.");
        Assert.AreSame(entry, journal.Current, "Expected the new entry to be current.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the new entry to be the first.");
        Assert.IsFalse(journal.CanGoBack || journal.CanGoForward, "Expected nothing to go to.");
    }

    [TestMethod]
    public void Record_with_Reset_must_announce_that_the_journal_was_cleared_and_then_the_new_entry()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.Record(RouteOf("Login"), HistoryMode.Reset);

        Assert.AreSequenceEqual(new[] { JournalChange.Cleared, JournalChange.Pushed }, changes.Select(c => c.Change), "Expected what clearing and then pushing announce.");
        Assert.AreEqual(1, changes[0].PreviousIndex, "Expected the position that the journal was cleared from.");
        Assert.AreEqual(0, changes[1].Index, "Expected the new entry to be the first.");
        Assert.AreEqual(-1, changes[1].PreviousIndex, "Expected nothing before the new entry.");
    }

    [TestMethod]
    public void Record_with_Reset_must_only_push_into_an_empty_journal()
    {
        var journal = new NavigationJournal();
        var changes = Listen(journal);

        journal.Record(RouteOf("Login"), HistoryMode.Reset);

        Assert.AreEqual(JournalChange.Pushed, Assert.ContainsSingle(changes).Change, "Expected nothing to be cleared.");
        Assert.HasCount(1, journal.Entries, "Expected the first entry.");
    }

    [TestMethod]
    public void Record_with_Reset_must_make_a_new_entry_of_the_location_that_is_current()
    {
        var journal = new NavigationJournal();
        var before = journal.Record(RouteOf("Login"), HistoryMode.Push);
        var changes = Listen(journal);

        var after = journal.Record(RouteOf("Login"), HistoryMode.Reset);

        Assert.AreNotEqual(before!.Id, after!.Id, "Expected the entry of the browser history that was kept to find no entry of the new history.");
        Assert.AreSequenceEqual(new[] { JournalChange.Cleared, JournalChange.Pushed }, changes.Select(c => c.Change), "Expected the same location not to be taken for the page that is shown.");
    }

    [TestMethod]
    public void Record_must_drop_the_entries_ahead_of_the_position()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        journal.Record(RouteOf("C"), HistoryMode.Push);
        journal.MoveTo(0);

        journal.Record(RouteOf("D"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "A", "D" }, journal.Entries.Select(e => e.Path), "Expected a new visit to cut off the forward history.");
        Assert.IsFalse(journal.CanGoForward, "Expected nothing to go forward to.");
    }

    [TestMethod]
    public void Record_must_drop_the_oldest_entry_when_the_capacity_is_exceeded()
    {
        var journal = new NavigationJournal(3);
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        journal.Record(RouteOf("C"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.Record(RouteOf("D"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "B", "C", "D" }, journal.Entries.Select(e => e.Path), "Expected the oldest entry to go.");
        Assert.AreEqual(2, journal.CurrentIndex, "Expected the position to follow the entries that moved.");
        Assert.AreEqual(1, Assert.ContainsSingle(changes).PreviousIndex, "Expected the previous position to be where the previous page is now.");
    }

    [TestMethod]
    public void Record_must_not_repeat_an_id_after_the_journal_was_cleared()
    {
        var journal = new NavigationJournal();
        var before = journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Clear();

        var after = journal.Record(RouteOf("A"), HistoryMode.Push);

        Assert.AreNotEqual(before!.Id, after!.Id, "Expected an entry of the browser history that was kept to find no entry of the new journal.");
    }

    [TestMethod]
    public void Record_must_tell_the_new_and_the_previous_position()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.Record(RouteOf("B"), HistoryMode.Push);

        var change = Assert.ContainsSingle(changes, "Expected one change to be announced.");
        Assert.AreEqual(1, change.Index, "Expected the position of the new entry.");
        Assert.AreEqual(0, change.PreviousIndex, "Expected the position it came from.");
        Assert.AreEqual("B", change.Entry!.Path, "Expected the new entry.");
    }

    [TestMethod]
    public void Move_must_change_the_position_and_announce_it()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.Move(-1);

        Assert.AreEqual("A", journal.Current!.Path, "Expected the previous entry to be current.");
        Assert.IsTrue(journal.CanGoForward, "Expected the entry that was left to be ahead.");
        var change = Assert.ContainsSingle(changes, "Expected one change to be announced.");
        Assert.AreEqual(JournalChange.Moved, change.Change, "Expected a move.");
        Assert.AreEqual(1, change.PreviousIndex, "Expected the position it came from.");
    }

    [TestMethod]
    [DataRow(-1)]
    [DataRow(2)]
    public void MoveTo_must_refuse_a_position_outside_of_the_journal(int index)
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);

        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => journal.MoveTo(index), "Expected a position with no entry to be refused.");
        Assert.AreEqual(1, journal.CurrentIndex, "Expected the position not to change.");
    }

    [TestMethod]
    public void MoveTo_the_current_position_must_not_announce_a_change()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.MoveTo(0);

        Assert.IsEmpty(changes, "Expected no change when nothing moved.");
    }

    [TestMethod]
    public void TryMoveTo_must_find_an_entry_by_its_id()
    {
        var journal = new NavigationJournal();
        var first = journal.Record(RouteOf("A"), HistoryMode.Push)!;
        journal.Record(RouteOf("B"), HistoryMode.Push);

        Assert.IsTrue(journal.TryMoveTo(first.Id), "Expected the entry to be found.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the position of the entry.");
        Assert.IsFalse(journal.TryMoveTo(long.MaxValue), "Expected an id from the earlier run of the application not to be found.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the position not to change.");
    }

    [TestMethod]
    public void Clear_must_remove_the_entries_and_announce_it_once()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);
        var changes = Listen(journal);

        journal.Clear();
        journal.Clear();

        Assert.IsEmpty(journal.Entries, "Expected no entries.");
        Assert.AreEqual(-1, journal.CurrentIndex, "Expected no position.");
        var change = Assert.ContainsSingle(changes, "Expected one change; clearing an empty journal changes nothing.");
        Assert.AreEqual(JournalChange.Cleared, change.Change, "Expected the change to be a clear.");
        Assert.IsNull(change.Entry, "Expected no current entry after the clear.");
    }

    [TestMethod]
    public void A_change_that_a_listener_makes_while_it_is_told_of_another_must_reach_every_listener_after_that_one()
    {
        var journal = new NavigationJournal();
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path == "B") journal.Record(RouteOf("C"), HistoryMode.Push);
        };
        var changes = Listen(journal);

        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Record(RouteOf("B"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "A", "B", "C" }, changes.Select(change => change.Entry!.Path), "Expected the listener that is told later to hear of the changes in the order in which they were made.");
        Assert.AreSequenceEqual(new[] { "A", "B", "C" }, journal.Entries.Select(entry => entry.Path), "Expected the change of the listener to be recorded.");
    }

    [TestMethod]
    public void A_change_that_a_listener_makes_while_a_reset_is_announced_must_follow_the_whole_reset()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        journal.Changed += (_, e) =>
        {
            if (e.Change == JournalChange.Cleared) journal.Record(RouteOf("C"), HistoryMode.Push);
        };
        var changes = Listen(journal);

        journal.Record(RouteOf("B"), HistoryMode.Reset);

        Assert.AreSequenceEqual(new[] { "Cleared ", "Pushed B", "Pushed C" }, changes.Select(change => $"{change.Change} {change.Entry?.Path}"), "Expected the change of the listener after the clear and the entry of the reset.");
    }

    [TestMethod]
    public void A_listener_that_throws_must_not_keep_any_listener_from_the_changes_that_were_made()
    {
        var journal = new NavigationJournal();
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path == "B") journal.Record(RouteOf("C"), HistoryMode.Push);
        };
        journal.Changed += (_, e) =>
        {
            if (e.Entry?.Path is "B" or "C") throw new InvalidOperationException("The listener failed at " + e.Entry.Path);
        };
        var changes = Listen(journal);
        journal.Record(RouteOf("A"), HistoryMode.Push);

        var failure = Assert.ThrowsExactly<InvalidOperationException>(() => journal.Record(RouteOf("B"), HistoryMode.Push));
        journal.Record(RouteOf("D"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "A", "B", "C", "D" }, changes.Select(change => change.Entry!.Path), "Expected the listener behind the one that throws to hear of every change.");
        Assert.AreEqual("The listener failed at B", failure.Message, "Expected the first failure to reach whoever made the change.");
    }

    [TestMethod]
    public async Task A_change_of_another_thread_must_reach_every_listener_after_the_earlier_change()
    {
        var journal = new NavigationJournal();
        using var isBusy = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        journal.Changed += (_, e) =>
        {
            if (e.Entry!.Path != "A") return;

            isBusy.Set();
            release.Wait(TimeSpan.FromSeconds(10), TestContext.CancellationToken);
        };
        var changes = Listen(journal);
        var first = Task.Run(() => journal.Record(RouteOf("A"), HistoryMode.Push), TestContext.CancellationToken);
        Assert.IsTrue(isBusy.Wait(TimeSpan.FromSeconds(10), TestContext.CancellationToken), "Expected the listener to be told of the first page.");

        try
        {
            // Returns although the listener is still busy: a change that waited for the listeners of another thread
            // could wait for ever, as one of them can wait for this thread
            journal.Record(RouteOf("B"), HistoryMode.Push);

            Assert.IsEmpty(changes, "Expected no listener to hear of the second page before the first one.");
        }
        finally
        {
            release.Set();
        }

        await first;

        Assert.AreSequenceEqual(new[] { "A", "B" }, changes.Select(change => change.Entry!.Path), "Expected the changes in the order in which they were made.");
    }

    [TestMethod]
    public void The_changes_of_several_threads_must_reach_a_listener_one_after_another_in_their_order()
    {
        var journal = new NavigationJournal(1000);
        var changes = Listen(journal);
        var told = 0;
        var isToldTwiceAtOnce = false;
        journal.Changed += (_, _) =>
        {
            isToldTwiceAtOnce |= Interlocked.Increment(ref told) > 1;
            Interlocked.Decrement(ref told);
        };

        Parallel.For(0, 500, i => journal.Record(RouteOf("Page" + i), HistoryMode.Push));

        Assert.AreSequenceEqual(journal.Entries.Select(entry => entry.Id), changes.Select(change => change.Entry!.Id), "Expected every page once, in the order of the journal.");
        Assert.IsFalse(isToldTwiceAtOnce, "Expected the listener not to be told of two changes at the same time.");
    }

    [TestMethod]
    public void Entries_must_be_a_copy_that_later_visits_do_not_change()
    {
        var journal = new NavigationJournal();
        journal.Record(RouteOf("A"), HistoryMode.Push);
        var snapshot = journal.Entries;

        journal.Record(RouteOf("B"), HistoryMode.Push);

        Assert.HasCount(1, snapshot, "Expected the earlier list not to grow.");
    }

    [TestMethod]
    public void Every_journal_must_have_its_own_session_id()
    {
        Assert.AreNotEqual(new NavigationJournal().SessionId, new NavigationJournal().SessionId, "Expected the browser to tell an entry of an earlier run from its own.");
    }

    [TestMethod]
    public void A_journal_must_keep_at_least_one_entry()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new NavigationJournal(0), "Expected a journal that keeps nothing to be refused.");
    }

    [TestMethod]
    public void Record_must_be_safe_to_call_from_several_threads()
    {
        var journal = new NavigationJournal(1000);

        Parallel.For(0, 200, i => journal.Record(RouteOf("Page" + i), HistoryMode.Push));

        Assert.HasCount(200, journal.Entries, "Expected every different location to be kept.");
        Assert.HasCount(200, journal.Entries.Select(e => e.Id).Distinct().ToArray(), "Expected every entry to have its own id.");
    }

    [TestMethod]
    public void Concurrent_moves_must_all_count()
    {
        var journal = new NavigationJournal(1000);
        for (var i = 0; i < 1000; i++) journal.Record(RouteOf("Page" + i), HistoryMode.Push);

        Parallel.For(0, 999, _ => journal.Move(-1));

        Assert.AreEqual(0, journal.CurrentIndex, "Expected every move back to be applied to the position that the one before it left.");
    }

    [TestMethod]
    public void A_page_that_is_recorded_again_must_not_keep_the_route_that_could_not_be_shown_below_it()
    {
        var journal = new NavigationJournal();
        journal.RecordShown(RouteOf("A"), HistoryMode.Push, requestedPath: "A/B");
        var changes = Listen(journal);

        journal.RecordShown(RouteOf("A"), HistoryMode.Push);
        journal.RecordShown(RouteOf("A"), HistoryMode.Push);

        Assert.IsNull(journal.Current!.RequestedPath, "Expected the page to be all that was asked for.");
        Assert.HasCount(1, journal.Entries, "Expected no second entry of the same page.");
        var change = Assert.ContainsSingle(changes, "Expected one change, for the address of the entry.");
        Assert.AreEqual(JournalChange.Replaced, change.Change, "Expected the browser to be told to write the address again.");
    }

    [TestMethod]
    [DataRow("A/B", 1)]
    [DataRow("A/C", 2)]
    public void Only_the_page_that_an_entry_could_not_show_must_take_the_place_of_the_entry(string opened, int entries)
    {
        var journal = new NavigationJournal();
        journal.RecordShown(RouteOf("A"), HistoryMode.Push, requestedPath: "A/B");

        journal.RecordShown(RouteOf(opened), HistoryMode.Push);

        Assert.HasCount(entries, journal.Entries, "Expected a second entry only for a page that the first one was not asked to show.");
        Assert.AreEqual(opened, journal.Current!.Path, "Expected the opened page to be the current one.");
        Assert.IsNull(journal.Current.RequestedPath, "Expected nothing to be missing from the opened page.");
    }

    [TestMethod]
    public async Task Moving_to_an_entry_while_the_journal_changes_must_not_fail()
    {
        var journal = new NavigationJournal(2);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.CancellationToken);
        var changes = Task.Run(
            () =>
            {
                while (!stop.IsCancellationRequested)
                {
                    journal.Record(RouteOf("A"), HistoryMode.Push);
                    journal.Record(RouteOf("B"), HistoryMode.Push);
                    journal.Clear();
                }
            },
            TestContext.CancellationToken);

        try
        {
            for (var i = 0; i < 20000; i++)
            {
                if (journal.Entries is [var first, ..]) journal.TryMoveTo(first.Id);
            }
        }
        finally
        {
            await stop.CancelAsync();
        }

        await changes;
        journal.Record(RouteOf("C"), HistoryMode.Push);

        Assert.AreSequenceEqual(new[] { "C" }, journal.Entries.Select(entry => entry.Path), "Expected the journal to be usable after the moves: every round ends with an empty one.");
        Assert.AreEqual(0, journal.CurrentIndex, "Expected the position of the only entry.");
    }
}
