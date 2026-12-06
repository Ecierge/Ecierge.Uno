namespace Ecierge.Uno.App.RuntimeTests;

using Ecierge.Uno.Navigation;

using Microsoft.UI.Xaml.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// The dependency properties of the navigation actions that pages declare in XAML.
/// </summary>
/// <remarks>
/// Uno registers a dependency property once per owner type and name, and a second registration throws in the type initializer, so a page that uses both kinds of actions fails to load. WinUI accepts the second registration.
/// </remarks>
[TestClass]
[RunsOnUIThread]
public sealed class NavigateActionTests
{
    [TestMethod]
    public void Route_and_segment_actions_must_each_register_their_own_TargetElement_property()
    {
        var routeAction = new NavigateLocalRouteAction();
        var segmentAction = new NavigateLocalSegmentAction();
        var routeTarget = new Border();
        var segmentTarget = new Border();

        routeAction.TargetElement = routeTarget;
        segmentAction.TargetElement = segmentTarget;

        Assert.AreNotSame(NavigateSegmentActionBase.TargetElementProperty, NavigateTargetRouteActionBase.TargetElementProperty);
        Assert.AreSame(routeTarget, routeAction.TargetElement);
        Assert.AreSame(segmentTarget, segmentAction.TargetElement);
    }
}
