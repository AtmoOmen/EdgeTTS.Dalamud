namespace LvdouTTS;

public sealed class LvdouFrontendResult
{
    public IReadOnlyList<string> Sentences { get; init; } = [];

    public bool HasHanzi { get; init; }

    public bool HasNonChineseScript { get; init; }

    public bool HasUnmappedASCIIWord { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public bool HasSynthesizableContent => Sentences.Count > 0;
}
