using System.Collections.Frozen;
using System.Text.Json;
using Dalamud.Plugin.Services;
using Lumina.Data;

namespace EdgeTTS.Dalamud;

internal static class Lang
{
    private static string                           Directory = string.Empty;
    private static IPluginLog?                      Log;
    private static FrozenDictionary<string, string> Entries = FrozenDictionary<string, string>.Empty;

    public static IReadOnlyDictionary<Language, string> AvailableLanguages => SupportedLanguages;

    public static void Initialize
    (
        string     langDirectory,
        IPluginLog pluginLog
    )
    {
        Directory = langDirectory;
        Log       = pluginLog;
    }

    public static void LoadLanguage
    (
        Language language
    )
    {
        var normalized = NormalizeLanguage(language);

        if (TryLoadEntries(normalized, out var loaded))
        {
            Entries = loaded;
            return;
        }

        if (normalized != Language.ChineseSimplified && TryLoadEntries(Language.ChineseSimplified, out loaded))
            Entries = loaded;
    }

    public static string Get
    (
        string key
    ) =>
        Entries.GetValueOrDefault(key, key);

    public static string Get
    (
        string                              key,
        IReadOnlyDictionary<string, object> args
    )
    {
        var result = Get(key);

        foreach (var (argKey, argValue) in args)
            result = result.Replace($"{{{argKey}}}", argValue?.ToString() ?? string.Empty, StringComparison.Ordinal);

        return result;
    }

    private static Language NormalizeLanguage
    (
        Language language
    )
    {
        if (language == Language.ChineseTraditional)
            language = Language.TraditionalChinese;

        return SupportedLanguages.ContainsKey(language) ?
                   language :
                   Language.ChineseSimplified;
    }

    private static bool TryLoadEntries
    (
        Language                             language,
        out FrozenDictionary<string, string> loaded
    )
    {
        loaded = FrozenDictionary<string, string>.Empty;

        var path = Path.Combine(Directory, $"{language}.json");

        if (!File.Exists(path))
            return false;

        try
        {
            var json       = File.ReadAllText(path);
            var dictionary = JsonSerializer.Deserialize<Dictionary<string, string>>(json);

            if (dictionary == null)
                return false;

            loaded = dictionary.ToFrozenDictionary(StringComparer.Ordinal);
            return true;
        }
        catch (Exception ex)
        {
            Log?.Error(ex, "加载语言文件失败: {Path}", path);
            return false;
        }
    }

    #region 常量

    private static readonly FrozenDictionary<Language, string> SupportedLanguages = new Dictionary<Language, string>
    {
        [Language.ChineseSimplified]  = "简体中文",
        [Language.TraditionalChinese] = "繁體中文",
        [Language.Japanese]           = "日本語",
        [Language.Korean]             = "한국어",
        [Language.English]            = "English",
        [Language.French]             = "Français",
        [Language.German]             = "Deutsch"
    }.ToFrozenDictionary();

    #endregion
}
