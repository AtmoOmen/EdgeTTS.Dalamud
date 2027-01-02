using EdgeTTS.Dalamud.Audio;
using EdgeTTS.Dalamud.Speech;
using EdgeTTS.Dalamud.Text;
using Lumina.Data;
using LvdouTTS;

namespace EdgeTTS.Dalamud.ViewModels;

internal sealed class SettingsViewModel
(
    SpeechService speech,
    PluginConfig  config,
    Action        save,
    Action        invalidatePreview
)
{
    public string ReplacementKey { get; set; } = string.Empty;

    public string ReplacementValue { get; set; } = string.Empty;

    public ReplacementRuleKind ReplacementKind { get; set; } = ReplacementRuleKind.Text;

    public string? CacheStatus { get; private set; }

    public IList<PronunciationRule> CustomRules => config.CustomRules;

    public bool IsLvdouEngine =>
        config.EngineType == SynthesisEngineType.Lvdou;

    public bool EnableBuiltInFF14Lexicon
    {
        get => config.EnableBuiltInFF14Lexicon;
        set
        {
            if (config.EnableBuiltInFF14Lexicon == value)
                return;

            config.EnableBuiltInFF14Lexicon = value;
            invalidatePreview();
            save();
        }
    }

    public bool LvdouFallbackToEdgeTTS
    {
        get => config.LvdouFallbackToEdgeTTS;
        set
        {
            if (config.LvdouFallbackToEdgeTTS == value)
                return;

            config.LvdouFallbackToEdgeTTS = value;
            invalidatePreview();
            save();
        }
    }

    public bool CanAddReplacement
    {
        get
        {
            if (string.IsNullOrWhiteSpace(ReplacementKey))
                return false;

            return ReplacementKind != ReplacementRuleKind.Pinyin || IsPinyinSequenceValid(ReplacementValue);
        }
    }

    public bool IsPinyinInputInvalid =>
        ReplacementKind == ReplacementRuleKind.Pinyin &&
        !string.IsNullOrWhiteSpace(ReplacementValue)  &&
        !IsPinyinSequenceValid(ReplacementValue);

    public void AddReplacement()
    {
        if (!CanAddReplacement)
            return;

        var key   = ReplacementKey.Trim();
        var value = ReplacementValue.Trim();

        config.CustomRules.Add
        (
            new PronunciationRule
            {
                Pattern     = key,
                Replacement = value,
                Kind        = ReplacementKind,
                Enabled     = true
            }
        );

        ReplacementKey   = string.Empty;
        ReplacementValue = string.Empty;
        invalidatePreview();
        save();
    }

    public void RemoveReplacementAt
    (
        int index
    )
    {
        if ((uint)index >= (uint)config.CustomRules.Count)
            return;

        config.CustomRules.RemoveAt(index);
        invalidatePreview();
        save();
    }

    public void NotifyRuleChanged()
    {
        invalidatePreview();
        save();
    }

    public static bool IsPinyinSequenceValid
    (
        string value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var parts = value.Split([' ', '\t', ',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (parts.Length == 0)
            return false;

        foreach (var part in parts)
        {
            var trimmed = part.Trim().ToLowerInvariant().Replace("ü", "v").Replace("u:", "v");

            if (trimmed[^1] is >= '1' and <= '5')
                trimmed = trimmed[..^1];

            if (!LvdouSynthesizer.IsValidSyllable(trimmed))
                return false;
        }

        return true;
    }

    public IReadOnlyList<AudioOutputDevice> Devices => speech.Devices.Devices;

    public string SelectedDeviceID => config.AudioDeviceID;

    public void SelectDevice
    (
        string deviceID
    )
    {
        if (string.Equals(config.AudioDeviceID, deviceID, StringComparison.OrdinalIgnoreCase))
            return;

        config.AudioDeviceID = deviceID;
        save();
    }

    public string GetDeviceDisplayName
    (
        string deviceID
    ) =>
        speech.Devices.GetDisplayName(deviceID, Lang.Get("Window.DefaultDevice"));

    public void RefreshDevices() =>
        speech.Devices.Refresh();

    public int SynthesisTimeoutSeconds
    {
        get => config.SynthesisTimeoutSeconds;
        set
        {
            config.SynthesisTimeoutSeconds = value;
            speech.ApplyEdgeOptions();
        }
    }

    public int MaxCacheSizeMB
    {
        get => config.MaxCacheSizeMB;
        set
        {
            config.MaxCacheSizeMB = value;
            speech.ApplyEdgeOptions();
        }
    }

    public void ClearEdgeCache()
    {
        var deleted = speech.ClearEdgeCache();
        CacheStatus = Lang.Get("Window.CacheCleared", new Dictionary<string, object> { ["count"] = deleted });
    }

    public void ClearLvdouCache()
    {
        speech.ClearLvdouCache();
        CacheStatus = Lang.Get("Window.LvdouCacheCleared");
    }

    public bool UseProxy
    {
        get => config.UseProxy;
        set
        {
            config.UseProxy = value;
            speech.ApplyEdgeOptions();
            save();
        }
    }

    public string ProxyAddress
    {
        get => config.ProxyAddress;
        set
        {
            config.ProxyAddress = value;
            speech.ApplyEdgeOptions();
        }
    }

    public bool IsProxyAddressValid =>
        !UseProxy || string.IsNullOrWhiteSpace(ProxyAddress) || SpeechService.TryCreateProxy(ProxyAddress, out _);

    public Language SelectedLanguage => config.Language;

    public void Save() =>
        save();

    public void SelectLanguage
    (
        Language lang
    )
    {
        if (config.Language == lang)
            return;

        config.Language = lang;
        Lang.LoadLanguage(lang);
        save();
    }
}
