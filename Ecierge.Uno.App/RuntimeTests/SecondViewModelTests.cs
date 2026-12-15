namespace Ecierge.Uno.App.RuntimeTests;

using System.Collections.Generic;
using System.Threading.Tasks;

using Ecierge.Uno.App.Models;
using Ecierge.Uno.App.Presentation;
using Ecierge.Uno.Navigation;

using Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// The page of an entity of the sample, which loads the entity again from the last breadcrumb.
/// </summary>
[TestClass]
public sealed class SecondViewModelTests
{
    [TestMethod]
    public void A_load_that_a_reload_replaced_and_that_ends_first_must_not_change_the_page()
    {
        var loads = new List<TaskCompletionSource<Entity>>();
        using var page = ReloadWhileLoading(loads);

        loads[0].SetResult(new Entity("sunset-tower", "Old name"));

        Assert.AreEqual("Loading…", page.LoadedAt, "Expected the page to wait for the reload.");
        Assert.IsNull(page.Name, "Expected the page not to show the entity of the load that was replaced.");

        loads[1].SetResult(new Entity("sunset-tower", "New name"));

        Assert.AreEqual("New name", page.Name, "Expected the entity of the reload.");
        Assert.AreNotEqual("Loading…", page.LoadedAt, "Expected the page to show that the entity has loaded.");
    }

    [TestMethod]
    public void A_load_that_a_reload_replaced_and_that_ends_last_must_not_change_the_page()
    {
        var loads = new List<TaskCompletionSource<Entity>>();
        using var page = ReloadWhileLoading(loads);

        loads[1].SetResult(new Entity("sunset-tower", "New name"));
        loads[0].SetResult(new Entity("sunset-tower", "Old name"));

        Assert.AreEqual("New name", page.Name, "Expected the entity of the reload.");
        Assert.AreNotEqual("Loading…", page.LoadedAt, "Expected the page to show that the entity has loaded.");
    }

    /// <summary>
    /// Shows the page of an entity and loads the entity again while its first load is under way.
    /// </summary>
    /// <param name="loads">Gets the loads of the entity in the order they start.</param>
    /// <returns>The page, whose two loads are still under way.</returns>
    private static SecondViewModel ReloadWhileLoading(List<TaskCompletionSource<Entity>> loads)
    {
        var entity = new NavigationEntity<Entity>("sunset-tower", _ =>
        {
            var load = new TaskCompletionSource<Entity>();
            loads.Add(load);
            return load.Task;
        });
        var page = new SecondViewModel(entity);
        page.RefreshCommand.Execute(null);
        Assert.HasCount(2, loads, "Expected the reload to start a second load while the first one is under way.");
        return page;
    }
}