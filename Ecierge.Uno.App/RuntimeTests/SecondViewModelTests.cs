namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Collections.Generic;
using System.Threading;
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

    [TestMethod]
    public void A_reload_that_fails_must_show_the_failure_and_throw_nothing_on_the_thread_of_the_page()
    {
        var loads = new List<TaskCompletionSource<Entity>>();
        var context = new RecordingSynchronizationContext();
        var previous = SynchronizationContext.Current;
        // The command runs as on the thread of the user interface, whose context gets what the command throws
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            using var page = ReloadWhileLoading(loads);

            loads[1].SetException(new InvalidOperationException("The server is down"));
            context.RunPosted();

            Assert.IsEmpty(context.Thrown, "Expected the command not to throw the failure that the page shows, because nobody would handle it.");
            Assert.AreEqual("Could not load: The server is down", page.LoadedAt, "Expected the page to show the failure.");
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    /// <summary>
    /// Keeps what is posted to it until the test runs it, and records what the posted work throws: on the thread of the
    /// user interface that would be an exception that nobody handles.
    /// </summary>
    private sealed class RecordingSynchronizationContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> posted = new();

        public List<Exception> Thrown { get; } = new();

        public override void Post(SendOrPostCallback d, object? state) => posted.Enqueue((d, state));

        public override void Send(SendOrPostCallback d, object? state) => d(state);

        /// <summary>
        /// Runs the work that was posted, also the work that it posts.
        /// </summary>
        public void RunPosted()
        {
            while (posted.TryDequeue(out var work))
            {
                try
                {
                    work.Callback(work.State);
                }
                catch (Exception ex)
                {
                    Thrown.Add(ex);
                }
            }
        }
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