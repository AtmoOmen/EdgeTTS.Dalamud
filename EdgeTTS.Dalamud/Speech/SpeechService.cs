using System.Net;
using Dalamud.Plugin.Services;
using EdgeTTS.Dalamud.Audio;
using EdgeTTS.Dalamud.Text;
using EdgeTTS.Models;
using LvdouTTS;

namespace EdgeTTS.Dalamud.Speech;

internal sealed class SpeechService : IDisposable
{
    private readonly PluginConfig              config;
    private readonly IPluginLog                pluginLog;
    private readonly SpeechPlaybackCoordinator coordinator = new();

    public SpeechService
    (
        string       cacheFolder,
        string       voiceFolder,
        PluginConfig config,
        IPluginLog   pluginLog
    )
    {
        this.config    = config;
        this.pluginLog = pluginLog;

        EdgeEngine  = new(cacheFolder, voiceFolder, str => pluginLog.Debug(str));
        LvdouEngine = new(str => pluginLog.Debug(str));
        Devices     = new AudioDeviceCatalog();

        ApplyEdgeOptions();
    }

    public EdgeTTSEngine EdgeEngine { get; }

    public LvdouTTSEngine LvdouEngine { get; }

    public AudioDeviceCatalog Devices { get; }

    public void WarmUpLvdouInBackground
    (
        CancellationToken cancellationToken = default
    ) =>
        _ = Task.Run
        (
            () =>
            {
                try
                {
                    LvdouEngine.WarmUp();
                }
                catch (OperationCanceledException)
                {
                    // ignored
                }
                catch (Exception ex)
                {
                    pluginLog.Error(ex, "绿豆 TTS 预热失败");
                }
            },
            cancellationToken
        );

    public void ApplyEdgeOptions()
    {
        EdgeEngine.SynthesisTimeout = TimeSpan.FromSeconds(Math.Clamp(config.SynthesisTimeoutSeconds, 1, 120));
        EdgeEngine.MaxCacheBytes = config.MaxCacheSizeMB <= 0 ?
                                       0 :
                                       config.MaxCacheSizeMB * 1024L * 1024L;
        EdgeEngine.Proxy = config.UseProxy && TryCreateProxy(config.ProxyAddress, out var proxy) ?
                               proxy :
                               null;
    }

    public SpeechPreview Preview
    (
        string text
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return new SpeechPreview(config.EngineType, false, string.Empty, [], []);

        var preprocessed = Preprocess(text);

        if (config.EngineType == SynthesisEngineType.EdgeTTS)
            return new SpeechPreview(SynthesisEngineType.EdgeTTS, false, preprocessed.Text, [], []);

        var analysis     = LvdouEngine.AnalyzeText(preprocessed.Text, preprocessed.PinyinLexicon);
        var usedFallback = ShouldFallbackToEdge(analysis);
        var effective = usedFallback ?
                            SynthesisEngineType.EdgeTTS :
                            SynthesisEngineType.Lvdou;

        return new SpeechPreview(effective, usedFallback, preprocessed.Text, analysis.Sentences, analysis.Warnings);
    }

    public void Speak
    (
        string text,
        int?   speed  = null,
        int?   pitch  = null,
        int?   volume = null
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _ = RunDetachedAsync(() => SpeakAsync(text, speed, pitch, volume, CancellationToken.None));
    }

