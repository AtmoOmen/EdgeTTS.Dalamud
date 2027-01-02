using EdgeTTS.Models;
using Lumina.Data;
using LvdouTTS;

namespace EdgeTTS.Dalamud;

public sealed class PluginConfig
{
    public int Version { get; set; } = 2;

    public SynthesisEngineType EngineType { get; set; } = SynthesisEngineType.EdgeTTS;

    public string LvdouVoice { get; set; } = LvdouVoicePreset.DEFAULT_ID;

    public EdgeTTSSettings Settings { get; set; } = new();

    public int SynthesisTimeoutSeconds { get; set; } = 10;

    public bool UseProxy { get; set; }

    public string ProxyAddress { get; set; } = string.Empty;

    public Language Language { get; set; } = Language.ChineseSimplified;
}
