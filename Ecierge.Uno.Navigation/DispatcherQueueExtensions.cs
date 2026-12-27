namespace Ecierge.Uno.Navigation;

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using Microsoft.UI.Dispatching;

/// <summary>
/// Runs work on the thread of a <see cref="DispatcherQueue"/> and waits for it.
/// </summary>
/// <remarks>
/// Every method reads the task of its builder before it queues the work. The builder creates the task when it is read
/// first and loses a result that is set at that moment, so work that ends on the other thread by then would leave its
/// caller waiting forever.
/// </remarks>
public static class DispatcherQueueExtensions
{
    private static readonly bool IsHasThreadAccessPropertyAvailable = true;

    /// <summary>
    /// Runs an action on the thread of the queue, at once when the caller is on that thread.
    /// </summary>
    /// <param name="dispatcher">The queue.</param>
    /// <param name="function">The action.</param>
    /// <param name="priority">The priority of the action in the queue.</param>
    /// <returns>A task that ends with the action, and with its exception if it throws.</returns>
    /// <exception cref="InvalidOperationException">
    /// The queue takes no more work because its thread has ended. The returned task has this exception.
    /// </exception>
    public static ValueTask EnqueueAsync(this DispatcherQueue dispatcher, Action function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (IsHasThreadAccessPropertyAvailable && dispatcher.HasThreadAccess)
        {
            function();
            return ValueTask.CompletedTask;
        }

        return TryEnqueueAsync(dispatcher, function, priority);
        static ValueTask TryEnqueueAsync(DispatcherQueue dispatcher, Action function, DispatcherQueuePriority priority)
        {
            var taskCompletionSource = PoolingAsyncValueTaskMethodBuilder.Create();
            var task = taskCompletionSource.Task;
            if (!dispatcher.TryEnqueue(priority, delegate
            {
                try
                {
                    function();
                    taskCompletionSource.SetResult();
                }
                catch (Exception exception)
                {
                    taskCompletionSource.SetException(exception);
                }
            }))
            {
                taskCompletionSource.SetException(GetEnqueueException("Failed to enqueue the operation"));
            }

            return task;
        }
    }

    /// <summary>
    /// Runs a function on the thread of the queue, at once when the caller is on that thread.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="dispatcher">The queue.</param>
    /// <param name="function">The function.</param>
    /// <param name="priority">The priority of the function in the queue.</param>
    /// <returns>A task that has the result of the function, or its exception if it throws.</returns>
    /// <exception cref="InvalidOperationException">
    /// The queue takes no more work because its thread has ended. The returned task has this exception.
    /// </exception>
    public static ValueTask<T> EnqueueAsync<T>(this DispatcherQueue dispatcher, Func<T> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (IsHasThreadAccessPropertyAvailable && dispatcher.HasThreadAccess)
        {
            return ValueTask.FromResult(function());
        }

        return TryEnqueueAsync(dispatcher, function, priority);
        static ValueTask<T> TryEnqueueAsync(DispatcherQueue dispatcher, Func<T> function, DispatcherQueuePriority priority)
        {
            var taskCompletionSource = PoolingAsyncValueTaskMethodBuilder<T>.Create();
            var task = taskCompletionSource.Task;
            if (!dispatcher.TryEnqueue(priority, delegate
            {
                try
                {
                    taskCompletionSource.SetResult(function());
                }
                catch (Exception exception)
                {
                    taskCompletionSource.SetException(exception);
                }
            }))
            {
                taskCompletionSource.SetException(GetEnqueueException("Failed to enqueue the operation"));
            }

            return task;
        }
    }

    /// <summary>
    /// Runs an asynchronous function on the thread of the queue, at once when the caller is on that thread.
    /// </summary>
    /// <param name="dispatcher">The queue.</param>
    /// <param name="function">The function.</param>
    /// <param name="priority">The priority of the function in the queue.</param>
    /// <returns>A task that ends with the task of the function, and with its exception if it fails.</returns>
    /// <exception cref="InvalidOperationException">
    /// The queue takes no more work because its thread has ended. The returned task has this exception.
    /// </exception>
    public static ValueTask EnqueueAsync(this DispatcherQueue dispatcher, Func<ValueTask> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (IsHasThreadAccessPropertyAvailable && dispatcher.HasThreadAccess)
        {
            return function();
        }

        return TryEnqueueAsync(dispatcher, function, priority);
        static ValueTask TryEnqueueAsync(DispatcherQueue dispatcher, Func<ValueTask> function, DispatcherQueuePriority priority)
        {
            var taskCompletionSource = PoolingAsyncValueTaskMethodBuilder.Create();
            var task = taskCompletionSource.Task;
            if (!dispatcher.TryEnqueue(priority, async delegate
            {
                try
                {
                    await function().ConfigureAwait(false);
                    taskCompletionSource.SetResult();
                }
                catch (Exception exception)
                {
                    taskCompletionSource.SetException(exception);
                }
            }))
            {
                taskCompletionSource.SetException(GetEnqueueException("Failed to enqueue the operation"));
            }

            return task;
        }
    }

    /// <summary>
    /// Runs an asynchronous function with a result on the thread of the queue, at once when the caller is on that thread.
    /// </summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="dispatcher">The queue.</param>
    /// <param name="function">The function.</param>
    /// <param name="priority">The priority of the function in the queue.</param>
    /// <returns>A task that has the result of the task of the function, or its exception if it fails.</returns>
    /// <exception cref="InvalidOperationException">
    /// The queue takes no more work because its thread has ended. The returned task has this exception.
    /// </exception>
    public static ValueTask<T> EnqueueAsync<T>(this DispatcherQueue dispatcher, Func<ValueTask<T>> function, DispatcherQueuePriority priority = DispatcherQueuePriority.Normal)
    {
        if (IsHasThreadAccessPropertyAvailable && dispatcher.HasThreadAccess)
        {
            return function();
        }

        return TryEnqueueAsync(dispatcher, function, priority);
        static ValueTask<T> TryEnqueueAsync(DispatcherQueue dispatcher, Func<ValueTask<T>> function, DispatcherQueuePriority priority)
        {
            Func<ValueTask<T>> function2 = function;
            PoolingAsyncValueTaskMethodBuilder<T> taskCompletionSource = PoolingAsyncValueTaskMethodBuilder<T>.Create();
            var task = taskCompletionSource.Task;
            if (!dispatcher.TryEnqueue(priority, async delegate
            {
                try
                {
                    ValueTask<T> task2 = function2();
                    T result = await task2.ConfigureAwait(continueOnCapturedContext: false);
                    taskCompletionSource.SetResult(result);
                }
                catch (Exception exception2)
                {
                    taskCompletionSource.SetException(exception2);
                }
            }))
            {
                taskCompletionSource.SetException(GetEnqueueException("Failed to enqueue the operation"));
            }

            return task;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static InvalidOperationException GetEnqueueException(string message)
    {
        return new InvalidOperationException(message);
    }
}
