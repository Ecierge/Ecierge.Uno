namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation.Helpers;

using Microsoft.UI.Xaml.Controls;

/// <summary>
/// The modules of an application register a segment of the same name more than once, and the registrations are merged
/// into one segment. What a registration says about the breadcrumbs must survive the merge.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class SegmentMergeTests
{
    /// <summary>
    /// Creates a segment that owns a data segment with one nested segment.
    /// </summary>
    private static NameSegment BuildingWith(string nested, string? title = null, BreadcrumbVisibility breadcrumb = default)
     => new("Building", null, new DataSegment("BuildingInfo", null, true, new NameSegment(nested)))
        {
            Title = title,
            Breadcrumb = breadcrumb
        };

    [TestMethod]
    public void A_merged_segment_must_keep_the_title_that_one_registration_has()
    {
        var first = new NameSegment("Tenant", nested: [new NameSegment("Staff")]) { Title = "Account" };
        var second = new NameSegment("Tenant", nested: [new NameSegment("Roles")]);

        var merged = Segments.Merge(first, second);

        Assert.AreEqual("Account", merged.Title, "Expected the title of the registration that has one.");
        Assert.HasCount(2, merged.Nested, "Expected the nested segments of both registrations.");
    }

    [TestMethod]
    public void A_merged_segment_with_data_must_keep_the_title_that_one_registration_has()
    {
        var merged = Segments.Merge(BuildingWith("Menu"), BuildingWith("Web", title: "Building"));

        Assert.AreEqual("Building", merged.Title, "Expected the title of the second registration.");
        Assert.HasCount(2, merged.DataSegment!.Nested, "Expected the nested segments of both data segments.");
    }

    [TestMethod]
    public void Registrations_with_the_same_title_must_be_merged()
    {
        var first = new NameSegment("Tenant") { Title = "Account" };
        var second = new NameSegment("Tenant") { Title = "Account" };

        var merged = Segments.Merge(first, second);

        Assert.AreEqual("Account", merged.Title, "Expected the title that both registrations have.");
    }

    [TestMethod]
    public void Registrations_with_different_titles_must_not_be_merged()
    {
        var first = new NameSegment("Staff") { Title = "Account users" };
        var second = new NameSegment("Staff") { Title = "Building users" };

        Assert.ThrowsExactly<InvalidOperationException>(
            () => Segments.Merge(first, second),
            "Expected two titles of one segment to be refused, as the title shown would depend on the order of the modules."
        );
    }

    [TestMethod]
    [DataRow(BreadcrumbVisibility.Visible, BreadcrumbVisibility.Visible, BreadcrumbVisibility.Visible)]
    [DataRow(BreadcrumbVisibility.Visible, BreadcrumbVisibility.Hidden, BreadcrumbVisibility.Hidden)]
    [DataRow(BreadcrumbVisibility.Hidden, BreadcrumbVisibility.Visible, BreadcrumbVisibility.Hidden)]
    [DataRow(BreadcrumbVisibility.Visible, BreadcrumbVisibility.BarHidden, BreadcrumbVisibility.BarHidden)]
    [DataRow(BreadcrumbVisibility.BarHidden, BreadcrumbVisibility.Hidden, BreadcrumbVisibility.BarHidden)]
    public void A_merged_segment_must_hide_what_one_registration_hides(
        BreadcrumbVisibility first,
        BreadcrumbVisibility second,
        BreadcrumbVisibility expected
    )
    {
        var merged = Segments.Merge(
            new NameSegment("Overview", isDefault: true) { Breadcrumb = first },
            new NameSegment("Overview", isDefault: true) { Breadcrumb = second }
        );
        var mergedWithData = Segments.Merge(BuildingWith("Menu", breadcrumb: first), BuildingWith("Web", breadcrumb: second));

        Assert.AreEqual(expected, merged.Breadcrumb, "Expected the registration that hides more to win, in any order.");
        Assert.AreEqual(expected, mergedWithData.Breadcrumb, "Expected the same for a segment with data.");
    }

    [TestMethod]
    public void Nested_registrations_with_different_titles_must_not_be_merged()
    {
        var first = new NameSegment("Tenant", nested: [new NameSegment("Staff") { Title = "Account users" }]);
        var second = new NameSegment("Tenant", nested: [new NameSegment("Staff") { Title = "Building users" }]);

        Assert.ThrowsExactly<InvalidOperationException>(() => Segments.Merge(first, second), "Expected two titles of one nested segment to be refused.");
    }

    [TestMethod]
    public void Nested_segments_of_the_same_name_must_be_merged_with_the_greater_visibility()
    {
        var merged = Segments.Merge(
            new NameSegment("Tenant", nested: [new NameSegment("Staff")]),
            new NameSegment("Tenant", nested: [new NameSegment("Staff") { Title = "Users", Breadcrumb = BreadcrumbVisibility.BarHidden }])
        );

        var staff = Assert.ContainsSingle(merged.Nested, "Expected one nested segment from both registrations.");
        Assert.AreEqual("Users", staff.Title, "Expected the title that one registration has.");
        Assert.AreEqual(BreadcrumbVisibility.BarHidden, staff.Breadcrumb, "Expected the registration that hides more to win.");
    }

    [TestMethod]
    public void Segments_nested_in_data_segments_must_be_merged_on_every_level()
    {
        var first = new NameSegment("Building", null, new DataSegment("BuildingInfo", null, true,
            new NameSegment("Assets", nested: [new NameSegment("List"), new NameSegment("Map") { Title = "Floor plan" }]),
            new NameSegment("Menu")));
        var second = new NameSegment("Building", null, new DataSegment("BuildingInfo", null, true,
            new NameSegment("Staff"),
            new NameSegment("Assets", nested: [new NameSegment("Map"), new NameSegment("Models")])));

        var data = Segments.Merge(first, second).DataSegment!;

        Assert.AreSequenceEqual(new[] { "Assets", "Menu", "Staff" }, data.Nested.Select(s => s.Name), "Expected one segment of every name, in the order of the registrations.");
        Assert.AreSequenceEqual(new[] { "List", "Map", "Models" }, data["Assets"].Nested.Select(s => s.Name), "Expected the same one level below.");
        Assert.AreEqual("Floor plan", data["Assets"]["Map"].Title, "Expected the title that one registration has.");
        Assert.AreSame(data, data["Assets"].ParentSegment, "Expected the merged segment to be nested in the merged data segment.");
        Assert.AreSame(data["Assets"], data["Assets"]["Map"].ParentSegment, "Expected a segment below to be nested in the merged one, not in the one of a registration.");
    }

    [TestMethod]
    public void Nested_segments_of_the_same_name_must_have_the_view_that_one_registration_has()
    {
        var view = new ViewMap<Page>();

        var merged = Segments.Merge(
            new NameSegment("Tenant", nested: [new NameSegment("Staff", nested: [new NameSegment("Roles")])]),
            new NameSegment("Tenant", nested: [new NameSegment("Staff", view)])
        );

        var staff = Assert.ContainsSingle(merged.Nested, "Expected one nested segment from both registrations.");
        Assert.AreSame(view, staff.ViewMap, "Expected the view of the registration that has one.");
        Assert.ContainsSingle(staff.Nested, "Expected the segment that the other registration nests in it.");
    }

    [TestMethod]
    public void Nested_registrations_with_different_views_must_not_be_merged()
    {
        var first = new NameSegment("Tenant", nested: [new NameSegment("Staff", new ViewMap<Page>())]);
        var second = new NameSegment("Tenant", nested: [new NameSegment("Staff", new ViewMap<UserControl>())]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Segments.Merge(first, second), "Expected two views of one nested segment to be refused.");

        Assert.Contains("'Staff'", error.Message, "Expected the message to name the segment.");
    }

    [TestMethod]
    public void Nested_dialogs_of_the_same_name_must_not_be_merged()
    {
        var first = new NameSegment("Tenant", nested: [new DialogSegment("AddStaff")]);
        var second = new NameSegment("Tenant", nested: [new DialogSegment("AddStaff")]);

        var error = Assert.ThrowsExactly<InvalidOperationException>(() => Segments.Merge(first, second), "Expected two dialogs of one name to be refused.");

        Assert.Contains("'AddStaff'", error.Message, "Expected the message to name the dialog.");
    }

    [TestMethod]
    public void A_merged_segment_must_be_the_default_when_one_registration_is()
     => Assert.IsTrue(Segments.Merge(new NameSegment("Tenant"), new NameSegment("Tenant", isDefault: true)).IsDefault, "Expected the default page that the second registration declares.");

    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, true)]
    public void A_merged_segment_with_data_must_be_the_default_when_one_registration_is(bool first, bool second)
    {
        var merged = Segments.Merge(BuildingWith("Menu") with { IsDefault = first }, BuildingWith("Web") with { IsDefault = second });

        Assert.IsTrue(merged.IsDefault, "Expected the default page that one registration declares, in any order.");
    }

    [TestMethod]
    public void A_merged_segment_must_keep_the_permissions_of_both_registrations()
    {
        var merged = Segments.Merge(
            new NameSegment("Tenant", permissions: ["Staff.Read", "Roles.Read"]),
            new NameSegment("Tenant", permissions: ["Roles.Read", "Tenant.Read"])
        );
        var mergedWithData = Segments.Merge(
            BuildingWith("Menu") with { Permissions = ["Building.Read"] },
            BuildingWith("Web") with { Permissions = ["Web.Read"] }
        );

        Assert.AreSequenceEqual(new[] { "Staff.Read", "Roles.Read", "Tenant.Read" }, merged.Permissions, "Expected every permission of both registrations once.");
        Assert.AreSequenceEqual(new[] { "Building.Read", "Web.Read" }, mergedWithData.Permissions, "Expected the same for a segment with data.");
    }

    [TestMethod]
    public void Registrations_whose_values_have_different_names_must_not_be_merged()
    {
        var first = new NameSegment("Building", null, new DataSegment("BuildingInfo", null));
        var second = new NameSegment("Building", null, new DataSegment("Building", null));

        var error = Assert.ThrowsExactly<InvalidOperationException>(
            () => Segments.Merge(first, second),
            "Expected two names of one value to be refused, as the pages of one of the registrations would not find it."
        );

        Assert.Contains("'BuildingInfo'", error.Message, "Expected the message to name the value of the first registration.");
        Assert.Contains("'Building'", error.Message, "Expected the message to name the value of the second registration.");
    }

    [TestMethod]
    public void A_mandatory_value_must_not_be_merged_with_an_optional_one()
    {
        var first = new NameSegment("Building", null, new DataSegment("BuildingInfo", null, isMandatory: true));
        var second = new NameSegment("Building", null, new DataSegment("BuildingInfo", null, isMandatory: false));

        Assert.ThrowsExactly<InvalidOperationException>(
            () => Segments.Merge(first, second),
            "Expected a value that is mandatory in one registration only to be refused, as the order of the modules would decide."
        );
    }
}
