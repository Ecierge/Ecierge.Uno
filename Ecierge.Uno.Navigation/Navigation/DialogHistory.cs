namespace Ecierge.Uno.Navigation;

using System.Linq;
using System.Threading.Tasks;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

/// <summary>
/// Keeps the history in step with the dialogs that the user closes.
/// </summary>
internal static class DialogHistory
{
    /// <summary>
    /// Brings the history in step with a dialog that the user closed with one of its own buttons, and announces the
    /// change of the route once, after the history moved.
    /// </summary>
    /// <remarks>
    /// The change is announced also when dialogs are not kept in the history, because the route that is shown changed.
    /// </remarks>
    /// <param name="dialogNavigator">The navigator of the dialog that was closed.</param>
    /// <returns>A task that completes when the change was announced.</returns>
    public static async ValueTask OnClosedByUserAsync(Navigator dialogNavigator)
    {
        var root = dialogNavigator.RootNavigator;
        // The opening of the dialog may still wait to be recorded, also for the end of an older navigation: recorded after
        // this, it would make a dialog that is gone the current entry
        await root.ServiceProvider.GetRequiredService<IRouteUpdater>().PublishPendingAsync(root, isOpenIncluded: true);
        await root.RunAsNavigationAsync(HistoryMode.Skip, NavigationMode.Back, _ =>
        {
            UpdateHistory(dialogNavigator);
            return new(new NavigationSuccessfulResponse(root.ActualRoute, root) { Mode = NavigationMode.Back });
        });
    }

    /// <summary>
    /// Makes the entry of the page the current one instead of the entry of the dialog. It does nothing when dialogs are
    /// not kept in the history, or when the current entry is not the entry of this dialog because a navigation has
    /// already moved on.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The dialog is detached from its parent when this is called, so the route that is shown is the one of the page.
    /// The history moves back to the entry of that page, which is before the entries of the dialog: a navigation that
    /// opens a page with a dialog records the page first (<see cref="NavigationJournal.RecordShown"/>). For example
    /// <c>Second/!Edit</c> is recorded as <c>Second</c> and <c>Second/!Edit</c>, and closing the dialog moves back to
    /// <c>Second</c>.
    /// </para>
    /// <para>
    /// The entry of the page can be missing: the history dropped it because it keeps a limited number of entries, or
    /// the application recorded the dialog itself. The page takes the place of the first entry of the dialog then, so that
    /// nothing before the page leads back into the dialog that is closed.
    /// </para>
    /// <para>
    /// A dialog that was shown over no page leaves nothing to show, and the history has no entry for that. It moves
    /// back all the same, or is emptied when it has only the entries of this dialog.
    /// </para>
    /// </remarks>
    /// <param name="dialogNavigator">The navigator of the dialog that was closed.</param>
    internal static void UpdateHistory(Navigator dialogNavigator)
     => UpdateHistory(dialogNavigator.RootNavigator, dialogNavigator.Region.Segment.Name);

    /// <summary>
    /// Moves on from the entry of a dialog that the history has just reached, when the user closed the dialog before
    /// that. The history was at another entry when the dialog was closed, so nothing has moved it yet.
    /// </summary>
    /// <remarks>
    /// Going back or forward moves the history only after everything of the entry is shown, and the dialog is open
    /// while the page inside it loads.
    /// </remarks>
    /// <param name="root">The root navigator of the window.</param>
    /// <param name="reached">The entry that the history has reached.</param>
    internal static void LeaveClosedDialog(Navigator root, JournalEntry reached)
    {
        if (reached.Route.Segments.FirstOrDefault(step => step.IsDialog) is { } dialog && !root.ActualRoute.Segments.Any(step => step.IsDialog))
            UpdateHistory(root, dialog.Segment.Name);
    }

    private static void UpdateHistory(Navigator root, string dialogName)
    {
        var options = root.ServiceProvider.GetService<IOptions<NavigationOptions>>()?.Value;
        if (options is null || !options.DialogsInHistory) return;

        bool IsOfDialog(JournalEntry entry) => entry.Route.Segments.Any(step => step.IsDialog && step.Segment.Name == dialogName);

        var journal = root.Journal;
        if (journal.Current is not { } current || !IsOfDialog(current)) return;

        var shown = root.ActualRoute;
        var entries = journal.Entries;
        // A dialog with pages of its own has an entry for each of them
        var before = journal.CurrentIndex - 1;
        while (before >= 0 && IsOfDialog(entries[before]) && entries[before].Route.WithoutDialog().IsSameLocationAs(shown)) before--;

        if (before >= 0 && (shown.Segments.IsEmpty || entries[before].Route.IsSameLocationAs(shown)))
            journal.MoveTo(before);
        else if (!shown.Segments.IsEmpty)
        {
            if (before + 1 < journal.CurrentIndex) journal.MoveTo(before + 1);
            journal.Record(shown, HistoryMode.Replace);
        }
        else if (!journal.CanGoForward)
            journal.Clear();
    }
}
