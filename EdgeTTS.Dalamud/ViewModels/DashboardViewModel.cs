using EdgeTTS.Dalamud.Audio;
using EdgeTTS.Dalamud.Speech;
using EdgeTTS.Models;
using LvdouTTS;

namespace EdgeTTS.Dalamud.ViewModels;

internal sealed class DashboardViewModel
{
    private readonly SpeechService speech;
    private readonly PluginConfig  config;
    private readonly Action        save;

    private int            speed;
    private int            pitch;
    private int            volume;
    private string         testText = DEFAULT_TEST_TEXT;
    private SpeechPreview? cachedPreview;
    private bool           previewDirty = true;

    public DashboardViewModel
    (
        SpeechService speech,
        PluginConfig  config,
        Action        save
    )
    {
        this.speech = speech;
        this.config = config;
        this.save   = save;
        SyncFromConfig();
    }

    public string TestText
    {
        get => testText;
        set
        {
            if (string.Equals(testText, value, StringComparison.Ordinal))
                return;

            testText     = value;
            previewDirty = true;
        }
    }

    public VoiceInfo? SelectedVoice =>
        speech.EdgeEngine.GetVoice(config.EdgeVoice);

    public bool IsLvdouEngine =>
        config.EngineType == SynthesisEngineType.Lvdou;

    public LvdouVoicePreset SelectedLvdouPreset =>
        LvdouVoicePreset.GetOrDefault(config.LvdouVoice);

    public SynthesisEngineType EngineType
    {
        get => config.EngineType;
        set
        {
            if (config.EngineType == value)
                return;

            config.EngineType = value;
            previewDirty      = true;
            speech.Stop();
            save();

            if (value == SynthesisEngineType.Lvdou)
                speech.WarmUpLvdouInBackground();
        }
    }

    public PlaybackMode PlaybackMode
    {
        get => config.PlaybackMode;
        set
        {
            if (config.PlaybackMode == value)
                return;

            config.PlaybackMode = value;
            save();
        }
    }

    public ref int SpeedRef  => ref speed;
    public ref int PitchRef  => ref pitch;
    public ref int VolumeRef => ref volume;

    public void SyncFromConfig()
    {
        speed  = config.Speed;
        pitch  = config.Pitch;
        volume = config.Volume;
    }

    public void InvalidatePreview() =>
        previewDirty = true;

    public SpeechPreview GetPreview()
    {
        if (cachedPreview == null || previewDirty)
        {
            cachedPreview = speech.Preview(testText);
            previewDirty  = false;
        }

        return cachedPreview;
    }

    public void SpeakTest()
    {
        if (!string.IsNullOrWhiteSpace(testText))
            speech.Speak(testText);
    }

    public void Stop() =>
        speech.Stop();

    public void ApplyValues()
    {
        config.Speed  = speed;
        config.Pitch  = pitch;
        config.Volume = volume;
    }

    public void Save() =>
        save();

    public void Reset
    (
        ref int field,
        int     defaultValue = 100
    )
    {
        field = defaultValue;
        ApplyValues();
        Save();
    }

    #region 常量

    private const string DEFAULT_TEST_TEXT = "异国的诗人提出疑问。如果欧米茄作为兵器不断地获得力量并且一直战斗下去的话，它真的能够找到渴求的答案吗？";

    #endregion
}
