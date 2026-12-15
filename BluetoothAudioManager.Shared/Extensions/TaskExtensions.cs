using System.Runtime.ExceptionServices;

namespace BluetoothAudioManager.Shared.Extensions;

/// <summary>Starting work that nothing waits for, such as from a click, without async void.</summary>
public static class TaskExtensions
{
    /// <summary>
    /// Lets the task run on without waiting for it. If it fails, the error is raised again where the task was started,
    /// on the window's thread when there is one, so a failure is never hidden.
    /// </summary>
    public static void Forget(this Task task)
    {
        var context = SynchronizationContext.Current;
        task.ContinueWith(
            ended =>
            {
                var error = ExceptionDispatchInfo.Capture(
                    ended.IsCanceled ? new TaskCanceledException(ended) : ended.Exception!.InnerException ?? ended.Exception!);
                if (context is null)
                    ThreadPool.QueueUserWorkItem(_ => error.Throw());
                else
                    context.Post(_ => error.Throw(), null);
            },
            CancellationToken.None,
            TaskContinuationOptions.NotOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }
}
