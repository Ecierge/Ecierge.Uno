namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Navigators;

using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The dialogs of the sample app with their tabs, opened and closed by the navigation and by the user.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class NavigationDialogTests
{
    private const string PageRoute = "Main/Tab1";

    [TestMethod]
    public Task Going_back_and_forward_must_close_and_open_a_content_dialog_with_its_tab()
     => CheckGoingBackAndForwardAsync("!ContentDialog/Tab1");

    [TestMethod]
    public Task Going_back_and_forward_must_close_and_open_a_page_in_a_dialog_with_its_tab()
     => CheckGoingBackAndForwardAsync("!Dialog/Tab1");

    [TestMethod]
    public Task Going_back_and_forward_must_close_and_open_a_page_in_a_dialog_with_its_third_tab()
     => CheckGoingBackAndForwardAsync("!Dialog/Tab3");

    private async Task CheckGoingBackAndForwardAsync(string dialogRoute)
    {
        var navigator = await CreateRootNavigatorAsync();
        var withDialog = $"{PageRoute}/{dialogRoute}";

        try
        {
            var opened = await navigator.NavigateRouteAsync(this, withDialog);
            var routeWhenOpened = navigator.ActualRoute.ToPath();
            var back = await navigator.GoBackAsync(this);
            var routeAfterBack = navigator.ActualRoute.ToPath();
            var forward = await navigator.GoForwardAsync(this);

            Assert.IsTrue(opened.Success, $"Expected the region inside the dialog to show the tab. {ErrorsOf(opened)}");
            Assert.AreEqual(withDialog, routeWhenOpened, "Expected the dialog with its tab over the page.");
            Assert.IsTrue(back.Success, $"Expected going back to succeed. {ErrorsOf(back)}");
            Assert.AreEqual(PageRoute, routeAfterBack, "Expected going back to close only the dialog.");
            Assert.IsTrue(forward.Success, $"Expected the dialog to open again. {ErrorsOf(forward)}");
            Assert.AreEqual(withDialog, navigator.ActualRoute.ToPath(), "Expected the dialog with its tab again.");
        }
        finally
        {
            await CloseDialogAsync(navigator);
        }
    }

    [TestMethod]
    public async Task Closing_a_dialog_with_its_own_button_must_move_the_history_back_to_the_page_below_it()
    {
        var navigator = await CreateRootNavigatorAsync();
        await navigator.NavigateRouteAsync(this, $"{PageRoute}/!ContentDialog/Tab1");

        await CloseDialogAsync(navigator);

        Assert.AreEqual(PageRoute, navigator.ActualRoute.ToPath(), "Expected the page below the dialog.");
        Assert.AreEqual(PageRoute, navigator.Journal.Current?.Path, "Expected the page to be the current entry.");
        Assert.IsTrue(navigator.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    private static async Task<Navigator> CreateRootNavigatorAsync()
    {
        var root = new ContentControl();
        await UIHelper.Load(root);
        return TestRootRegion.Attach(root).Navigator;
    }

    /// <summary>
    /// Hides the dialog that is open, if there is one, which is what its buttons do.
    /// </summary>
    private static async Task CloseDialogAsync(Navigator navigator)
    {
        Navigator? current = navigator;
        while (current is not null and not IDialogNavigator) current = current.ChildNavigator;
        if (current?.Target is not ContentDialog dialog) return;

        var closed = new TaskCompletionSource();
        dialog.Closed += (_, _) => closed.TrySetResult();
        dialog.Hide();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await UIHelper.WaitForIdle();
    }

    private static string ErrorsOf(NavigationResponse response)
     => string.Join(" ", (response as NavigationFailedResponse)?.Errors ?? []);
}