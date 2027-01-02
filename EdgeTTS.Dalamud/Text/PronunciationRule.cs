namespace EdgeTTS.Dalamud.Text;

public sealed class PronunciationRule
{
    public string Pattern { get; set; } = string.Empty;

    public string Replacement { get; set; } = string.Empty;

    public ReplacementRuleKind Kind { get; set; } = ReplacementRuleKind.Text;

    public bool Enabled { get; set; } = true;
}
