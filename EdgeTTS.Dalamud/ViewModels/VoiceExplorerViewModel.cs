using EdgeTTS.Dalamud.Speech;
using EdgeTTS.Models;
using LvdouTTS;

namespace EdgeTTS.Dalamud.ViewModels;

internal sealed class VoiceExplorerViewModel
(
    SpeechService speech,
    PluginConfig  config,
    Action        save
)
{
    private Task<int>? refreshTask;

    private List<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)>? cachedTree;
    private string                                                                    cachedQuery = string.Empty;
    private object?                                                                   cachedVoicesSource;

    public string SearchQuery { get; set; } = string.Empty;

    public string? RefreshStatus { get; private set; }

    public bool IsRefreshing => refreshTask is { IsCompleted: false };

    public VoiceInfo? SelectedVoice =>
        speech.EdgeEngine.GetVoice(config.EdgeVoice);

    public bool IsLvdouEngine =>
        config.EngineType == SynthesisEngineType.Lvdou;

    public static IReadOnlyList<LvdouVoicePreset> LvdouPresets =>
        LvdouVoicePreset.Presets;

    public bool IsLvdouSelected
    (
        string id
    ) =>
        string.Equals(config.LvdouVoice, id, StringComparison.OrdinalIgnoreCase);

    public void SelectLvdouVoice
    (
        LvdouVoicePreset preset
    )
    {
        config.LvdouVoice = preset.ID;
        save();
    }

    public IReadOnlyList<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)> GetFilteredTree()
    {
        var query = SearchQuery.Trim();

        if (cachedTree != null && cachedVoicesSource == speech.EdgeEngine.Voices && string.Equals(cachedQuery, query, StringComparison.Ordinal))
            return cachedTree;

        var noQuery = string.IsNullOrWhiteSpace(query);
        var tree    = new List<(string Locale, List<(string Gender, VoiceInfo[] Voices)> Genders)>();

        foreach (var (locale, genders) in speech.EdgeEngine.Voices)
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
        cachedVoicesSource = speech.EdgeEngine.Voices;
        return tree;
    }

    public void RefreshVoices()
    {
        if (IsRefreshing)
            return;

        RefreshStatus = null;
        refreshTask   = speech.EdgeEngine.RefreshVoicesAsync(CancellationToken.None);
    }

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

    public void SelectVoice
    (
        VoiceInfo voice
    )
    {
        config.EdgeVoice = voice.ShortName;
        save();
    }

    public bool IsSelected
    (
        string shortName
    ) =>
        string.Equals(config.EdgeVoice, shortName, StringComparison.OrdinalIgnoreCase);
}
