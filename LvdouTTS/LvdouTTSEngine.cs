using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace LvdouTTS;

public sealed class LvdouTTSEngine : IDisposable
{
    private readonly Action<string>?                      logHandler;
    private readonly Lazy<LvdouSynthesizer>               synthesizer;
    private readonly Lock                                 cacheLock = new();
    private readonly Dictionary<CacheKey, CacheEntryNode> cacheMap  = new();
    private readonly LinkedList<CacheKey>                 cacheLRU  = new();

    private long cachedBytes;
    private int  isDisposed;

    public LvdouTTSEngine
    (
        Action<string>? logHandler = null
    )
    {
        this.logHandler = logHandler;
        synthesizer     = new(() => new(LvdouModel.LoadFromEmbeddedResource()), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool IsDisposed => Volatile.Read(ref isDisposed) != 0;

    public long MaxCacheBytes { get; set; } = DEFAULT_MAX_CACHE_BYTES;

    public void WarmUp()
    {
        if (IsDisposed)
            return;

        var sw = Stopwatch.StartNew();
        _ = synthesizer.Value;
        LvdouTextFrontend.WarmUp();
        sw.Stop();
        Log($"模型与混合 G2P 预热完成, 耗时: {sw.ElapsedMilliseconds}ms");
    }

    public LvdouFrontendResult AnalyzeText
    (
        string                               text,
        IReadOnlyDictionary<string, string>? pinyinLexicon = null
    )
    {
        ThrowIfDisposed();
        return LvdouTextFrontend.Analyze(text, pinyinLexicon);
    }

    public async IAsyncEnumerable<float[]> SynthesizeSentencesAsync
    (
        string                                     text,
        string?                                    presetID          = null,
        int                                        speed             = 100,
        int                                        pitch             = 100,
        IReadOnlyDictionary<string, string>?       pinyinLexicon     = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default
    )
    {
        ThrowIfDisposed();

        if (string.IsNullOrWhiteSpace(text))
            yield break;

        var preset   = LvdouVoicePreset.GetOrDefault(presetID);
        var synth    = await Task.Run(() => synthesizer.Value,                              cancellationToken).ConfigureAwait(false);
        var analysis = await Task.Run(() => LvdouTextFrontend.Analyze(text, pinyinLexicon), cancellationToken).ConfigureAwait(false);

        foreach (var warning in analysis.Warnings)
            Log($"前端提示: {warning}");

        if (analysis.Sentences.Count == 0)
            yield break;

        foreach (var pinyin in analysis.Sentences)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = new CacheKey(pinyin, preset.ID, speed, pitch);

            if (TryGetCached(key, out var cached))
            {
                yield return cached;
                continue;
            }

            var sw = Stopwatch.StartNew();
            var pcm = await Task.Run
                                (
                                    () => synth.SynthesizeSentence(pinyin, preset, speed, pitch, logHandler: Log, cancellationToken: cancellationToken),
                                    cancellationToken
                                )
                                .ConfigureAwait(false);
            sw.Stop();

            if (pcm is not { Length: > 0 })
                continue;

            SetCached(key, pcm);
            Log($"本地句合成完成 ({sw.ElapsedMilliseconds}ms): {pinyin}");
            yield return pcm;
        }
    }

    public async Task PreSynthesizeAsync
    (
        string                               text,
        string?                              presetID          = null,
        int                                  speed             = 100,
        int                                  pitch             = 100,
        IReadOnlyDictionary<string, string>? pinyinLexicon     = null,
        CancellationToken                    cancellationToken = default
    )
    {
        ThrowIfDisposed();

        await foreach (var _ in SynthesizeSentencesAsync(text, presetID, speed, pitch, pinyinLexicon, cancellationToken).ConfigureAwait(false))
        {
            // populate LRU cache
        }
    }

    public void ClearCache()
    {
        lock (cacheLock)
        {
            cacheMap.Clear();
            cacheLRU.Clear();
            cachedBytes = 0;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref isDisposed, 1) != 0)
            return;

        ClearCache();
    }

    private bool TryGetCached
    (
        CacheKey    key,
        out float[] pcm
    )
    {
        lock (cacheLock)
        {
            if (cacheMap.TryGetValue(key, out var entry))
            {
                cacheLRU.Remove(entry.Node);
                cacheLRU.AddFirst(entry.Node);
                pcm = entry.PCM;
                return true;
            }
        }

        pcm = [];
        return false;
    }

    private void SetCached
    (
        CacheKey key,
        float[]  pcm
    )
    {
        var maxBytes  = MaxCacheBytes;
        var itemBytes = (long)pcm.Length * sizeof(float);

        if (maxBytes <= 0 || itemBytes > maxBytes)
            return;

        lock (cacheLock)
        {
            if (cacheMap.TryGetValue(key, out var existing))
            {
                cachedBytes -= (long)existing.PCM.Length * sizeof(float);
                cacheLRU.Remove(existing.Node);
                cacheMap.Remove(key);
            }

            var node = cacheLRU.AddFirst(key);
            cacheMap[key] =  new CacheEntryNode(node, pcm);
            cachedBytes   += itemBytes;

            while (cachedBytes > maxBytes && cacheLRU.Last is { } oldest)
            {
                cacheLRU.RemoveLast();

                if (cacheMap.Remove(oldest.Value, out var removed))
                    cachedBytes -= (long)removed.PCM.Length * sizeof(float);
            }
        }
    }

    private void Log
    (
        string message
    ) =>
        logHandler?.Invoke($"[LvdouTTS] {message}");

    private void ThrowIfDisposed() =>
        ObjectDisposedException.ThrowIf(IsDisposed, typeof(LvdouTTSEngine));

    private readonly record struct CacheKey
    (
        string Pinyin,
        string PresetID,
        int    Speed,
        int    Pitch
    );

    private readonly record struct CacheEntryNode
    (
        LinkedListNode<CacheKey> Node,
        float[]                  PCM
    );

    #region 常量

    public const int SAMPLE_RATE = LvdouModel.SAMPLE_RATE;

    private const long DEFAULT_MAX_CACHE_BYTES = 32L * 1024 * 1024;

    #endregion
}
