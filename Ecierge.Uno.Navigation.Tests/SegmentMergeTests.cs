namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation.Helpers;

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
}
