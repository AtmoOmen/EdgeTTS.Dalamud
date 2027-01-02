using System.Collections.Concurrent;

namespace EdgeTTS.Dalamud.Audio;

internal sealed class SpeechPlaybackCoordinator : IDisposable
{
    private readonly SemaphoreSlim                    queueSemaphore = new(1, 1);
    private readonly ConcurrentDictionary<Task, byte> activeTasks    = new();
    private readonly Lock                             cancelLock     = new();

    private CancellationTokenSource stopSource = new();
    private int                     isDisposed;

    public Task ExecuteAsync
    (
        PlaybackMode                  mode,
        Func<CancellationToken, Task> operation,
        CancellationToken             cancellationToken
    )
    {
        lock (cancelLock)
            ObjectDisposedException.ThrowIf(Volatile.Read(ref isDisposed) != 0, typeof(SpeechPlaybackCoordinator));

        if (mode == PlaybackMode.Interrupt)
            Stop();

        var globalToken = GetStopToken();

        var task = mode == PlaybackMode.Queue ?
                       RunQueuedAsync(operation, globalToken, cancellationToken) :
                       RunImmediateAsync(operation, globalToken, cancellationToken);

        activeTasks.TryAdd(task, 0);
        _ = task.ContinueWith
        (
            static (completed, state) =>
            {
                var dict = (ConcurrentDictionary<Task, byte>)state!;
                dict.TryRemove(completed, out _);
            },
            activeTasks,
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default
        );

        return task;
    }

    public void Stop()
    {
        CancellationTokenSource previous;

        lock (cancelLock)
        {
            if (Volatile.Read(ref isDisposed) != 0)
                return;

            previous   = stopSource;
            stopSource = new CancellationTokenSource();
        }

        try
        {
            previous.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // ignored
        }
        finally
        {
            previous.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
            return;

        CancellationTokenSource current;

        lock (cancelLock)
            current = stopSource;

        try
        {
            current.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // ignored
        }
        finally
        {
            current.Dispose();
        }

        queueSemaphore.Dispose();
    }

    private static async Task RunImmediateAsync
    (
        Func<CancellationToken, Task> operation,
        CancellationToken             globalToken,
        CancellationToken             requestToken
    )
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(globalToken, requestToken);
        await operation(linked.Token).ConfigureAwait(false);
    }

    private async Task RunQueuedAsync
    (
        Func<CancellationToken, Task> operation,
        CancellationToken             globalToken,
        CancellationToken             requestToken
    )
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(globalToken, requestToken);
        var       token  = linked.Token;

        await queueSemaphore.WaitAsync(token).ConfigureAwait(false);

        try
        {
            token.ThrowIfCancellationRequested();
            await operation(token).ConfigureAwait(false);
        }
        finally
        {
            queueSemaphore.Release();
        }
    }

    private CancellationToken GetStopToken()
    {
        lock (cancelLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref isDisposed) != 0, typeof(SpeechPlaybackCoordinator));
            return stopSource.Token;
        }
    }
}
