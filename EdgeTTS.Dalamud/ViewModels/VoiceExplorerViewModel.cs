using EdgeTTS.Models;
using LvdouTTS;

namespace EdgeTTS.Dalamud.ViewModels;

/// <summary>
///     音色浏览器的状态与逻辑, 负责搜索过滤、语音选择及副作用清理
/// </summary>
internal sealed class VoiceExplorerViewModel
(
    EdgeTTSEngine   engine,
    EdgeTTSSettings settings,
    Action          save
)
{
    private Task<int>? refreshTask;

    private List<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)>? cachedTree;
    private string                                                                    cachedQuery = string.Empty;
    private object?                                                                   cachedVoicesSource;

    /// <summary>
    ///     搜索查询文本, 由 UI 双向绑定
    /// </summary>
    public string SearchQuery { get; set; } = string.Empty;

    /// <summary>
    ///     最近一次刷新音色列表的结果说明
    /// </summary>
    public string? RefreshStatus { get; private set; }

    /// <summary>
    ///     是否正在从服务器刷新音色列表
    /// </summary>
    public bool IsRefreshing => refreshTask is { IsCompleted: false };

    public VoiceInfo? SelectedVoice =>
        engine.GetVoice(settings.Voice);

    public static bool IsLvdouEngine =>
        Plugin.Config.EngineType == SynthesisEngineType.Lvdou;

    public static IReadOnlyList<LvdouVoicePreset> LvdouPresets =>
        LvdouVoicePreset.Presets;

    public static bool IsLvdouSelected
    (
        string id
    ) =>
        string.Equals(Plugin.Config.LvdouVoice, id, StringComparison.OrdinalIgnoreCase);

    public void SelectLvdouVoice
    (
        LvdouVoicePreset preset
    )
    {
        Plugin.Config.LvdouVoice = preset.Id;
        save();
    }

    /// <summary>
    ///     按搜索词过滤后的分组树: 地区 → (性别, 语音列表)
    /// </summary>
    public IReadOnlyList<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)> GetFilteredTree()
    {
        var query = SearchQuery.Trim();

        if (cachedTree != null && cachedVoicesSource == engine.Voices && string.Equals(cachedQuery, query, StringComparison.Ordinal))
            return cachedTree;

        var noQuery = string.IsNullOrWhiteSpace(query);
        var tree    = new List<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)>();

        foreach (var (locale, genders) in engine.Voices)
        {
            var localeMatches   = !noQuery && locale.Contains(query, StringComparison.OrdinalIgnoreCase);
            var filteredGenders = new List<(string Gender, VoiceInfo[] Voices)>();

            foreach (var (gender, voices) in genders)
            {
                VoiceInfo[] matching;

                if (noQuery || localeMatches)
                    matching = voices;
                else
                {
                    matching =
                    [
                        .. voices.Where
                        (v => VoiceDisplayName.Get(v).Contains(query, StringComparison.OrdinalIgnoreCase) ||
                              v.ShortName.Contains(query, StringComparison.OrdinalIgnoreCase)             ||
                              v.Gender.Contains(query, StringComparison.OrdinalIgnoreCase)
                        )
                    ];

                    if (matching.Length == 0)
                        continue;
                }

                filteredGenders.Add((gender, matching));
            }

            if (filteredGenders.Count == 0)
                continue;

            tree.Add((locale, filteredGenders));
        }

        cachedTree         = tree;
        cachedQuery        = query;
        cachedVoicesSource = engine.Voices;
        return tree;
    }

    /// <summary>
    ///     发起一次音色列表刷新, 刷新进行中时忽略重复请求
    /// </summary>
    public void RefreshVoices()
    {
        if (IsRefreshing)
            return;

        RefreshStatus = null;
        refreshTask   = engine.RefreshVoicesAsync(CancellationToken.None);
    }

    /// <summary>
    ///     由 UI 每帧调用, 在刷新任务结束时更新状态并作废语音缓存
    /// </summary>
    public void PollRefresh()
    {
        if (refreshTask is not { IsCompleted: true })
            return;

        var finished = refreshTask;
        refreshTask = null;

        RefreshStatus = finished.IsCompletedSuccessfully ?
                            Lang.Get("Window.RefreshVoicesDone", new Dictionary<string, object> { ["count"] = finished.Result }) :
                            Lang.Get
                            (
                                "Window.RefreshVoicesFailed",
                                new Dictionary<string, object> { ["message"] = finished.Exception?.GetBaseException().Message ?? string.Empty }
                            );
    }

    /// <summary>
    ///     选中指定音色, 处理兼容性清理并持久化
    /// </summary>
    public void SelectVoice
    (
        VoiceInfo voice
    )
    {
        settings.Voice = voice.ShortName;
        save();
    }

    /// <summary>
    ///     指定短名称的语音是否为当前选中项
    /// </summary>
    public bool IsSelected
    (
        string shortName
    ) =>
        string.Equals(settings.Voice, shortName, StringComparison.OrdinalIgnoreCase);
}