    public Task SpeakAsync
    (
        string            text,
        int?              speed,
        int?              pitch,
        int?              volume,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return Task.CompletedTask;

        var effectiveSpeed  = Math.Clamp(speed  ?? config.Speed,  1, 200);
        var effectivePitch  = Math.Clamp(pitch  ?? config.Pitch,  1, 200);
        var effectiveVolume = Math.Clamp(volume ?? config.Volume, 0, 100);
        var deviceID        = config.AudioDeviceID;
        var mode            = config.PlaybackMode;

        return coordinator.ExecuteAsync
        (
            mode,
            async token =>
            {
                var preprocessed = Preprocess(text);

                if (config.EngineType == SynthesisEngineType.Lvdou)
                {
                    var analysis = LvdouEngine.AnalyzeText(preprocessed.Text, preprocessed.PinyinLexicon);

                    if (!ShouldFallbackToEdge(analysis))
                    {
                        var preset     = LvdouVoicePreset.GetOrDefault(config.LvdouVoice);
                        var speedScale = preset.SpeedScale * effectiveSpeed / 100f;
                        var stream = LvdouEngine.SynthesizeSentencesAsync
                        (
                            preprocessed.Text,
                            preset.ID,
                            effectiveSpeed,
                            effectivePitch,
                            preprocessed.PinyinLexicon,
                            token
                        );
                        await AudioPlaybackPlayer.PlayPCMStreamAsync
                        (
                            stream,
                            LvdouTTSEngine.SAMPLE_RATE,
                            speedScale,
                            effectiveVolume,
                            deviceID,
                            token
                        ).ConfigureAwait(false);
                        return;
                    }

                    pluginLog.Debug("[SpeechService] 检测到非中文或无法由本地模型覆盖的文本, 自动回退至 EdgeTTS");
                }

                var edgeSettings = new EdgeTTSSettings(config.EdgeVoice, effectiveSpeed, effectivePitch);
                var filePath     = await EdgeEngine.GetAudioFileAsync(preprocessed.Text, edgeSettings, token).ConfigureAwait(false);
                await AudioPlaybackPlayer.PlayFileAsync(filePath, effectiveVolume, deviceID, token).ConfigureAwait(false);
            },
            cancellationToken
        );
    }

    public void Synthesize
    (
        string text,
        int?   speed  = null,
        int?   pitch  = null,
        int?   volume = null
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _ = RunDetachedAsync(() => SynthesizeAsync(text, speed, pitch, volume, CancellationToken.None));
    }

    public async Task SynthesizeAsync
    (
        string            text,
        int?              speed,
        int?              pitch,
        int?              volume,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        _ = volume;

        var effectiveSpeed = Math.Clamp(speed ?? config.Speed, 1, 200);
        var effectivePitch = Math.Clamp(pitch ?? config.Pitch, 1, 200);
        var preprocessed   = Preprocess(text);

        if (config.EngineType == SynthesisEngineType.Lvdou)
        {
            var analysis = LvdouEngine.AnalyzeText(preprocessed.Text, preprocessed.PinyinLexicon);

            if (!ShouldFallbackToEdge(analysis))
            {
                await LvdouEngine.PreSynthesizeAsync
                (
                    preprocessed.Text,
                    config.LvdouVoice,
                    effectiveSpeed,
                    effectivePitch,
                    preprocessed.PinyinLexicon,
                    cancellationToken
                ).ConfigureAwait(false);
                return;
            }
        }

        var edgeSettings = new EdgeTTSSettings(config.EdgeVoice, effectiveSpeed, effectivePitch);
        await EdgeEngine.GetAudioFileAsync(preprocessed.Text, edgeSettings, cancellationToken).ConfigureAwait(false);
    }

    public void Stop() =>
        coordinator.Stop();

    public int ClearEdgeCache() =>
        EdgeEngine.ClearCache();

    public void ClearLvdouCache() =>
        LvdouEngine.ClearCache();

    public void Dispose()
    {
        coordinator.Dispose();
        EdgeEngine.Dispose();
        LvdouEngine.Dispose();
    }

    public static bool TryCreateProxy
    (
        string         address,
        out IWebProxy? proxy
    )
    {
        proxy = null;

        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri))
            return false;

        if (!uri.Scheme.Equals("http",    StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("https",   StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks4",  StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks4a", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("socks5",  StringComparison.OrdinalIgnoreCase))
            return false;

        if (string.IsNullOrWhiteSpace(uri.Host))
            return false;

        proxy = new WebProxy(uri);
        return true;
    }

    private PreprocessedText Preprocess
    (
        string text
    ) =>
        TextPreprocessor.Process(text, config.EnableBuiltInFF14Lexicon, config.CustomRules);

    private bool ShouldFallbackToEdge
    (
        LvdouFrontendResult analysis
    )
    {
        if (!config.LvdouFallbackToEdgeTTS)
            return false;

        if (!analysis.HasSynthesizableContent || analysis.HasNonChineseScript)
            return true;

        return analysis is { HasHanzi: false, HasUnmappedASCIIWord: true };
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
            pluginLog.Debug("[SpeechService] 语音任务取消了");
        }
        catch (Exception ex)
        {
            pluginLog.Error(ex, "[SpeechService] 语音任务异常");
        }
    }
}
