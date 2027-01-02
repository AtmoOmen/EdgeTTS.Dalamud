using EdgeTTS.Dalamud.Audio;
using EdgeTTS.Dalamud.Text;
using Lumina.Data;
using LvdouTTS;

namespace EdgeTTS.Dalamud;

public sealed class PluginConfig
{
    public int Version { get; set; } = 2;

    // 通用播放与文本设置
    public SynthesisEngineType EngineType { get; set; } = SynthesisEngineType.EdgeTTS;

    public PlaybackMode PlaybackMode { get; set; } = PlaybackMode.Interrupt;

    public int Speed { get; set; } = 100;

    public int Pitch { get; set; } = 100;

    public int Volume { get; set; } = 100;

    public string AudioDeviceID { get; set; } = string.Empty;

    public bool EnableBuiltInFF14Lexicon { get; set; } = true;

    public List<PronunciationRule> CustomRules { get; set; } = [];

    public Language Language { get; set; } = Language.ChineseSimplified;

    // EdgeTTS 专属设置
    public string EdgeVoice { get; set; } = "zh-CN-YunyangNeural";

    public int SynthesisTimeoutSeconds { get; set; } = 10;

    public int MaxCacheSizeMB { get; set; } = 128;

    public bool UseProxy { get; set; }

    public string ProxyAddress { get; set; } = string.Empty;

    // 绿豆专属设置
    public string LvdouVoice { get; set; } = LvdouVoicePreset.DEFAULT_ID;

    public bool LvdouFallbackToEdgeTTS { get; set; } = true;
}
