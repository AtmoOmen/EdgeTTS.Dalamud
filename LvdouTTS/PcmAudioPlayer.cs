using System.Collections.Concurrent;
using NAudio.Wave;

namespace LvdouTTS;

public sealed class PcmAudioPlayer : IDisposable, IAsyncDisposable
{
    private readonly BlockingCollection<float[]> queue = new();
    private readonly IWavePlayer                 waveOut;
    private readonly QueuedSampleProvider        sampleProvider;
    private readonly TaskCompletionSource        playbackStopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private int isDisposed;
    private int isCompleted;

    public PcmAudioPlayer
    (
        int audioDeviceID = -1
    )
    {
        sampleProvider = new QueuedSampleProvider(queue);
        waveOut        = CreateWavePlayer(audioDeviceID);

        waveOut.PlaybackStopped += OnPlaybackStopped;
    }

    public bool IsPlaying => waveOut.PlaybackState == PlaybackState.Playing;

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
            return;

        CompleteInput();

        try
        {
            waveOut.Stop();
        }
        catch
        {
            // ignored
        }

        waveOut.PlaybackStopped -= OnPlaybackStopped;
        waveOut.Dispose();
        queue.Dispose();
        playbackStopped.TrySetResult();
    }

    public void Enqueue
    (
        float[] samples
    )
    {
        if (samples.Length == 0 || Volatile.Read(ref isDisposed) != 0 || Volatile.Read(ref isCompleted) != 0)
            return;

        try
        {
            queue.Add(samples);
        }
        catch (InvalidOperationException)
        {
            // ignored
        }
    }

    public void CompleteInput()
    {
        if (Interlocked.Exchange(ref isCompleted, 1) != 0)
            return;

        try
        {
            queue.CompleteAdding();
        }
        catch (ObjectDisposedException)
        {
            // ignored
        }
    }

    public void Stop()
    {
        if (Volatile.Read(ref isDisposed) != 0)
            return;

        CompleteInput();

        try
        {
            waveOut.Stop();
        }
        catch
        {
            // ignored
        }
    }

    public async Task PlayAsync
    (
        int               volume            = 100,
        CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();
        sampleProvider.SetVolume(volume);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            waveOut.Init(sampleProvider);
            cancellationToken.ThrowIfCancellationRequested();
            waveOut.Play();

            await playbackStopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        finally
        {
            Stop();
        }
    }

    private void OnPlaybackStopped
    (
        object?          sender,
        StoppedEventArgs e
    ) =>
        playbackStopped.TrySetResult();

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(Volatile.Read(ref isDisposed) != 0, typeof(PcmAudioPlayer));

    private static IWavePlayer CreateWavePlayer
    (
        int audioDeviceID
    )
    {
        if (audioDeviceID >= 0 && audioDeviceID < WaveOut.DeviceCount)
        {
            try
            {
                return new WaveOutEvent { DeviceNumber = audioDeviceID };
            }
            catch
            {
                // ignored
            }
        }

        try
        {
            return new DirectSoundOut();
        }
        catch
        {
            return new WaveOutEvent();
        }
    }

    private sealed class QueuedSampleProvider
    (
        BlockingCollection<float[]> queue
    ) : ISampleProvider
    {
        private          float[]?                    current;
        private          int                         currentOffset;
        private          int                         remainingGap;
        private          bool                        hasOutputAny;
        private          float                       volume = 1f;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(LvdouModel.SAMPLE_RATE, 1);

        public void SetVolume
        (
            int value
        ) =>
            Volatile.Write(ref volume, Math.Clamp(value, 0, 100) / 100f);

        public int Read
        (
            float[] buffer,
            int     offset,
            int     count
        )
        {
            var gain    = Volatile.Read(ref volume);
            var written = 0;

            while (written < count)
            {
                if (remainingGap > 0)
                {
                    var silenceCount = Math.Min(remainingGap, count - written);
                    Array.Clear(buffer, offset + written, silenceCount);
                    remainingGap -= silenceCount;
                    written      += silenceCount;
                    continue;
                }

                if (current == null || currentOffset >= current.Length)
                {
                    current       = null;
                    currentOffset = 0;

                    if (queue.TryTake(out var next))
                    {
                        current = next;

                        if (hasOutputAny)
                        {
                            remainingGap = SENTENCE_GAP_SAMPLES;
                            continue;
                        }

                        hasOutputAny = true;
                    }
                    else if (queue.IsCompleted)
                        break;
                    else
                    {
                        try
                        {
                            current = queue.Take();
                        }
                        catch (InvalidOperationException)
                        {
                            break;
                        }

                        if (hasOutputAny)
                        {
                            remainingGap = SENTENCE_GAP_SAMPLES;
                            continue;
                        }

                        hasOutputAny = true;
                    }
                }

                var available = current.Length - currentOffset;
                var toCopy    = Math.Min(available, count - written);

                for (var i = 0; i < toCopy; i++)
                    buffer[offset + written + i] = Math.Clamp(current[currentOffset + i] * gain, -1f, 1f);

                currentOffset += toCopy;
                written       += toCopy;
            }

            return written;
        }
    }

    #region 常量

    private const int SENTENCE_GAP_SAMPLES = LvdouModel.SAMPLE_RATE * 18 / 100;

    #endregion
}
