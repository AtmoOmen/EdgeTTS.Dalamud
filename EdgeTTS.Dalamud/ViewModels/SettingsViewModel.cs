using EdgeTTS.Models;
using Lumina.Data;
using OmenTools.OmenService;

namespace EdgeTTS.Dalamud.ViewModels;

/// <summary>
///     设置面板的状态与逻辑, 管理音素替换表和音频设备选择
/// </summary>
internal sealed class SettingsViewModel
(
    EdgeTTSEngine   engine,
    EdgeTTSSettings settings,
    Action          save
)
{
    // ── 音素替换 ──

    /// <summary>
    ///     新增替换的键, 由 UI 双向绑定
    /// </summary>
    public string ReplacementKey { get; set; } = string.Empty;

    /// <summary>
    ///     新增替换的值, 由 UI 双向绑定
    /// </summary>
    public string ReplacementValue { get; set; } = string.Empty;

    /// <summary>
    ///     当前所有音素替换条目
    /// </summary>
    public Dictionary<string, string> Replacements => settings.PhonemeReplacements;

    /// <summary>
    ///     添加替换, key 为空时静默忽略
    /// </summary>
    public void AddReplacement()
    {
        if (string.IsNullOrWhiteSpace(ReplacementKey))
            return;

        settings.PhonemeReplacements[ReplacementKey] = ReplacementValue;
        ReplacementKey                               = string.Empty;
        ReplacementValue                             = string.Empty;
        save();
    }

    /// <summary>
    ///     删除替换条目
    /// </summary>
    public void RemoveReplacement
    (
        string key
    )
    {
        settings.PhonemeReplacements.Remove(key);
        save();
    }

    // ── 音频设备 ──

    /// <summary>
    ///     所有可用音频设备
    /// </summary>
    public Dictionary<int, AudioDevice> Devices => engine.AudioDevices;

    /// <summary>
    ///     当前选中的设备 ID
    /// </summary>
    public int SelectedDeviceID => settings.DeviceID;

    public void SelectDevice
    (
        int deviceID
    )
    {
        if (settings.DeviceID == deviceID)
            return;

        settings.DeviceID = deviceID;
        save();
    }

    public string GetDeviceDisplayName
    (
        int deviceID
    ) =>
        engine.AudioDevices.TryGetValue(deviceID, out var device) ?
            $"{deviceID + 1}. {device.Name}" :
            Lang.Get("Window.DefaultDevice");

    public void RefreshDevices() =>
        engine.ReloadAudioDevicesData();

    public int SynthesisTimeoutSeconds
    {
        get => Plugin.Config.SynthesisTimeoutSeconds;
        set
        {
            Plugin.Config.SynthesisTimeoutSeconds = value;
            Plugin.ApplyEngineOptions();
        }
    }

    public bool UseProxy
    {
        get => Plugin.Config.UseProxy;
        set
        {
            Plugin.Config.UseProxy = value;
            Plugin.ApplyEngineOptions();
            save();
        }
    }

    public string ProxyAddress
    {
        get => Plugin.Config.ProxyAddress;
        set
        {
            Plugin.Config.ProxyAddress = value;
            Plugin.ApplyEngineOptions();
        }
    }

    public bool IsProxyAddressValid =>
        !UseProxy || string.IsNullOrWhiteSpace(ProxyAddress) || Plugin.TryCreateProxy(ProxyAddress, out _);

    public void Save() =>
        save();

    public void SelectLanguage
    (
        Language lang
    )
    {
        if (Plugin.Config.Language == lang)
            return;

        Plugin.Config.Language = lang;
        LocalizationManager.Instance().LoadLanguage(lang);
        save();
    }
}
