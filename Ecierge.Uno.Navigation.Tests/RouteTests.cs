namespace Ecierge.Uno.Navigation.Tests;

using System.Collections.Immutable;

using Ecierge.Uno.Navigation.Routing;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class RouteTests
{
    private static readonly NameSegment Info = new("Info", isDefault: true);
    private static readonly NameSegment Floors = new("Floors");
    private static readonly NameSegment Details = new("Details", nested: [Info, Floors]);
    private static readonly NameSegment Menu = new("Menu");
    private static readonly DialogSegment AddAsset = new("AddAsset");
    private static readonly DataSegment BuildingData = new("BuildingInfo", null, true, Menu, Details);
    private static readonly NameSegment Building = new("Building", null, BuildingData);
    private static readonly NameSegment Login = new("Login");
    private static readonly NameSegment Profile = new("Profile");
    private static readonly NameSegment Shell = new("Shell", nested: [Building, Profile]);

    private static Routing.Route BuildingRoute(string id = "3f2a", Task? entity = null)
     => Routing.Route.Empty.Add(BuildingData, id, entity);

    [TestMethod]
    public void ToPath_must_write_names_values_and_dialogs()
    {
        var route = BuildingRoute().Add(Details).Add(Floors);

        Assert.AreEqual("Building/3f2a/Details/Floors", route.ToPath(), "Expected the value of the data segment in place of its name.");
        Assert.AreEqual("Building/BuildingInfo/Details/Floors", route.ToString(), "Expected the debug text to show the name of the data segment.");
    }

    [TestMethod]
    public void ToPath_must_write_a_dialog_with_the_dialog_qualifier()
    {
        var route = BuildingRoute().Add(AddAsset);

        Assert.AreEqual("Building/3f2a/!AddAsset", route.ToPath(), "Expected the dialog to be written with its qualifier.");
        Assert.IsInstanceOfType<DialogSegmentInstance>(route.Segments[^1], "Expected a dialog to be added as a dialog step.");
    }

    [TestMethod]
    public void ToPath_must_write_an_empty_route_as_empty_text()
    {
        Assert.AreEqual(string.Empty, Routing.Route.Empty.ToPath(), "Expected an empty route to have no text.");
    }

    [TestMethod]
    public void Route_must_not_hold_two_dialogs()
    {
        var other = new DialogSegment("AddModel");
        var route = BuildingRoute().Add(AddAsset);

        Assert.ThrowsExactly<InvalidOperationException>(() => route.Add(other), "Expected a second dialog to be refused.");
    }

    [TestMethod]
    public void Route_must_never_have_null_data()
    {
        var route = new Routing.Route(ImmutableArray<RouteSegmentInstance>.Empty, null);

        Assert.IsNotNull(route.Data, "Expected a route without data to have empty data.");
        Assert.IsEmpty(route.Data, "Expected the empty data to hold nothing.");
    }

    [TestMethod]
    public void Add_must_refuse_a_segment_that_is_not_nested_in_the_last_one()
    {
        var route = Routing.Route.Empty.Add(Login);

        Assert.ThrowsExactly<InvalidOperationException>(() => route.Add(Menu), "Expected a segment of another branch to be refused.");
    }

    [TestMethod]
    public void CanAdd_must_tell_which_segment_may_follow_the_last_one()
    {
        var route = Routing.Route.Empty.Add(Details);

        Assert.IsTrue(route.CanAdd(Floors), "Expected a nested segment to follow the last one.");
        Assert.IsTrue(route.CanAdd(AddAsset), "Expected a dialog to follow any segment.");
        Assert.IsFalse(route.CanAdd(Menu), "Expected a segment of another branch to be refused.");
        Assert.IsTrue(Routing.Route.Empty.CanAdd(Login), "Expected any segment to start a route.");
    }

    [TestMethod]
    public void CanAdd_must_refuse_a_dialog_in_a_route_that_has_one()
    {
        var page = new NameSegment("Page");
        var dialog = new DialogSegment("Edit", nested: [page]);
        var route = BuildingRoute().Add(dialog);

        Assert.IsFalse(route.CanAdd(AddAsset), "Expected no dialog over a dialog, which Add refuses too.");
        Assert.IsFalse(route.Add(page).CanAdd(AddAsset), "Expected no dialog over a page inside a dialog.");
        Assert.IsTrue(route.CanAdd(page), "Expected a page inside the dialog.");
    }

    [TestMethod]
    public void CommonPrefixLength_must_compare_data_segments_by_value_without_regard_to_case()
    {
        var a = BuildingRoute("ABC").Add(Menu);
        var b = BuildingRoute("abc", Task.FromResult("entity")).Add(Details);
        var other = BuildingRoute("def").Add(Menu);

        Assert.AreEqual(2, a.CommonPrefixLength(b), "Expected the building and its value to be common, and the pages to differ.");
        Assert.AreEqual(1, a.CommonPrefixLength(other), "Expected only the named segment to be common for another value.");
        Assert.IsTrue(BuildingRoute("abc").IsPrefixOf(b), "Expected the building route to be a prefix of its page.");
        Assert.IsFalse(a.IsPrefixOf(b), "Expected a page not to be a prefix of another page.");
    }

    [TestMethod]
    public void Take_must_drop_the_data_of_the_dropped_data_segments()
    {
        var route = BuildingRoute("3f2a", Task.FromResult("entity")).Add(Details);
        Assert.IsTrue(route.Data.ContainsKey("BuildingInfo"), "Expected the entity task to be the data of the route.");

        var taken = route.Take(1);

        Assert.HasCount(1, taken.Segments, "Expected only the first step to be kept.");
        Assert.IsFalse(taken.Data.ContainsKey("BuildingInfo"), "Expected the data of the dropped data segment to be dropped with it.");
    }

    [TestMethod]
    public void Take_must_return_the_route_when_it_is_not_longer()
    {
        var route = BuildingRoute().Add(Menu);

        Assert.AreSame(route, route.Take(5), "Expected a route that is not longer than the count to stay as it is.");
    }

    [TestMethod]
    public void TrimTill_must_keep_the_route_when_the_step_is_not_in_it()
    {
        var route = BuildingRoute().Add(Menu);
        var step = new NameSegmentInstance(Login);

        Assert.AreSame(route, route.TrimTill(step), "Expected the route to stay as it is for a step that is not in it.");
        Assert.AreSame(route, route.TrimTill(Details), "Expected the route to stay as it is for a segment that is not in it.");
    }

    [TestMethod]
    public void TrimTill_must_drop_the_steps_after_the_segment()
    {
        var route = BuildingRoute().Add(Details).Add(Floors);

        var trimmed = route.TrimTill(Details);

        Assert.AreEqual("Building/3f2a/Details", trimmed.ToPath(), "Expected the steps after the segment to be dropped.");
    }

    [TestMethod]
    public void TrimHead_must_start_with_the_last_step_of_the_other_route()
    {
        var shown = BuildingRoute().Add(Details).Add(Floors);
        var navigatorRoute = BuildingRoute().Add(Details);

        var tail = shown.TrimHead(navigatorRoute);

        Assert.AreEqual("Details/Floors", tail.ToPath(), "Expected the tail to start with the step of the navigator.");
        Assert.AreSame(shown, shown.TrimHead(Routing.Route.Empty), "Expected an empty route to trim nothing.");
    }

    [TestMethod]
    public void LastPage_must_have_the_page_with_its_value_and_entity_and_what_was_given()
    {
        var entity = Task.FromResult("entity");
        var tour = new DataSegment("TourInfo", null);
        var tours = new NameSegment("Tours", null, tour);
        var building = new DataSegment("BuildingInfo", null, true, tours);
        _ = new NameSegment("Building", null, building);
        var route = Routing.Route.Empty
            .Add(building, "3f2a", Task.FromResult("building"))
            .Add(tour, "t1", entity)
            .WithGiven(NavigationData.Empty.Add("Filter", "free"));

        var page = route.LastPage();

        Assert.AreEqual("Tours/t1", page.ToPath(), "Expected the last named segment with its value.");
        Assert.AreSequenceEqual(new[] { "Filter", "TourInfo" }, page.Data.Keys.Order(), "Expected the data of the page without that of the page before it.");
        Assert.AreSame(entity, page.Data["TourInfo"], "Expected the entity of the page.");
        Assert.AreEqual("free", page.Given["Filter"], "Expected the route to remember what was given.");
    }

    [TestMethod]
    public void LastPage_of_a_page_without_a_value_must_not_have_the_data_of_the_page_before_it()
    {
        var page = BuildingRoute("3f2a", Task.FromResult("entity")).Add(Menu).LastPage();

        Assert.AreEqual("Menu", page.ToPath(), "Expected only the last page.");
        Assert.IsEmpty(page.Data, "Expected no data of the building.");
        Assert.AreEqual(string.Empty, Routing.Route.Empty.LastPage().ToPath(), "Expected nothing of an empty route.");
    }

    [TestMethod]
    public void LastNamedSegment_must_skip_a_trailing_data_segment_and_name_a_dialog()
    {
        var named = BuildingRoute().LastNamedSegment;
        var dialog = BuildingRoute().Add(AddAsset).LastNamedSegment;

        Assert.IsNotNull(named, "Expected a named segment before the data segment.");
        Assert.AreEqual("Building", named.NameSegment.Name, "Expected the named segment of the data segment.");
        Assert.IsNotNull(dialog, "Expected a dialog to count as a named segment.");
        Assert.AreEqual("AddAsset", dialog.NameSegment.Name, "Expected a dialog to count as a named segment.");
        Assert.IsNull(Routing.Route.Empty.LastNamedSegment, "Expected an empty route to have no named segment.");
    }

    [TestMethod]
    public void WithoutDialog_must_drop_the_dialog_and_what_is_inside_it()
    {
        var route = BuildingRoute().Add(AddAsset);

        Assert.AreEqual("Building/3f2a", route.WithoutDialog().ToPath(), "Expected the page route without the dialog.");
        var page = BuildingRoute();
        Assert.AreSame(page, page.WithoutDialog(), "Expected a route without a dialog to stay as it is.");
    }

    [TestMethod]
    public void A_route_that_is_made_from_another_one_must_keep_what_the_caller_gave()
    {
        var route = BuildingRoute().WithGiven(NavigationData.Empty.Add("Floor", 2));
        var page = route.Add(Details).Add(Floors);

        Routing.Route[] made =
        [
            page,
            Routing.Route.Empty.WithGiven(route.Given).Add(BuildingData, "1b2c"),
            route.Join(Routing.Route.Empty.Add(Details)),
            page.ReplaceLast(Info),
            Routing.Route.Empty.Add(Login).WithGiven(route.Given).ReplaceLast(BuildingData, "1b2c", null),
            page.Take(2),
            page.TrimHead(page.Segments[2])
        ];

        Assert.IsEmpty(made.Where(other => !other.Given.ContainsKey("Floor")).Select(other => other.ToString()), "Expected every route to keep what was given.");
    }

    [TestMethod]
    public void Join_must_keep_what_the_caller_gave_for_both_routes()
    {
        var first = BuildingRoute().WithGiven(NavigationData.Empty.Add("Floor", 2).Add("Room", 3));
        var second = Routing.Route.Empty.Add(Details).WithGiven(NavigationData.Empty.Add("Room", 4));

        var joined = first.Join(second);

        Assert.AreSequenceEqual(new object?[] { 2, 4 }, [joined.Given.GetValueOrDefault("Floor"), joined.Given.GetValueOrDefault("Room")], "Expected what was given for both, and for the appended route over the first one.");
    }

    [TestMethod]
    public void Joining_a_tail_that_writes_a_value_must_drop_the_value_given_to_the_prefix()
    {
        var prefix = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1").Add("Floor", 2));

        var joined = prefix.Join(BuildingRoute("b2"));

        Assert.IsFalse(joined.Given.ContainsKey("BuildingInfo"), "Expected the value that the appended steps write to win over the one that was given to the prefix.");
        Assert.AreEqual(2, joined.Given["Floor"], "Expected what the appended steps do not write to stay given.");
    }

    [TestMethod]
    public void Joining_a_tail_that_only_adds_a_page_must_keep_the_value_given_to_the_prefix()
    {
        var prefix = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1"));

        var joined = prefix.Join(Routing.Route.Empty.Add(Profile));

        Assert.AreEqual("b1", joined.Given["BuildingInfo"], "Expected a page without a value of its own to leave what was given.");
    }

    [TestMethod]
    public void Adding_a_value_must_drop_the_value_given_under_its_name()
    {
        var route = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1").Add("Floor", 2));

        var added = route.Add(BuildingData, "b2");

        Assert.IsFalse(added.Given.ContainsKey("BuildingInfo"), "Expected the value that the new step writes to win over the one that was given.");
        Assert.AreEqual(2, added.Given["Floor"], "Expected what the new step does not write to stay given.");
    }

    [TestMethod]
    public void Adding_a_value_with_data_must_replace_the_value_given_under_the_name_of_that_data()
    {
        var route = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1").Add("Floor", 2));

        var added = route.Add(BuildingData, "b2", null, NavigationData.Empty.Add("Floor", 3));

        Assert.AreEqual(3, added.Given["Floor"], "Expected the data that the caller gives the step to win over what was given before.");
        Assert.IsFalse(added.Given.ContainsKey("BuildingInfo"), "Expected the value that the new step writes to win over the one that was given.");
    }

    [TestMethod]
    public void Adding_a_page_with_data_must_replace_the_value_given_under_the_name_of_that_data()
    {
        var route = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1"));

        var added = route.Add(Profile, NavigationData.Empty.Add("BuildingInfo", "b2"));

        Assert.AreEqual("b2", added.Given["BuildingInfo"], "Expected the data that the caller gives the page to win over what was given before.");
    }
    [TestMethod]
    public void Replacing_the_last_step_with_a_value_must_drop_the_value_given_under_its_name()
    {
        var route = Routing.Route.Empty.Add(Login).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1").Add("Floor", 2));

        var replaced = route.ReplaceLast(BuildingData, "b2", null);

        Assert.IsFalse(replaced.Given.ContainsKey("BuildingInfo"), "Expected the value that the new step writes to win over the one that was given.");
        Assert.AreEqual(2, replaced.Given["Floor"], "Expected what the new step does not write to stay given.");
    }

    [TestMethod]
    public void Adding_or_replacing_with_a_page_must_keep_the_value_given_under_any_name()
    {
        var route = Routing.Route.Empty.Add(Shell).WithGiven(NavigationData.Empty.Add("BuildingInfo", "b1"));

        var added = route.Add(Profile);
        var replaced = route.ReplaceLast(Building);

        Assert.AreEqual("b1", added.Given["BuildingInfo"], "Expected a page without a value of its own to leave what was given when it is added.");
        Assert.AreEqual("b1", replaced.Given["BuildingInfo"], "Expected a page without a value of its own to leave what was given when it replaces a step.");
    }

    [TestMethod]
    public void StartsWithSegments_must_compare_the_whole_route_by_the_names_of_the_steps()
    {
        var route = BuildingRoute().Add(Menu);

        Assert.IsTrue(route.StartsWithSegments(["Building", "BuildingInfo", "Menu"]), "Expected the names of the steps to match.");
        Assert.IsFalse(route.StartsWithSegments(["Building", "BuildingInfo"]), "Expected a shorter list not to match.");
    }
}
