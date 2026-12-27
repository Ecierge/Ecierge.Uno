namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

using NavigationProperties = global::Ecierge.Uno.Navigation.Navigation;
using Region = global::Ecierge.Uno.Navigation.Regions.NavigationRegion;

/// <summary>
/// Navigation region lookups in a live tree: the marks that <see cref="NavigationProperties.AttachRegion"/> puts on the ancestors, the lookups after a region detaches and the walks across gaps in the logical tree.
/// </summary>
/// <remarks>
/// Every test builds root &gt; panel &gt; host under a root region with the routes of the sample app and attaches content of the host to the <c>Main</c> segment.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class NavigationRegionTests
{
    // A route under the root segment of the sample app; its nested segments are Tab1, Tab2 and Dialog, so Main cannot nest under Main.
    private const string MainSegment = "Main";

    [TestMethod]
    public async Task Detaching_a_region_must_remove_its_marks_from_the_ancestors()
    {
        var tree = await CreateTreeAsync();
        var first = await ShowInHostAsync(tree, new ContentControl());

        first.AttachRegion(MainSegment);

        var firstRegion = RegionOf(first);
        Assert.IsNotNull(firstRegion);
        Assert.AreSame(firstRegion, RegionOf(tree.Host), "AttachRegion marks the ancestors up to the boundary.");
        Assert.AreSame(firstRegion, RegionOf(tree.Panel), "AttachRegion marks the ancestors up to the boundary.");

        first.DetachRegion();

        Assert.IsNull(RegionOf(tree.Host), "The host keeps the mark of the detached region.");
        Assert.IsNull(RegionOf(tree.Panel), "The panel keeps the mark of the detached region.");
        Assert.AreSame(tree.RootRegion, RegionOf(tree.Root));
    }

    [TestMethod]
    public async Task Content_attached_after_the_old_content_detached_must_nest_under_the_region_above_the_host()
    {
        var tree = await CreateTreeAsync();
        var first = await ShowInHostAsync(tree, new ContentControl());
        first.AttachRegion(MainSegment);
        var second = await ShowInHostAsync(tree, new ContentControl());
        first.DetachRegion();

        second.AttachRegion(MainSegment);

        Assert.AreSame(tree.RootRegion, RegionOf(second)?.Parent);
    }

    [TestMethod]
    public async Task Replaced_content_must_nest_under_the_region_above_the_host()
    {
        var tree = await CreateTreeAsync();
        var events = new List<string>();
        var errors = new List<Exception>();
        var first = AttachOnLoaded(new ContentControl(), "first", events, errors);
        await ShowInHostAsync(tree, first);
        await UIHelper.WaitForIdle();

        var second = AttachOnLoaded(new ContentControl(), "second", events, errors);
        await ShowInHostAsync(tree, second);
        await Task.Delay(200);
        await UIHelper.WaitForIdle();

        var order = string.Join(", ", events);
        Assert.AreEqual(0, errors.Count, $"Events: {order}. Errors: {string.Join(" | ", errors)}");
        Assert.IsNull(RegionOf(first), $"The old content has not detached. Events: {order}");
        Assert.AreSame(tree.RootRegion, RegionOf(second)?.Parent, $"Events: {order}");
    }

    [TestMethod]
    public async Task Element_that_found_a_detached_region_must_search_again()
    {
        var tree = await CreateTreeAsync();
        var sibling = new Button();
        tree.Panel.Children.Add(sibling);
        var first = await ShowInHostAsync(tree, new ContentControl());
        await UIHelper.WaitForLoaded(sibling);

        first.AttachRegion(MainSegment);

        Assert.AreSame(RegionOf(first), sibling.FindNavigationRegion(), "The sibling resolves to the region that marked the panel.");

        first.DetachRegion();

        Assert.AreSame(tree.RootRegion, sibling.FindNavigationRegion());
    }

    [TestMethod]
    public async Task Child_of_an_open_popup_must_find_the_region_around_the_popup()
    {
        var tree = await CreateTreeAsync();
        var popupChild = new Border { Width = 10, Height = 10 };
        var popup = new Popup { Child = popupChild };
        tree.Panel.Children.Add(popup);
        var first = await ShowInHostAsync(tree, new ContentControl());
        first.AttachRegion(MainSegment);

        popup.XamlRoot = tree.Root.XamlRoot;
        popup.IsOpen = true;
        try
        {
            await UIHelper.WaitForLoaded(popupChild);

            // The child of an open popup has the popup as its logical parent and the root of the popups as its visual parent.
            Assert.AreSame(RegionOf(first), popupChild.FindNavigationRegion());
        }
        finally
        {
            popup.IsOpen = false;
        }
    }

    [TestMethod]
    public async Task Template_part_must_attach_under_the_region_around_the_templated_control()
    {
        var tree = await CreateTreeAsync();
        var templated = new ContentControl
        {
            Template = (ControlTemplate)XamlReader.Load(
                """
                <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                                 TargetType="ContentControl">
                  <Border>
                    <ContentControl x:Name="Part" />
                  </Border>
                </ControlTemplate>
                """)
        };
        await ShowInHostAsync(tree, templated);
        await UIHelper.WaitForIdle();
        var part = FindDescendant<ContentControl>(templated, "Part") ?? throw new InvalidOperationException("The template part is not in the tree.");

        part.AttachRegion(MainSegment);

        Assert.AreSame(tree.RootRegion, RegionOf(part)?.Parent, $"Parent of the template part: {part.Parent?.GetType().Name ?? "null"}");
    }

    [TestMethod]
    public async Task The_back_button_of_a_view_that_is_attached_again_must_go_back_once()
    {
        var tree = await CreateTreeAsync();
        var view = await ShowInHostAsync(tree, new NavigationView { IsBackButtonVisible = NavigationViewBackButtonVisible.Visible });
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(view, MainSegment);
        var first = RegionOf(view);
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(view, "Second");
        var second = RegionOf(view);

        var started = await ClickBackAsync(tree, view);

        Assert.AreNotSame(first, second, "Expected the view to get a region of the other segment.");
        Assert.AreSame(tree.RootRegion, second?.Parent, "Expected the region not to nest under the one that it replaced.");
        Assert.AreEqual(1, started, "Expected one navigation for one click.");
    }

    [TestMethod]
    public async Task The_back_button_of_a_view_that_was_detached_must_not_go_back()
    {
        var tree = await CreateTreeAsync();
        var view = await ShowInHostAsync(tree, new NavigationView { IsBackButtonVisible = NavigationViewBackButtonVisible.Visible });
        view.AttachRegion(MainSegment);
        view.DetachRegion();
        view.IsBackEnabled = true;

        var started = await ClickBackAsync(tree, view);

        Assert.AreEqual(0, started, "Expected the view to be let go by the region that it had.");
    }

    [TestMethod]
    public async Task A_selection_in_a_view_that_is_attached_again_must_navigate_once()
    {
        var tree = await CreateTreeAsync();
        var item = new NavigationViewItem { Content = "Tab2" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(item, "Tab2");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { item } };
        await ShowInHostAsync(tree, view);
        view.AttachRegion(MainSegment);
        view.DetachRegion();
        view.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();

        var started = await CountNavigationsAsync(tree, () => view.SelectedItem = item);

        Assert.AreEqual(1, started, "Expected one navigation for one selection.");
    }

    [TestMethod]
    public async Task A_selection_in_a_selector_bar_that_is_attached_again_must_navigate_once()
    {
        var tree = await CreateTreeAsync();
        var item = new SelectorBarItem { Text = "Tab2" };
        var bar = new SelectorBar { Items = { item } };
        await ShowInHostAsync(tree, bar);
        bar.AttachRegion(MainSegment);
        bar.DetachRegion();
        bar.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();

        var started = await CountNavigationsAsync(tree, () => bar.SelectedItem = item);

        Assert.AreEqual(1, started, "Expected one navigation for one selection.");
    }

    [TestMethod]
    public async Task An_element_that_is_loaded_again_must_attach_the_region_of_its_segment_again()
    {
        var tree = await CreateTreeAsync();
        var element = new ContentControl();
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, MainSegment);
        await ShowInHostAsync(tree, element);
        var first = RegionOf(element);
        await RemoveFromHostAsync(tree, element);

        await ShowInHostAsync(tree, element);
        await UIHelper.WaitForIdle();

        Assert.IsNotNull(first, "Expected the element to attach a region when it was loaded first.");
        Assert.AreSame(tree.RootRegion, RegionOf(element)?.Parent, "Expected the element to attach a region under the region above the host again.");
    }

    [TestMethod]
    public async Task An_element_that_is_put_back_at_once_must_keep_a_region_of_its_segment()
    {
        var tree = await CreateTreeAsync();
        var element = new ContentControl();
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, MainSegment);
        await ShowInHostAsync(tree, element);

        tree.Host.Content = null;
        tree.Host.Content = element;
        await Task.Delay(200);
        await UIHelper.WaitForIdle();

        Assert.IsTrue(element.IsLoaded, "Expected the element to be in the tree.");
        Assert.AreSame(tree.RootRegion, RegionOf(element)?.Parent, "Expected the element to have a region under the region above the host.");
    }

    // WinUI raises Loaded for an element that is moved at once before its late Unloaded, so the element still has the
    // region of the old place then. Uno raises Unloaded first, so these tests give an element its region themselves,
    // before it is loaded.
    [TestMethod]
    public async Task An_element_that_is_loaded_under_another_region_with_its_old_one_must_attach_a_region_under_the_new_one()
    {
        var tree = await CreateTreeAsync();
        var (first, second) = await ShowTwoRegionsAsync(tree);
        var element = new ContentControl();
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, "Tab1");
        first.Panel.Children.Add(element);
        element.AttachRegion("Tab1");

        first.Panel.Children.Remove(element);
        second.Panel.Children.Add(element);
        await UIHelper.WaitForLoaded(element);
        await UIHelper.WaitForIdle();

        Assert.AreSame(RegionOf(second.Control), RegionOf(element)?.Parent, "Expected the region of the element to be under the region around the element.");
        Assert.IsNull(RegionOf(first.Panel), "Expected the place that the element has left to keep no mark of its region.");
    }

    [TestMethod]
    public async Task An_element_that_is_loaded_with_the_region_of_its_place_must_keep_that_region()
    {
        var tree = await CreateTreeAsync();
        var (first, _) = await ShowTwoRegionsAsync(tree);
        var element = new ContentControl();
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, "Tab1");
        first.Panel.Children.Add(element);
        element.AttachRegion("Tab1");
        var attached = RegionOf(element);

        await UIHelper.WaitForLoaded(element);
        await UIHelper.WaitForIdle();

        Assert.IsNotNull(attached, "Expected the element to have a region before it is loaded.");
        Assert.AreSame(attached, RegionOf(element), "Expected the element to keep the region that is under the region around it.");
    }

    [TestMethod]
    public async Task Regions_inside_an_element_that_is_loaded_under_another_region_must_be_attached_under_its_new_region()
    {
        var tree = await CreateTreeAsync();
        var (first, second) = await ShowTwoRegionsAsync(tree);
        var inner = new ContentControl();
        var element = new ContentControl { Content = inner };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, "Dialog");
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(inner, "Tab1");
        first.Panel.Children.Add(element);
        // The inner element is in the tree only after the template of the outer one is applied
        element.ApplyTemplate();
        element.Measure(new global::Windows.Foundation.Size(100, 100));
        element.AttachRegion("Dialog");
        inner.AttachRegion("Tab1");

        first.Panel.Children.Remove(element);
        second.Panel.Children.Add(element);
        await UIHelper.WaitForLoaded(inner);
        await UIHelper.WaitForIdle();

        Assert.AreSame(RegionOf(second.Control), RegionOf(element)?.Parent, "Expected the region of the outer element to be under the region around it.");
        Assert.AreSame(RegionOf(element), RegionOf(inner)?.Parent, "Expected the region of the inner element to be under the region of the outer one.");
    }

    // Uno raises Loaded for the elements of a tree that is loaded again from the inside out
    [TestMethod]
    public async Task Nested_elements_that_are_loaded_again_must_attach_their_regions_one_inside_the_other_again()
    {
        var tree = await CreateTreeAsync();
        var inner = new ContentControl();
        var element = new ContentControl { Content = inner };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(element, MainSegment);
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(inner, "Tab1");
        await ShowInHostAsync(tree, element);
        await UIHelper.WaitForIdle();
        await RemoveFromHostAsync(tree, element);
        var errors = new List<Exception>();
        void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
        {
            errors.Add(e.Exception);
            e.Handled = true;
        }

        Application.Current.UnhandledException += OnUnhandledException;
        try
        {
            await ShowInHostAsync(tree, element);
            await Task.Delay(200);
            await UIHelper.WaitForIdle();
        }
        finally
        {
            Application.Current.UnhandledException -= OnUnhandledException;
        }

        Assert.IsEmpty(errors, $"Errors: {string.Join(" | ", errors)}");
        Assert.AreSame(tree.RootRegion, RegionOf(element)?.Parent, "Expected the region of the outer element to be under the region above the host.");
        Assert.AreSame(RegionOf(element), RegionOf(inner)?.Parent, "Expected the region of the inner element to be under the region of the outer one.");
    }

    [TestMethod]
    public async Task A_selector_bar_that_is_loaded_again_must_report_the_route_of_the_item_that_it_still_shows()
    {
        var tree = await CreateTreeAsync();
        var item = new SelectorBarItem { Text = "Tab2" };
        var bar = new SelectorBar { Items = { item } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(bar, MainSegment);
        await ShowInHostAsync(tree, bar);
        await CountNavigationsAsync(tree, () => bar.SelectedItem = item);
        var shown = tree.RootRegion.Navigator.ActualRoute.ToPath();
        await RemoveFromHostAsync(tree, bar);

        await ShowInHostAsync(tree, bar);
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Tab2", shown, "Expected the selection of the item to be the route that is shown before the bar is loaded again.");
        Assert.AreSame(item, bar.SelectedItem, "Expected the bar to keep its selection.");
        Assert.AreEqual(shown, tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the region of the bar to report the item that the bar still shows.");
    }

    [TestMethod]
    public async Task A_selector_bar_that_is_loaded_again_must_navigate_to_the_item_that_is_selected_after_it()
    {
        var tree = await CreateTreeAsync();
        var first = new SelectorBarItem { Text = "Tab1" };
        var second = new SelectorBarItem { Text = "Tab2" };
        var bar = new SelectorBar { Items = { first, second } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(bar, MainSegment);
        await ShowInHostAsync(tree, bar);
        await CountNavigationsAsync(tree, () => bar.SelectedItem = second);
        await RemoveFromHostAsync(tree, bar);
        await ShowInHostAsync(tree, bar);
        await UIHelper.WaitForIdle();

        var started = await CountNavigationsAsync(tree, () => bar.SelectedItem = first);

        Assert.AreEqual(1, started, "Expected one navigation for one selection.");
        Assert.AreEqual("Tab1", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the route of the item that was selected.");
    }

    [TestMethod]
    public async Task A_navigation_view_that_shows_an_item_when_its_region_is_attached_must_report_the_route_of_the_item()
    {
        var tree = await CreateTreeAsync();
        var item = new NavigationViewItem { Content = "Tab2" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(item, "Tab2");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { item } };
        await ShowInHostAsync(tree, view);
        view.SelectedItem = item;
        await UIHelper.WaitForIdle();

        view.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();

        Assert.AreSame(item, view.SelectedItem, "Expected the view to keep its selection.");
        Assert.AreEqual("Tab2", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the region of the view to report the item that the view shows.");
    }

    [TestMethod]
    public async Task A_selector_bar_that_is_loaded_again_must_report_the_value_of_the_item_that_it_still_shows()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var details = new SelectorBarItem { Text = "Details" };
        var bar = new SelectorBar { Items = { details } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(bar, "Catalog");
        await ShowInHostAsync(tree, bar);
        var opened = await NavigatorOf(bar).NavigateRouteAsync(this, "Details/42");
        var shown = tree.RootRegion.Navigator.ActualRoute;
        await RemoveFromHostAsync(tree, bar);

        await ShowInHostAsync(tree, bar);
        await UIHelper.WaitForIdle();

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        Assert.AreSame(details, bar.SelectedItem, "Expected the bar to keep its selection.");
        Assert.AreEqual("Details/42", restored.ToPath(), "Expected the item with the value that it was opened for.");
        Assert.AreSame(shown.Data["Item"], restored.Data["Item"], "Expected the handle of the entity that the page shows.");
    }

    [TestMethod]
    public async Task An_item_that_is_hidden_while_its_selector_bar_is_loaded_again_must_keep_its_value()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var details = new SelectorBarItem { Text = "Details" };
        var about = new SelectorBarItem { Text = "About" };
        var bar = new SelectorBar { Items = { details, about } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(bar, "Catalog");
        await ShowInHostAsync(tree, bar);
        var opened = await NavigatorOf(bar).NavigateRouteAsync(this, "Details/42");
        var shown = tree.RootRegion.Navigator.ActualRoute;
        await CountNavigationsAsync(tree, () => bar.SelectedItem = about);
        await RemoveFromHostAsync(tree, bar);
        await ShowInHostAsync(tree, bar);
        await UIHelper.WaitForIdle();
        var loaded = tree.RootRegion.Navigator.ActualRoute;

        await CountNavigationsAsync(tree, () => bar.SelectedItem = details);

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        Assert.AreEqual("About", loaded.ToPath(), "Expected the item that the bar still shows.");
        Assert.AreEqual("Details/42", restored.ToPath(), "Expected the hidden item to keep the value that it was opened for.");
        Assert.AreSame(shown.Data["Item"], restored.Data["Item"], "Expected the handle of the entity that the page shows.");
    }

    // On some platforms a view loses its selection when it is unloaded, and then the user selects the item again
    [TestMethod]
    public async Task An_item_of_a_navigation_view_that_is_loaded_again_must_keep_its_value()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var details = new NavigationViewItem { Content = "Details" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(details, "Details");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { details } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetAttachForSegmentName(view, "Catalog");
        await ShowInHostAsync(tree, view);
        var opened = await NavigatorOf(view).NavigateRouteAsync(this, "Details/42");
        var shown = tree.RootRegion.Navigator.ActualRoute;
        await RemoveFromHostAsync(tree, view);
        await ShowInHostAsync(tree, view);
        await UIHelper.WaitForIdle();

        await CountNavigationsAsync(tree, () => view.SelectedItem = details);

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        Assert.AreEqual("Details/42", restored.ToPath(), "Expected the item to keep the value that it was opened for.");
        Assert.AreSame(shown.Data["Item"], restored.Data["Item"], "Expected the handle of the entity that the page shows.");
    }

    // A view loses its selection on some platforms when it is unloaded, so the test detaches its region itself
    [TestMethod]
    public async Task A_page_after_the_value_of_an_item_must_be_reported_when_the_regions_are_attached_again()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var details = new NavigationViewItem { Content = "Details" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(details, "Details");
        var history = new SelectorBarItem { Text = "History" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(history, "History");
        var bar = new SelectorBar { Items = { history } };
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { details }, Content = bar };
        await ShowInHostAsync(tree, view);
        await UIHelper.WaitForLoaded(bar);
        view.AttachRegion("Catalog");
        var opened = await NavigatorOf(view).NavigateRouteAsync(this, "Details/42");
        bar.AttachRegion("Details");
        // Ends when the page is shown, which waits until the entity of the value has loaded
        await NavigatorOf(bar).NavigateRouteAsync(this, "History");
        var shown = tree.RootRegion.Navigator.ActualRoute;

        bar.DetachRegion();
        view.DetachRegion();
        view.AttachRegion("Catalog");
        bar.AttachRegion("Details");

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        Assert.AreEqual("Details/42/History", shown.ToPath(), "Expected the page after the value before the regions are attached again.");
        Assert.AreEqual("Details/42/History", restored.ToPath(), "Expected the value of the item and the page after it.");
        Assert.AreSame(shown.Data["Item"], restored.Data["Item"], "Expected the handle of the entity that the pages show.");
    }

    // A view loses its selection on some platforms when it is unloaded, so the test detaches its region itself
    [TestMethod]
    public async Task A_navigation_view_after_the_value_of_an_item_must_report_its_page_when_the_regions_are_attached_again()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var (outer, inner) = await ShowViewInsideViewAsync(tree);
        await NavigatorOf(inner).NavigateRouteAsync(this, "History");
        var shown = tree.RootRegion.Navigator.ActualRoute;

        inner.DetachRegion();
        outer.DetachRegion();
        outer.AttachRegion("Catalog");
        inner.AttachRegion("Details");

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.AreEqual("Details/42/History", shown.ToPath(), "Expected the page after the value before the regions are attached again.");
        Assert.AreEqual("Details/42/History", restored.ToPath(), "Expected the value of the item and the page after it.");
        Assert.AreSame(shown.Data["Item"], restored.Data["Item"], "Expected the handle of the entity that the pages show.");
    }

    [TestMethod]
    public async Task A_selection_in_a_navigation_view_after_the_value_of_an_item_must_navigate_to_its_page()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var (_, inner) = await ShowViewInsideViewAsync(tree);

        var started = await CountNavigationsAsync(tree, () => inner.SelectedItem = inner.MenuItems[0]);

        Assert.AreEqual(1, started, "Expected one navigation for one selection.");
        Assert.AreEqual("Details/42/History", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the page of the item after the value.");
    }

    // A view loses its selection on some platforms when it is unloaded, so the test detaches its region itself
    [TestMethod]
    public async Task A_selector_bar_item_without_a_segment_name_after_the_value_of_an_item_must_be_reported_when_the_regions_are_attached_again()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var (view, bar) = await ShowBarInsideViewAsync(tree);
        await NavigatorOf(bar).NavigateRouteAsync(this, "History");
        var shown = tree.RootRegion.Navigator.ActualRoute;

        bar.DetachRegion();
        view.DetachRegion();
        view.AttachRegion("Catalog");
        bar.AttachRegion("Details");

        var restored = tree.RootRegion.Navigator.ActualRoute;
        Assert.AreEqual("Details/42/History", shown.ToPath(), "Expected the page after the value before the regions are attached again.");
        Assert.AreEqual("Details/42/History", restored.ToPath(), "Expected the page of the item that the bar names by its text.");
    }

    [TestMethod]
    public async Task A_selection_of_a_selector_bar_item_without_a_segment_name_after_the_value_of_an_item_must_navigate_to_its_page()
    {
        using var services = CreateCatalogServices();
        var tree = await CreateTreeAsync(services, services.GetRequiredService<IRouteRegistry>().RootSegment);
        var (_, bar) = await ShowBarInsideViewAsync(tree);

        var started = await CountNavigationsAsync(tree, () => bar.SelectedItem = bar.Items[0]);

        Assert.AreEqual(1, started, "Expected one navigation for one selection.");
        Assert.AreEqual("Details/42/History", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the page of the item that the bar names by its text.");
    }

    [TestMethod]
    public async Task A_navigation_that_the_handler_of_a_selection_in_a_view_starts_must_show_its_item()
    {
        var tree = await CreateTreeAsync();
        var first = new NavigationViewItem { Content = "Tab1" };
        var second = new NavigationViewItem { Content = "Tab2" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(first, "Tab1");
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(second, "Tab2");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { first, second } };
        await ShowInHostAsync(tree, view);
        view.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();
        var navigator = RegionOf(view)!.Navigator;
        Task<NavigationResponse>? redirecting = null;
        view.SelectionChanged += (_, args) =>
        {
            if (args.SelectedItem == first) redirecting = navigator.NavigateRouteAsync(view, "Tab2").AsTask();
        };

        await navigator.NavigateRouteAsync(view, "Tab1");
        var redirected = await redirecting!;
        await UIHelper.WaitForIdle();

        Assert.IsTrue(redirected.Success, "Expected the item that the handler went to.");
        Assert.AreSame(second, view.SelectedItem, "Expected the view to show that item.");
        Assert.AreEqual("Tab2", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the route of the item that the view shows.");
    }

    [TestMethod]
    public async Task A_navigation_that_the_handler_of_a_selection_in_a_selector_bar_starts_must_show_its_item()
    {
        var tree = await CreateTreeAsync();
        var first = new SelectorBarItem { Text = "Tab1" };
        var second = new SelectorBarItem { Text = "Tab2" };
        var bar = new SelectorBar { Items = { first, second } };
        await ShowInHostAsync(tree, bar);
        bar.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();
        var navigator = RegionOf(bar)!.Navigator;
        Task<NavigationResponse>? redirecting = null;
        bar.SelectionChanged += (sender, _) =>
        {
            if (sender.SelectedItem == first) redirecting = navigator.NavigateRouteAsync(bar, "Tab2").AsTask();
        };

        await navigator.NavigateRouteAsync(bar, "Tab1");
        var redirected = await redirecting!;
        await UIHelper.WaitForIdle();

        Assert.IsTrue(redirected.Success, "Expected the item that the handler went to.");
        Assert.AreSame(second, bar.SelectedItem, "Expected the bar to show that item.");
        Assert.AreEqual("Tab2", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the route of the item that the bar shows.");
    }

    [TestMethod]
    public async Task An_item_whose_navigation_fails_must_not_stay_selected()
    {
        var tree = await CreateTreeAsync();
        var first = new NavigationViewItem { Content = "Tab1" };
        var second = new NavigationViewItem { Content = "Tab2" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(first, "Tab1");
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(second, "Tab2");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { first, second } };
        await ShowInHostAsync(tree, view);
        view.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();
        var navigator = RegionOf(view)!.Navigator;
        await navigator.NavigateRouteAsync(view, "Tab1");
        navigator.NavigationStatus.NavigationStarted += (_, route) =>
        {
            if (route.Segments[^1].Segment.Name == "Tab2") throw new InvalidOperationException("The page is not available");
        };

        view.SelectedItem = second;
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Tab1", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the page that is shown to stay.");
        Assert.AreSame(first, view.SelectedItem, "Expected the item of the page that is shown.");
    }

    [TestMethod]
    public async Task A_navigation_view_with_a_content_navigator_that_shows_an_item_when_its_region_is_attached_must_report_the_route_of_the_item()
    {
        var tree = await CreateTreeAsync();
        var item = new NavigationViewItem { Content = "Tab2" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(item, "Tab2");
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { item } };
        global::Ecierge.Uno.Navigation.NavigationRegion.SetNavigatorType(view, typeof(global::Ecierge.Uno.Navigation.Navigators.NavigationViewContentNavigator));
        await ShowInHostAsync(tree, view);
        view.SelectedItem = item;
        await UIHelper.WaitForIdle();

        view.AttachRegion(MainSegment);
        await UIHelper.WaitForIdle();

        Assert.AreEqual("Tab2", tree.RootRegion.Navigator.ActualRoute.ToPath(), "Expected the region of the view to report the item that the view shows.");
    }

    /// <summary>
    /// Shows a navigation view of the page Catalog that has opened the item 42, with a navigation view of the page Details
    /// inside, whose item History is not selected yet.
    /// </summary>
    private async Task<(NavigationView Outer, NavigationView Inner)> ShowViewInsideViewAsync(TestTree tree)
    {
        var details = new NavigationViewItem { Content = "Details" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(details, "Details");
        var history = new NavigationViewItem { Content = "History" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(history, "History");
        var inner = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { history } };
        var outer = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { details }, Content = inner };
        await ShowInHostAsync(tree, outer);
        await UIHelper.WaitForLoaded(inner);
        outer.AttachRegion("Catalog");
        var opened = await NavigatorOf(outer).NavigateRouteAsync(this, "Details/42");
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        inner.AttachRegion("Details");
        await UIHelper.WaitForIdle();
        return (outer, inner);
    }

    /// <summary>
    /// Shows a navigation view of the page Catalog that has opened the item 42, with a selector bar of the page Details
    /// inside, whose item History has no segment name and is not selected yet.
    /// </summary>
    private async Task<(NavigationView View, SelectorBar Bar)> ShowBarInsideViewAsync(TestTree tree)
    {
        var details = new NavigationViewItem { Content = "Details" };
        global::Ecierge.Uno.Navigation.Route.SetSegmentName(details, "Details");
        var bar = new SelectorBar { Items = { new SelectorBarItem { Text = "History" } } };
        var view = new NavigationView { PaneDisplayMode = NavigationViewPaneDisplayMode.Top, MenuItems = { details }, Content = bar };
        await ShowInHostAsync(tree, view);
        await UIHelper.WaitForLoaded(bar);
        view.AttachRegion("Catalog");
        var opened = await NavigatorOf(view).NavigateRouteAsync(this, "Details/42");
        Assert.IsTrue(opened.Success, "Expected the item to open for its value.");
        bar.AttachRegion("Details");
        await UIHelper.WaitForIdle();
        return (view, bar);
    }

    /// <summary>
    /// Clicks the back button of the view while the history of the window has two entries to go back to, and gives the
    /// number of the navigations that the click has started.
    /// </summary>
    private static async Task<int> ClickBackAsync(TestTree tree, NavigationView view)
    {
        var navigator = tree.RootRegion.Navigator;
        foreach (var path in new[] { "Main/Tab1", "Main/Tab2", "Main/Tab1" })
        {
            Assert.IsTrue(navigator.TryResolveRoute(path, null, out var resolved, out var error), $"The route '{path}' is not read: {error}");
            navigator.Journal.Record(resolved.Route, HistoryMode.Push);
        }

        await UIHelper.WaitForIdle();
        var button = FindDescendant<Button>(view, "NavigationViewBackButton") ?? throw new InvalidOperationException("The view has no back button.");
        return await CountNavigationsAsync(tree, () => ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke());
    }

    /// <summary>
    /// Runs the action and gives the number of the navigations that it has started, once they have ended. A page below the
    /// value of an entity is created after the entity has loaded, which takes a second in the sample.
    /// </summary>
    private static async Task<int> CountNavigationsAsync(TestTree tree, Action action)
    {
        var status = tree.RootRegion.Navigator.ServiceProvider.GetRequiredService<INavigationStatus>();
        var started = 0;
        var finished = 0;
        void OnStarted(object? sender, object route) => started++;
        void OnFinished(object? sender, NavigationResponse response) => finished++;
        status.NavigationStarted += OnStarted;
        status.NavigationFinished += OnFinished;
        try
        {
            action();
            // The pause lets the action start its navigations, and the loop waits for them to end
            await Task.Delay(200);
            for (var waited = 0; finished < started && waited < 10_000; waited += 100) await Task.Delay(100);
            await UIHelper.WaitForIdle();
        }
        finally
        {
            status.NavigationStarted -= OnStarted;
            status.NavigationFinished -= OnFinished;
        }

        return started;
    }

    /// <summary>
    /// Takes the content out of the host and waits until it is unloaded.
    /// </summary>
    private static async Task RemoveFromHostAsync(TestTree tree, FrameworkElement content)
    {
        var unloaded = new TaskCompletionSource();
        void OnUnloaded(object sender, RoutedEventArgs e) => unloaded.TrySetResult();
        content.Unloaded += OnUnloaded;
        try
        {
            tree.Host.Content = null;
            await unloaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            content.Unloaded -= OnUnloaded;
        }

        await UIHelper.WaitForIdle();
    }

    private sealed record TestTree(ContentControl Root, Region RootRegion, StackPanel Panel, ContentControl Host);

    /// <summary>
    /// Creates the tree with the routes of the sample app.
    /// </summary>
    private static Task<TestTree> CreateTreeAsync() => CreateTreeAsync(TestRootRegion.Attach);

    private static Task<TestTree> CreateTreeAsync(IServiceProvider services, NameSegment rootSegment)
     => CreateTreeAsync(root => TestRootRegion.Attach(root, services, rootSegment));

    private static async Task<TestTree> CreateTreeAsync(Func<ContentControl, Region> attachRoot)
    {
        var host = new ContentControl();
        var panel = new StackPanel();
        panel.Children.Add(host);
        var root = new ContentControl { Content = panel };
        await UIHelper.Load(root);

        return new TestTree(root, attachRoot(root), panel, host);
    }

    /// <summary>
    /// Creates the services of an application with the page Catalog, which has the page Details of an item with the pages
    /// Info and History, and the page About.
    /// </summary>
    private static ServiceProvider CreateCatalogServices()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        // Without a rule that allows them, all routes are refused
        services.AddSingleton<IAuthorizationService, DemoAuthorizationService>();
        services.AddNavigation(routeBuilder: (_, data, routes) =>
        {
            data.Register<EntityNavigationDataMap>();
            routes.Register((_, d) => [
                new NameSegment("Catalog", nested: [
                    new NameSegment("Details", null, new DataSegment("Item", d[typeof(Entity)], true, new NameSegment("Info"), new NameSegment("History"))),
                    new NameSegment("About")
                ])
            ]);
        });
        return services.BuildServiceProvider();
    }

    private sealed record RegionHost(ContentControl Control, StackPanel Panel);

    /// <summary>
    /// Shows two regions of the <c>Main</c> segment side by side in the host, each with a panel for the content of the
    /// test.
    /// </summary>
    private static async Task<(RegionHost First, RegionHost Second)> ShowTwoRegionsAsync(TestTree tree)
    {
        var panel = new StackPanel();
        RegionHost AddHost()
        {
            var content = new StackPanel();
            var control = new ContentControl { Content = content };
            // Without the boundary the second region would find the marks of the first one and nest under it
            var boundary = new Border { Child = control };
            global::Ecierge.Uno.Navigation.NavigationRegion.SetIsBoundary(boundary, true);
            panel.Children.Add(boundary);
            return new RegionHost(control, content);
        }

        var first = AddHost();
        var second = AddHost();
        await ShowInHostAsync(tree, panel);
        await UIHelper.WaitForIdle();
        first.Control.AttachRegion(MainSegment);
        second.Control.AttachRegion(MainSegment);
        return (first, second);
    }

    private static async Task<T> ShowInHostAsync<T>(TestTree tree, T content)
        where T : FrameworkElement
    {
        tree.Host.Content = content;
        await UIHelper.WaitForLoaded(content);
        return content;
    }

    /// <summary>
    /// The wiring of the <see cref="global::Ecierge.Uno.Navigation.NavigationRegion.AttachProperty"/> attached property: attach on <see cref="FrameworkElement.Loaded"/>, detach on <see cref="FrameworkElement.Unloaded"/>; the exceptions are collected instead of thrown from the event handlers.
    /// </summary>
    private static ContentControl AttachOnLoaded(ContentControl element, string name, List<string> events, List<Exception> errors)
    {
        element.Loaded += (_, _) =>
        {
            events.Add($"{name} loaded");
            try { element.AttachRegion(MainSegment); }
            catch (Exception exception) { errors.Add(exception); }
        };
        element.Unloaded += (_, _) =>
        {
            events.Add($"{name} unloaded");
            try { element.DetachRegion(); }
            catch (Exception exception) { errors.Add(exception); }
        };
        return element;
    }

    private static Region? RegionOf(FrameworkElement element) => element.GetValue(NavigationProperties.InfoProperty) as Region;

    private static Navigator NavigatorOf(FrameworkElement element)
     => (RegionOf(element) ?? throw new InvalidOperationException("The element has no region.")).Navigator;

    private static T? FindDescendant<T>(DependencyObject parent, string name)
        where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T element && element.Name == name) return element;
            if (FindDescendant<T>(child, name) is T found) return found;
        }

        return null;
    }
}
