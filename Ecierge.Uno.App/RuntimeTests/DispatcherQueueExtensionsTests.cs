namespace Ecierge.Uno.App.RuntimeTests;

using System;
using System.Linq;
using System.Threading.Tasks;

using Ecierge.Uno.Navigation;

using Microsoft.UI.Dispatching;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using global::Uno.UI.RuntimeTests;

/// <summary>
/// Work that another thread gives to the queue of the user interface and waits for. The work can end before the thread
/// that queued it has started to wait, and the thread must get its result then too.
/// </summary>
[TestClass]
[RunsOnUIThread]
public sealed class DispatcherQueueExtensionsTests
{
    private const int Threads = 4;
    private const int CallsOfAThread = 2000;

    [TestMethod]
    public Task An_action_that_is_queued_from_another_thread_must_always_end()
     => CheckAllEndAsync(queue => queue.EnqueueAsync(() => { }));

    [TestMethod]
    public Task A_function_that_is_queued_from_another_thread_must_always_give_its_result()
     => CheckAllEndAsync(async queue => Assert.AreEqual(42L, await queue.EnqueueAsync(() => 42L)));

    [TestMethod]
    public Task An_asynchronous_action_that_is_queued_from_another_thread_must_always_end()
     => CheckAllEndAsync(queue => queue.EnqueueAsync(() => ValueTask.CompletedTask));

    [TestMethod]
    public Task An_asynchronous_function_that_is_queued_from_another_thread_must_always_give_its_result()
     => CheckAllEndAsync(async queue => Assert.AreEqual(4.2m, await queue.EnqueueAsync(() => ValueTask.FromResult(4.2m))));

    private static async Task CheckAllEndAsync(Func<DispatcherQueue, ValueTask> enqueue)
    {
        var queue = DispatcherQueue.GetForCurrentThread();
        var ended = new int[Threads];
        async Task CallAsync(int thread)
        {
            for (var call = 0; call < CallsOfAThread; call++)
            {
                await enqueue(queue).ConfigureAwait(false);
                ended[thread]++;
                // The call can go on on the thread of the user interface, which must not be the one that queues more
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            }
        }

        var calls = Task.WhenAll(Enumerable.Range(0, Threads).Select(thread => Task.Run(() => CallAsync(thread))));
        await Task.WhenAny(calls, Task.Delay(TimeSpan.FromSeconds(15)));

        Assert.IsTrue(calls.IsCompleted, $"Expected every call to end. Ended before the one that did not, for each thread: {string.Join(", ", ended)}");
        await calls;
    }
}
