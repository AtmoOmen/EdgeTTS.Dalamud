using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace EdgeTTS.Dalamud.Audio;

internal static class AudioPlaybackPlayer
{
    public static async Task PlayFileAsync
    (
        string            filePath,
        int               volume,
        string?           deviceID,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        await using var audioFile = new AudioFileReader(filePath);
        var volumeSrc = new VolumeSampleProvider(audioFile)
        {
            Volume = Math.Clamp(volume, 0, 100) / 100f
        };

        await PlaySampleProviderAsync(volumeSrc, deviceID, cancellationToken).ConfigureAwait(false);
    }

    public static async Task PlayPCMStreamAsync
    (
        IAsyncEnumerable<float[]> chunks,
        int                       sampleRate,
        float                     speedScale,
        int                       volume,
        string?                   deviceID,
        CancellationToken         cancellationToken
    )
    {
        var provider = new BufferedPCMProvider(sampleRate, speedScale);
        provider.SetVolume(volume);

        var  enumerator = chunks.GetAsyncEnumerator(cancellationToken);
        bool hasFirst;

        try
        {
            hasFirst = await enumerator.MoveNextAsync().ConfigureAwait(false);
        }
        catch
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        if (!hasFirst)
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
            return;
        }

        provider.Enqueue(enumerator.Current);

        var producerTask = Task.Run
        (
            async () =>
            {
                try
                {
                    while (await enumerator.MoveNextAsync().ConfigureAwait(false))
                        provider.Enqueue(enumerator.Current);
                }
                catch (OperationCanceledException)
                {
                    // ignored
                }
                finally
                {
                    provider.CompleteInput();
                    await enumerator.DisposeAsync().ConfigureAwait(false);
                }
            },
            cancellationToken
        );

        try
        {
            await PlaySampleProviderAsync(provider, deviceID, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            provider.Clear();

            try
            {
                await producerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // ignored
            }
        }
    }

    private static async Task PlaySampleProviderAsync
    (
        ISampleProvider   source,
        string?           deviceID,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var (player, device) = CreateOutputPlayer(source, deviceID);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        using (device)
        using (player)
        {
            player.PlaybackStopped += OnStopped;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                player.Play();

                await using var registration = cancellationToken.Register
                (
                    static state =>
                    {
                        var target = (IWavePlayer)state!;

                        try
                        {
                            target.Stop();
                        }
                        catch
                        {
                            // ignored
                        }
                    },
                    player
                );

                await stopped.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            finally
            {
                try
                {
                    player.Stop();
                }
                catch
                {
                    // ignored
                }

                player.PlaybackStopped -= OnStopped;
            }
        }

        return;

        void OnStopped
        (
            object?          sender,
            StoppedEventArgs e
        ) =>
            stopped.TrySetResult();
    }

    private static (IWavePlayer Player, MMDevice? Device) CreateOutputPlayer
    (
        ISampleProvider source,
        string?         deviceID
    )
    {
        if (AudioDeviceCatalog.TryResolveDevice(deviceID, out var device) && device != null)
        {
            try
            {
                var wasapi  = new WasapiOut(device, AudioClientShareMode.Shared, true, WASAPI_LATENCY_MS);
                var adapted = AdaptFormat(source, wasapi.OutputWaveFormat);
                wasapi.Init(adapted);
                return (wasapi, device);
            }
            catch
            {
                device.Dispose();
            }
        }

        var waveOut = new WaveOutEvent();
        waveOut.Init(source);
        return (waveOut, null);
    }

    private static ISampleProvider AdaptFormat
    (
        ISampleProvider source,
        WaveFormat      targetFormat
    )
    {
        var current = source;

        if (current.WaveFormat.SampleRate != targetFormat.SampleRate)
            current = new WdlResamplingSampleProvider(current, targetFormat.SampleRate);

        current = (current.WaveFormat.Channels, targetFormat.Channels) switch
        {
            (1, 2) => new MonoToStereoSampleProvider(current),
            (2, 1) => new StereoToMonoSampleProvider(current),
            _      => current
        };

        return current;
    }

    #region 常量

    private const int WASAPI_LATENCY_MS = 60;

    #endregion
}
