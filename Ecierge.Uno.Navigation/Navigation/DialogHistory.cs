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
        await root.RunAsNavigationAsync(HistoryMode.Skip, NavigationMode.Back, _ =>
        {
            UpdateHistory(dialogNavigator);
            return new(new NavigationSuccessfulResponse(root.ActualRoute, root) { Mode = NavigationMode.Back });
        });
    }

    // Makes the entry of the page the current one instead of the entry of the dialog. It does nothing when dialogs are
    // not kept in the history, or when the current entry is not the entry of this dialog because a navigation has
    // already moved on.
    //
    // The dialog is detached from its parent when this is called, so the route that is shown is the one of the page.
    // The history moves back when the entry before the dialog is that page, as when the dialog was opened over it. A
    // dialog that was opened together with its page, in one navigation, has no entry of the page before it, so the
    // entry of the dialog is replaced by the page. A dialog that was shown over no page leaves nothing to show, so its
    // entry goes when it is the only one.
    internal static void UpdateHistory(Navigator dialogNavigator)
    {
        var options = dialogNavigator.ServiceProvider.GetService<IOptions<NavigationOptions>>()?.Value;
        if (options is null || !options.DialogsInHistory) return;

        var journal = dialogNavigator.Journal;
        var dialogName = dialogNavigator.Region.Segment.Name;
        if (journal.Current is not { } current
            || !current.Route.Segments.Any(step => step.IsDialog && step.Segment.Name == dialogName))
            return;

        var shown = dialogNavigator.RootNavigator.ActualRoute;
        if (journal.CanGoBack && journal.Entries[journal.CurrentIndex - 1].Route.IsSameLocationAs(shown))
        {
            journal.Move(-1);
        }
        else if (!shown.Segments.IsEmpty)
        {
            journal.Record(shown, HistoryMode.Replace);
        }
        else if (journal.Entries.Count == 1)
        {
            journal.Clear();
        }
    }
}
