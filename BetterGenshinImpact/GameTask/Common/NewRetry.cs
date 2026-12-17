using BetterGenshinImpact.GameTask.AutoGeniusInvokation.Exception;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BetterGenshinImpact.Core.Recognition;
using BetterGenshinImpact.GameTask.Model.Area;
using BetterGenshinImpact.GameTask.Runtime;

namespace BetterGenshinImpact.GameTask.Common;

/// <summary>
/// https://stackoverflow.com/questions/1563191/cleanest-way-to-write-retry-logic
/// </summary>
public static class NewRetry
{
    /// <summary>
    /// Retry the specified operation. If a RetryException is thrown, it will be retried after the specified interval, up to maxAttemptCount times.
    /// </summary>
    /// <param name="action">Action to be performed</param>
    /// <param name="retryInterval">Retry interval</param>
    /// <param name="maxAttemptCount">Maximum number of attempts</param>
    public static void Do(Action action, TimeSpan retryInterval, int maxAttemptCount = 3)
    {
        _ = Do<object?>(() =>
        {
            action();
            return null;
        }, retryInterval, maxAttemptCount);
    }

    /// <summary>
    /// Retry the specified operation. If a RetryException is thrown, it will be retried after the specified interval. It will try maxAttemptCount times at most and return the operation result.
    /// </summary>
    /// <typeparam name="T">Return value type</typeparam>
    /// <param name="action">Action to be performed</param>
    /// <param name="retryInterval">Retry interval</param>
    /// <param name="maxAttemptCount">Maximum number of attempts</param>
    /// <returns>Operation result</returns>
    public static T Do<T>(Func<T> action, TimeSpan retryInterval, int maxAttemptCount = 3)
    {
        List<System.Exception> exceptions = [];

        for (int attempted = 0; attempted < maxAttemptCount; attempted++)
        {
            try
            {
                if (attempted > 0)
                {
                    Thread.Sleep(retryInterval);
                }

                return action();
            }
            catch (RetryException ex)
            {
                exceptions.Add(ex);
            }
        }

        if (exceptions.Count > 0)
        {
            throw exceptions.Last();
        }

        throw new AggregateException(exceptions);
    }

    /// <summary>
    /// Retries executing the action until true is returned or the maximum number of retries is reached.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="action">Judgment condition</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="retryTimes">Maximum number of retries</param>
    /// <param name="delayMs">Each retry interval (milliseconds) </param>
    /// <returns>Success</returns>
    public static async Task<bool> WaitForAction(GameRuntime runtime, Func<bool> action, CancellationToken ct, int retryTimes = 10, int delayMs = 1000)
    {
        for (var i = 0; i < retryTimes; i++)
        {
            await runtime.Delay(delayMs, ct);
            if (action())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Retries execution of an asynchronous action until true is returned or the maximum number of retries is reached.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="action">Judgment condition (asynchronous) </param>
    /// <param name="ct">Cancel token</param>
    /// <param name="retryTimes">Maximum number of retries</param>
    /// <param name="delayMs">Each retry interval (milliseconds) </param>
    /// <returns>Success</returns>
    public static async Task<bool> WaitForAction(GameRuntime runtime, Func<Task<bool>> action, CancellationToken ct, int retryTimes = 10, int delayMs = 1000)
    {
        for (var i = 0; i < retryTimes; i++)
        {
            await runtime.Delay(delayMs, ct);
            if (await action())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Retries until an element appears, performing keyboard or mouse operations.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="recognitionObject">Target object to be recognized</param>
    /// <param name="retryAction">Action performed on each retry</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="maxAttemptCount">Maximum number of attempts</param>
    /// <param name="retryInterval">Retry interval (milliseconds)</param>
    /// <returns> Whether element </returns> was successfully found
    public static async Task<bool> WaitForElementAppear(
        GameRuntime runtime,
        RecognitionObject recognitionObject,
        Action? retryAction,
        CancellationToken ct,
        int maxAttemptCount = 10,
        int retryInterval = 1000
    )
    {
        for (int i = 0; i < maxAttemptCount; i++)
        {
            if (ct.IsCancellationRequested) return false;

            // Perform retry operations (such as key presses)
            retryAction?.Invoke();

            // Wait for specified time
            await runtime.Delay(retryInterval, ct);

            // Take a screenshot and find elements
            using var screen = runtime.CaptureToRectArea();
            using var result = screen.Find(recognitionObject);

            // element has appeared
            if (!result.IsEmpty())
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Retry until an element disappears, using keyboard or mouse operations.
    /// </summary>
    /// <param name="runtime">Operating environment</param>
    /// <param name="recognitionObject">Target object to be recognized</param>
    /// <param name="retryAction">Action performed on each retry</param>
    /// <param name="ct">Cancel token</param>
    /// <param name="maxAttemptCount">Maximum number of attempts</param>
    /// <param name="retryInterval">Retry interval (milliseconds)</param>
    /// <returns>Whether it is successful or not, wait for the element to disappear</returns>
    public static async Task<bool> WaitForElementDisappear(
        GameRuntime runtime,
        RecognitionObject recognitionObject,
        Action? retryAction,
        CancellationToken ct,
        int maxAttemptCount = 10,
        int retryInterval = 1000)
    {
        for (int i = 0; i < maxAttemptCount; i++)
        {
            if (ct.IsCancellationRequested) return false;

            // Perform retry operations (such as key presses)
            retryAction?.Invoke();

            // Wait for specified time
            await runtime.Delay(retryInterval, ct);

            // Take a screenshot and find elements
            using var screen = runtime.CaptureToRectArea();
            using var result = screen.Find(recognitionObject);

            // Element has disappeared
            if (result.IsEmpty())
            {
                return true;
            }
        }

        return false;
    }

    public static async Task<bool> WaitForElementDisappear(
        GameRuntime runtime,
        RecognitionObject recognitionObject,
        Action<ImageRegion> retryAction, // Callback for receiving screenshots
        CancellationToken ct,
        int maxAttemptCount = 10,
        int retryInterval = 1000)
    {
        for (int i = 0; i < maxAttemptCount; i++)
        {
            if (ct.IsCancellationRequested) return false;

            // Take a screenshot and find elements
            using var screen = runtime.CaptureToRectArea();
            using var result = screen.Find(recognitionObject);

            // Element has disappeared
            if (result.IsEmpty()) return true;

            // Perform a retry operation (pass in the current screenshot)
            retryAction?.Invoke(screen);

            // Wait for specified time
            await runtime.Delay(retryInterval, ct);
        }

        return false;
    }
}