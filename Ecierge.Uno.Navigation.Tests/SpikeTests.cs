namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;

using Microsoft.Extensions.DependencyInjection;

[TestClass, UnitTestCategory, NavigationTestCategory]
public class SpikeTests
{
    [TestMethod]
    public void NavigationData_must_be_created_without_a_user_interface()
    {
        var data = NavigationData.Empty.Add("building", "id-1");

        var item = Assert.ContainsSingle(data, "Expected the data to hold the added item only.");
        Assert.AreEqual("building", item.Key, "Expected the name of the item.");
        Assert.AreEqual("id-1", item.Value, "Expected the value of the item.");
    }

    [TestMethod]
    public void Empty_route_must_have_no_segments()
    {
        var route = Routing.Route.Empty;

        Assert.IsEmpty(route.Segments, "Expected an empty route to have no segments.");
    }

    [TestMethod]
    public void Navigation_services_must_be_registered_without_a_user_interface()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddNavigation();
        using var provider = services.BuildServiceProvider();

        var status = provider.GetRequiredService<INavigationStatus>();

        Assert.IsNotNull(status, "Expected the navigation status service to be registered.");
    }
}
