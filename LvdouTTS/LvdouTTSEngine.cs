using System.Collections.Concurrent;
using System.Diagnostics;

namespace LvdouTTS;

public sealed class LvdouTTSEngine : IDisposable
{
    private readonly Action<string>?                            logHandler;
    private readonly Lazy<LvdouSynthesizer>                     synthesizer;
    private readonly ConcurrentDictionary<PcmAudioPlayer, byte> activePlayers = new();

    private CancellationTokenSource cancelSource = new();
    private int                     isDisposed;

    public LvdouTTSEngine
    (
        Action<string>? logHandler = null
    )
    {
        this.logHandler = logHandler;
        synthesizer     = new(() => new(LvdouModel.LoadFromEmbeddedResource()), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsDisposed => Volatile.Read(ref isDisposed) != 0;

    public void WarmUp()
    {
        if (IsDisposed)
            return;

        var sw = Stopwatch.StartNew();
        _ = synthesizer.Value;
        LvdouTextFrontend.WarmUp();
        sw.Stop();
        Log($"模型与拼音词典预热完成, 耗时: {sw.ElapsedMilliseconds}ms");
    }

    public void Speak
    (
        string                               text,
        string?                              presetId            = null,
        int                                  speed               = 100,
        int                                  pitch               = 100,
        int                                  volume              = 100,
        int                                  deviceID            = -1,
        IReadOnlyDictionary<string, string>? phonemeReplacements = null
    )
    {
        ThrowIfDisposed();
        var token = GetStopToken();
        _ = RunDetachedAsync(() => SpeakAsync(text, presetId, speed, pitch, volume, deviceID, phonemeReplacements, token));
    }

    public async Task SpeakAsync
    (
        string                               text,
        string?                              presetId            = null,
        int                                  speed               = 100,
        int                                  pitch               = 100,
        int                                  volume              = 100,
        int                                  deviceID            = -1,
        IReadOnlyDictionary<string, string>? phonemeReplacements = null,
        CancellationToken                    cancellationToken   = default
    )
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(text))
            return;

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(GetStopToken(), cancellationToken);
        var       token     = linkedCts.Token;

        var replaced = ApplyReplacements(text, phonemeReplacements);
        var preset   = LvdouVoicePreset.GetOrDefault(presetId);
        var synth    = await Task.Run(() => synthesizer.Value,                                    token).ConfigureAwait(false);
        var pinyins  = await Task.Run(() => LvdouTextFrontend.ConvertToSentencePinyins(replaced), token).ConfigureAwait(false);

        if (pinyins.Count == 0)
            return;

        var player = new PcmAudioPlayer(deviceID);
        activePlayers.TryAdd(player, 0);

        var producerTask = Task.Run
        (
            () =>
            {
                try
                {
                    var sw = Stopwatch.StartNew();

                    foreach (var pinyin in pinyins)
                    {
                        token.ThrowIfCancellationRequested();
                        var pcm = synth.SynthesizeSentence(pinyin, preset, speed, pitch);

                        if (pcm is { Length: > 0 })
                            player.Enqueue(pcm);
                    }

                    sw.Stop();
                    Log($"本地合成完成 ({pinyins.Count} 句), 耗时: {sw.ElapsedMilliseconds}ms");
                }
                catch (OperationCanceledException)
                {
                    // ignored
                }
                catch (Exception ex)
                {
                    Log($"本地合成异常: {ex.Message}");
                }
                finally
                {
                    player.CompleteInput();
                }
            },
            token
        );

        try
        {
            await player.PlayAsync(volume, token).ConfigureAwait(false);
        }
        finally
        {
            player.Stop();
            activePlayers.TryRemove(player, out _);

            try
            {
                await producerTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // ignored
            }

            await player.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void Stop()
    {
        ThrowIfDisposed();
        CancelActive();
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
            return;

        CancelActive();
    }

    private void CancelActive()
    {
        foreach (var player in activePlayers.Keys)
            player.Stop();

        var previous = Interlocked.Exchange(ref cancelSource, new CancellationTokenSource());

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

    private CancellationToken GetStopToken()
    {
        while (true)
        {
            var source = Volatile.Read(ref cancelSource);

            try
            {
                return source.Token;
            }
            catch (ObjectDisposedException)
            {
                ObjectDisposedException.ThrowIf(IsDisposed, typeof(LvdouTTSEngine));
            }
        }
    }

    private async Task RunDetachedAsync
    (
        Func<Task> operation
    )
    {
        try
        {
            await operation().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Log("本地语音任务取消了");
        }
        catch (Exception ex)
        {
            Log($"本地语音任务异常: {ex.Message}");
        }
    }

    private static string ApplyReplacements
    (
        string                               text,
        IReadOnlyDictionary<string, string>? replacements
    )
    {
        if (replacements == null || replacements.Count == 0)
            return text;

        foreach (var (word, replacement) in replacements)
            text = text.Replace(word, replacement, StringComparison.Ordinal);

        return text;
    }

    private void Log
    (
        string message
    ) =>
        logHandler?.Invoke($"[LvdouTTS] {message}");

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(IsDisposed, typeof(LvdouTTSEngine));
}
