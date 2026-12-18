namespace Ecierge.Uno.Navigation.Tests;

using Ecierge.Uno.Navigation;

/// <summary>
/// A constructor parameter of type <see cref="Task{T}"/> is given a task of the entity that may have another result type,
/// so the task is converted. The converted task has to complete whatever the original task does.
/// </summary>
[TestClass, UnitTestCategory, NavigationTestCategory]
public class TaskConverterTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    // The converted task is a Task of the destination type, so its result is read through the Result property
    private static async Task<object?> ResultOf(Task task, Type destinationType)
    {
        var converted = TypeExtensions.TaskConverter.Convert(task, destinationType);
        await converted.WaitAsync(Patience);
        return converted.GetType().GetProperty(nameof(Task<object>.Result))!.GetValue(converted);
    }

    // The scheduler runs one task at a time, as WebAssembly without multithreading does: whatever the function queues
    // there cannot start before the function ends
    private static Task<T> OnSingleThread<T>(Func<T> function)
     => Task.Factory.StartNew(
            function,
            CancellationToken.None,
            TaskCreationOptions.None,
            new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler);

    [TestMethod]
    public async Task A_result_that_fits_must_complete_the_converted_task_with_it()
    {
        var result = await ResultOf(Task.FromResult("text"), typeof(object));

        Assert.AreEqual("text", result, "Expected the result of the original task.");
    }

    [TestMethod]
    public async Task A_result_that_does_not_fit_must_fail_the_converted_task_instead_of_leaving_it_pending()
    {
        await Assert.ThrowsExactlyAsync<InvalidCastException>(
            () => ResultOf(Task.FromResult("text"), typeof(int)),
            "Expected the converted task to fail, not to wait for ever for a result that cannot be converted.");
    }

    [TestMethod]
    public async Task A_failed_task_must_fail_the_converted_task_with_the_same_exception()
    {
        var failure = new HttpRequestException("The server is down");
        var thrown = await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => ResultOf(Task.FromException<string>(failure), typeof(object)),
            "Expected the exception of the original task.");

        Assert.AreSame(failure, thrown, "Expected the exception itself and not a copy of it.");
    }

    [TestMethod]
    public async Task A_canceled_task_must_cancel_the_converted_task()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => ResultOf(Task.FromCanceled<string>(new CancellationToken(canceled: true)), typeof(object)),
            "Expected the converted task to be canceled with the original one.");
    }

    /// <summary>
    /// The constructor of a view model may read the result of the task that it is given. WebAssembly without
    /// multithreading cannot wait, so the task of an entity that is loaded already has to be complete when the
    /// constructor gets it.
    /// </summary>
    [TestMethod]
    public async Task A_complete_task_must_give_a_converted_task_that_is_complete_at_once()
    {
        var (succeeded, failed, canceled) = await OnSingleThread(() => (
            StatusOfConverted(Task.FromResult("text")),
            StatusOfConverted(Task.FromException<string>(new HttpRequestException("The server is down"))),
            StatusOfConverted(Task.FromCanceled<string>(new CancellationToken(canceled: true)))));

        Assert.AreEqual(TaskStatus.RanToCompletion, succeeded, "Expected the result to be there without waiting.");
        Assert.AreEqual(TaskStatus.Faulted, failed, "Expected the failure to be there without waiting.");
        Assert.AreEqual(TaskStatus.Canceled, canceled, "Expected the cancellation to be there without waiting.");

        static TaskStatus StatusOfConverted(Task task) => TypeExtensions.TaskConverter.Convert(task, typeof(object)).Status;
    }

    [TestMethod]
    public void A_pending_task_must_complete_the_converted_task_as_soon_as_it_completes()
    {
        var loading = new TaskCompletionSource<string>();
        var converted = TypeExtensions.TaskConverter.Convert(loading.Task, typeof(object));
        Assert.IsFalse(converted.IsCompleted, "Expected the converted task to wait for the original one.");

        loading.SetResult("text");

        Assert.IsTrue(converted.IsCompletedSuccessfully, "Expected the converted task to be complete with the original one.");
    }

    [TestMethod]
    public async Task A_null_result_must_fit_a_reference_type_and_a_nullable_type_but_not_a_value_type()
    {
        Assert.IsNull(await ResultOf(Task.FromResult<string?>(null), typeof(string)), "Expected null to fit a reference type.");
        Assert.IsNull(await ResultOf(Task.FromResult<int?>(null), typeof(int?)), "Expected null to fit a nullable type.");

        await Assert.ThrowsExactlyAsync<InvalidCastException>(
            () => ResultOf(Task.FromResult<string?>(null), typeof(int)),
            "Expected null not to fit a value type.");
    }

    [TestMethod]
    public void A_task_without_a_result_must_be_refused()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => TypeExtensions.TaskConverter.Convert(new Task(() => { }), typeof(object)),
            "Expected a task that returns nothing to have nothing to convert.");
    }
}
