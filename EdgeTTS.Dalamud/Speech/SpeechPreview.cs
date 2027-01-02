namespace EdgeTTS.Dalamud.Speech;

internal sealed record SpeechPreview
(
    SynthesisEngineType   EffectiveEngine,
    bool                  UsedFallback,
    string                PreprocessedText,
    IReadOnlyList<string> PinyinSentences,
    IReadOnlyList<string> Warnings
);
