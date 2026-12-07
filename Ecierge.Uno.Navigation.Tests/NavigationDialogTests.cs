namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;
using Ecierge.Uno.Navigation.Tests.Doubles;

using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dialogs and the history. By default an open dialog is an entry of the history, so going back closes it; with
/// <see cref="NavigationOptions.DialogsInHistory"/> off the history holds the page below the dialog.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class NavigationDialogTests
{
    private static string[] Paths(NavigationTestHost host) => host.Root.Journal.Entries.Select(e => e.Path).ToArray();

    private static FakeDialogNavigator Dialog(NavigationTestHost host)
    {
        var dialog = host.Root.LeafNavigator as FakeDialogNavigator;
        Assert.IsNotNull(dialog, "Expected the dialog to be the innermost region.");
        return dialog;
    }

    /// <summary>Opens the menu of building b1 and then the dialog AddAsset over it.</summary>
    private static async Task<(NavigationTestHost Host, FakeNavigator Layout)> OpenMenuWithDialog(bool dialogsInHistory)
    {
        var host = TestRoutes.CreateHost(
            new BuildingServer(),
            configureOptions: options => options with { DialogsInHistory = dialogsInHistory });
        await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        var response = await layout.NavigateRouteAsync(typeof(NavigationDialogTests), "!AddAsset");
        Assert.IsTrue(response.Success, "Expected the dialog to open.");
        return (host, layout);
    }

    [TestMethod]
    public async Task Closing_a_dialog_must_not_move_back_to_a_page_whose_name_differs_only_in_case()
    {
        using var host = NavigationTestHost.Create((views, _, routes) =>
        {
            views.Register(new ViewMap<PageView>());
            routes.Register((v, _) => [
                new NameSegment("login", v[typeof(PageView)]),
                new NameSegment("Login", v[typeof(PageView)], nested: [new DialogSegment("Confirm", v[typeof(PageView)])])
            ]);
        });
        await host.Root.NavigateRouteAsync(this, "login");
        await host.Root.NavigateRouteAsync(this, "Login/!Confirm");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "login", "Login" }, Paths(host), "Expected the entry of the dialog to give way to the page that is shown, which is not the page before it.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the page under the dialog to be current.");
    }

    [TestMethod]
    public async Task A_dialog_that_was_not_loaded_must_be_closed_and_shown_when_the_navigation_is_repeated()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(typeof(NavigationDialogTests), "Building/b1/Menu");
        var layout = (FakeNavigator)host.Root.ChildNavigator!;
        host.Plan.NeverLoads = segment => segment.Name == "AddAsset";
        var failed = await layout.NavigateRouteAsync(typeof(NavigationDialogTests), "!AddAsset") as NavigationFailedResponse;
        Assert.IsNotNull(failed?.Retry, "Expected the navigation to fail and to offer a repeat.");
        Assert.IsNotInstanceOfType<FakeDialogNavigator>(host.Root.LeafNavigator, "Expected the dialog that was not loaded to be closed.");
        host.Plan.NeverLoads = _ => false;

        var response = await failed.Retry();

        Assert.IsTrue(response.Success, "Expected the repeated navigation to succeed.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be shown again.");
    }

    [TestMethod]
    public async Task A_dialog_must_be_an_entry_of_the_history_by_default()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu", "Building/b1/Menu/!AddAsset" }, Paths(host), "Expected the open dialog to be a step of the history.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be open.");
    }

    [TestMethod]
    public async Task Going_back_must_close_a_dialog_that_is_an_entry_and_keep_the_page_below()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        var pagesBefore = layout.Requests.Count;

        var response = await layout.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.AreEqual(1, dialog.CloseCount, "Expected the dialog to be closed once.");
        Assert.HasCount(pagesBefore, layout.Requests, "Expected the page below the dialog, which is right, not to be created again.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to move to the page.");
        Assert.AreSame(layout, host.Root.LeafNavigator, "Expected the page to be the innermost region again.");
    }

    [TestMethod]
    public async Task Going_back_over_a_dialog_must_announce_the_change_once_with_the_position_already_moved()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        var seen = new List<string?>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => seen.Add(host.Root.Journal.Current?.Path);

        await layout.GoBackAsync(this);

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, seen, "Expected one announcement, although only the dialog closed, and the entry of the page to be current by then.");
    }

    [TestMethod]
    public async Task NavigateToAsync_must_announce_a_route_that_only_closes_a_dialog()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;
        var announced = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => announced.Add(host.Root.ActualRoute.ToPath());

        var response = await host.Root.NavigateToAsync(this, host.Root.ParseRoute("Building/b1/Menu"));

        Assert.IsTrue(response.Success, "Expected the dialog to close.");
        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, announced, "Expected one announcement, which finds the page and not the dialog.");
    }

    [TestMethod]
    public async Task Going_forward_must_open_the_dialog_again()
    {
        var (host, layout) = await OpenMenuWithDialog(true);
        using var _ = host;
        await layout.GoBackAsync(this);

        var response = await layout.GoForwardAsync(this);

        Assert.IsTrue(response.Success, "Expected the dialog to open again.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected a dialog over the page.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position of the dialog entry.");
    }

    [TestMethod]
    public async Task Closing_the_dialog_with_its_own_buttons_must_move_the_history_back()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;

        Dialog(host).CloseByUser();

        Assert.AreEqual("Building/b1/Menu", host.Root.Journal.Current!.Path, "Expected the page below the dialog to be the current entry.");
        Assert.IsTrue(host.Root.Journal.CanGoForward, "Expected the dialog to be available through Forward.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_was_opened_with_its_page_must_show_the_page_in_the_entry_of_both()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Login", "Building/b1/Menu" }, Paths(host), "Expected the entry of the dialog to show the page that is left.");
        Assert.AreEqual(1, host.Root.Journal.CurrentIndex, "Expected the position to stay with the page that is shown, not to return to the login.");
        Assert.IsFalse(host.Root.Journal.CanGoForward, "Expected no entry ahead, as the dialog was replaced.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_was_opened_with_its_page_as_the_first_entry_must_show_the_page_in_that_entry()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the only entry not to keep the dialog that is closed.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position to stay.");
    }

    [TestMethod]
    public async Task Closing_the_dialog_after_the_history_moved_on_must_not_move_it_back()
    {
        var (host, _) = await OpenMenuWithDialog(true);
        using var _ = host;
        var dialog = Dialog(host);
        host.Root.Journal.Record(host.Root.ParseRoute("Login"), HistoryMode.Push);

        dialog.CloseByUser();

        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected a dialog that is not the current entry to leave the position alone.");
    }

    [TestMethod]
    public async Task A_dialog_must_not_be_an_entry_when_the_option_is_off()
    {
        var (host, _) = await OpenMenuWithDialog(false);
        using var _ = host;

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history to hold the page below the dialog.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog to be open all the same.");
    }

    [TestMethod]
    public async Task Going_back_with_a_dialog_that_is_not_an_entry_must_close_it_and_show_the_previous_page()
    {
        var (host, layout) = await OpenMenuWithDialog(false);
        using var _ = host;
        await layout.NavigateRouteAsync(this, "/Login");
        await host.Root.NavigateRouteAsync(this, "Building/b1/Assets");
        var layout2 = (FakeNavigator)host.Root.ChildNavigator!;
        await layout2.NavigateRouteAsync(this, "!AddAsset");
        var dialog = Dialog(host);

        var response = await layout2.GoBackAsync(this);

        Assert.IsTrue(response.Success, "Expected going back to succeed.");
        Assert.AreEqual(1, dialog.CloseCount, "Expected the dialog to be closed, as its page is replaced.");
        Assert.AreEqual("Login", host.Root.Journal.Current!.Path, "Expected the page before the page below the dialog.");
    }

    [TestMethod]
    public async Task Closing_a_dialog_that_is_not_an_entry_must_leave_the_history_alone()
    {
        var (host, _) = await OpenMenuWithDialog(false);
        using var _ = host;

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu" }, Paths(host), "Expected the history not to change.");
        Assert.AreEqual(0, host.Root.Journal.CurrentIndex, "Expected the position not to move.");
    }

    [TestMethod]
    public async Task A_route_text_with_a_dialog_must_open_the_dialog_over_the_page()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());

        var response = await host.Root.NavigateRouteAsync(this, "Building/b1/Menu/!AddAsset");

        Assert.IsTrue(response.Success, "Expected the page and the dialog to open.");
        Assert.IsTrue(Dialog(host).IsOpen, "Expected the dialog over the page.");
        Assert.AreEqual("Building/b1/Menu/!AddAsset", host.Root.Journal.Current!.Path, "Expected the dialog to be in the location.");
    }

    [TestMethod]
    public async Task A_dialog_that_does_not_exist_must_not_be_found()
    {
        using var host = TestRoutes.CreateHost(new BuildingServer());
        await host.Root.NavigateRouteAsync(this, "Building/b1/Menu");

        Assert.IsFalse(host.Root.TryParseRoute("Building/b1/Menu/!Unknown", null, out _), "Expected a dialog of no region to be refused.");
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Closing_a_dialog_with_its_own_buttons_must_announce_the_page_once(bool dialogsInHistory)
    {
        var (host, _) = await OpenMenuWithDialog(dialogsInHistory);
        using var _ = host;
        var seen = new List<string>();
        host.Services.GetRequiredService<IRouteNotifier>().RouteChanged += (s, e) => seen.Add($"{host.Root.ActualRoute.ToPath()} {host.Root.Journal.Current?.Path}");

        Dialog(host).CloseByUser();

        Assert.AreSequenceEqual(new[] { "Building/b1/Menu Building/b1/Menu" }, seen, "Expected one announcement, with the page shown and current in the history.");
    }
}
