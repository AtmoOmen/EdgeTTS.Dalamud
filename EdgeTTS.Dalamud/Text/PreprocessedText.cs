namespace EdgeTTS.Dalamud.Text;

internal sealed record PreprocessedText
(
    string                              Text,
    IReadOnlyDictionary<string, string> PinyinLexicon,
    bool                                TextChanged
);
