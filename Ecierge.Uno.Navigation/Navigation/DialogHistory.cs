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
        // The opening of the dialog may still wait to be recorded: recorded after this, it would make a dialog that is
        // gone the current entry
        await root.ServiceProvider.GetRequiredService<IRouteUpdater>().PublishPendingAsync(root);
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
    /// the application recorded the dialog itself. The entry of the dialog is replaced by the page then.
    /// </para>
    /// <para>
    /// A dialog that was shown over no page leaves nothing to show, and the history has no entry for that. It moves
    /// back all the same, or is emptied when it has only the entries of this dialog.
    /// </para>
    /// </remarks>
    /// <param name="dialogNavigator">The navigator of the dialog that was closed.</param>
    internal static void UpdateHistory(Navigator dialogNavigator)
    {
        var options = dialogNavigator.ServiceProvider.GetService<IOptions<NavigationOptions>>()?.Value;
        if (options is null || !options.DialogsInHistory) return;

        var dialogName = dialogNavigator.Region.Segment.Name;
        bool IsOfDialog(JournalEntry entry) => entry.Route.Segments.Any(step => step.IsDialog && step.Segment.Name == dialogName);

        var journal = dialogNavigator.Journal;
        if (journal.Current is not { } current || !IsOfDialog(current)) return;

        var shown = dialogNavigator.RootNavigator.ActualRoute;
        var entries = journal.Entries;
        // A dialog with pages of its own has an entry for each of them
        var before = journal.CurrentIndex - 1;
        while (before >= 0 && IsOfDialog(entries[before]) && entries[before].Route.WithoutDialog().IsSameLocationAs(shown)) before--;

        if (before >= 0 && (shown.Segments.IsEmpty || entries[before].Route.IsSameLocationAs(shown)))
            journal.MoveTo(before);
        else if (!shown.Segments.IsEmpty)
            journal.Record(shown, HistoryMode.Replace);
        else if (!journal.CanGoForward)
            journal.Clear();
    }
}
