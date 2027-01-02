namespace LvdouTTS;

public sealed class LvdouVoicePreset
{
    public string Id { get; init; } = DEFAULT_ID;

    public float PitchSemitones { get; init; }

    public float PitchRange { get; init; } = 1f;

    public float TractScale { get; init; } = 1f;

    public float SpeedScale { get; init; } = 1f;

    public float CordGain { get; init; } = 1f;

    public float AirGain { get; init; } = 1f;

    public float ShakeSemitones { get; init; }

    public int CrowdCount { get; init; } = 1;

    public LvdouPlaceEffect PlaceEffect { get; init; } = LvdouPlaceEffect.None;

    public static LvdouVoicePreset GetOrDefault
    (
        string? id
    )
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            foreach (var preset in Presets)
            {
                if (string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
                    return preset;
            }
        }

        return Presets[0];
    }

    #region 常量

    public const string DEFAULT_ID = "lvdou";

    public static readonly IReadOnlyList<LvdouVoicePreset> Presets =
    [
        new()
        {
            Id = "lvdou"
        },
        new()
        {
            Id             = "uncle",
            PitchSemitones = -10f,
            TractScale     = 0.84f
        },
        new()
        {
            Id             = "child",
            PitchSemitones = 6.5f,
            TractScale     = 1.2f
        },
        new()
        {
            Id             = "elf",
            PitchSemitones = 12f,
            TractScale     = 1.38f,
            SpeedScale     = 1.2f
        },
        new()
        {
            Id         = "robot",
            PitchRange = 0f
        },
        new()
        {
            Id             = "drama",
            PitchSemitones = 1f,
            PitchRange     = 2f,
            SpeedScale     = 0.95f
        },
        new()
        {
            Id             = "cold",
            PitchSemitones = 2f,
            ShakeSemitones = 1.6f,
            AirGain        = 1.6f,
            SpeedScale     = 0.9f
        },
        new()
        {
            Id         = "crowd",
            CrowdCount = 12
        },
        new()
        {
            Id          = "phone",
            PlaceEffect = LvdouPlaceEffect.Phone
        }
    ];

    #endregion
}
