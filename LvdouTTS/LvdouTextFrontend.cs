using System.Collections.Frozen;
using System.Text;
using ToolGood.Words.Pinyin;

namespace LvdouTTS;

public static class LvdouTextFrontend
{
    public static void WarmUp() =>
        _ = WordsHelper.GetPinyinList("中", true);

    public static IReadOnlyList<string> ConvertToSentencePinyins
    (
        string text
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return [];

        var normalized = NormalizeFullWidth(text);
        var sentences  = SplitSentences(normalized);
        var results    = new List<string>(sentences.Count);

        foreach (var sentence in sentences)
        {
            var reading = ConvertSentence(sentence);

            if (reading.Length > 0)
                results.Add(reading);
        }

        return results;
    }

    internal static IEnumerable<string> GetAllMappedSyllables()
    {
        foreach (var syllables in WordMap.Values)
        {
            foreach (var syllable in syllables)
                yield return syllable.Pinyin;
        }

        foreach (var syllables in LetterMap)
        {
            foreach (var syllable in syllables)
                yield return syllable.Pinyin;
        }
    }

    private static string NormalizeFullWidth
    (
        string text
    )
    {
        var sb = new StringBuilder(text.Length);

        foreach (var c in text)
        {
            sb.Append
            (
                c switch
                {
                    >= '\uFF10' and <= '\uFF19' => (char)(c - '\uFF10' + '0'),
                    >= '\uFF21' and <= '\uFF3A' => (char)(c - '\uFF21' + 'A'),
                    >= '\uFF41' and <= '\uFF5A' => (char)(c - '\uFF41' + 'a'),
                    _                           => c
                }
            );
        }

        return sb.ToString();
    }

    private static List<string> SplitSentences
    (
        string text
    )
    {
        var list  = new List<string>();
        var start = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (c is not ('\n' or '。' or '！' or '？' or '!' or '?'))
                continue;

            while (i + 1 < text.Length && text[i + 1] is '。' or '！' or '？' or '!' or '?')
                i++;

            var segment = text[start..(i + 1)].Trim();

            if (segment.Length > 0)
                list.Add(segment);

            start = i + 1;
        }

        if (start < text.Length)
        {
            var tail = text[start..].Trim();

            if (tail.Length > 0)
                list.Add(tail);
        }

        return list;
    }

    private static string ConvertSentence
    (
        string sentence
    )
    {
        var syls      = new List<SyllableToken>(sentence.Length * 2);
        var lastIsTok = false;
        var i         = 0;

        while (i < sentence.Length)
        {
            var c = sentence[i];

            var sep = c switch
            {
                ' ' or '\t' or '\n' or '\r' or '\u3000'                     => -1,
                '、' or '，' or ',' or '。' or '.' or '；' or ';' or '：' or ':' => 1,
                '?' or '？'                                                  => 2,
                '!' or '！'                                                  => 3,
                _                                                           => 0
            };

            if (sep != 0)
            {
                if (sep > 0)
                {
                    if (syls.Count > 0 && (sep != 1 || syls[^1].Sep == 0))
                        syls[^1] = syls[^1] with { Sep = sep };

                    lastIsTok = false;
                }

                i++;
                continue;
            }

            if (c is '-' or '－' && !lastIsTok && i + 1 < sentence.Length && IsAsciiDigit(sentence[i + 1]))
            {
                syls.Add(new("fu", 4));
                i++;
                c = sentence[i];
            }

            if (IsAsciiDigit(c))
            {
                i         = ReadNumber(sentence, i, syls);
                lastIsTok = true;
                continue;
            }

            if (IsAsciiAlpha(c))
            {
                i         = ReadAsciiWord(sentence, i, syls);
                lastIsTok = true;
                continue;
            }

            if (IsHanzi(c))
            {
                var start = i;

                while (i < sentence.Length && IsHanzi(sentence[i]))
                    i++;

                ReadHanziSegment(sentence[start..i], syls);
                lastIsTok = true;
                continue;
            }

            i++;
        }

        if (syls.Count == 0)
            return string.Empty;

        ApplyToneSandhi(syls);

        var sb = new StringBuilder(syls.Count * 8);

        for (var k = 0; k < syls.Count; k++)
        {
            if (k > 0)
                sb.Append(' ');

            var token = syls[k];
            sb.Append(token.Pinyin);
            sb.Append((char)('0' + token.Tone));

            var suffix = token.Sep switch
            {
                1 => " _",
                2 => " ?",
                3 => " !",
                _ => string.Empty
            };

            if (suffix.Length > 0)
                sb.Append(suffix);
        }

        return sb.ToString();
    }

    private static int ReadNumber
    (
        string              s,
        int                 start,
        List<SyllableToken> outList
    )
    {
        var j   = start;
        var val = 0UL;

        while (j < s.Length && IsAsciiDigit(s[j]))
        {
            if (j - start < 12)
                val = (val * 10UL) + (ulong)(s[j] - '0');

            j++;
        }

        var hasDot = j + 1     < s.Length && s[j] == '.' && IsAsciiDigit(s[j + 1]);
        var isYear = j - start == 4       && !hasDot     && j < s.Length && s[j] == '年';

        if (isYear)
        {
            for (var k = start; k < j; k++)
                EmitDigit(s[k] - '0', outList);

            return j;
        }

        var pctPos = j;

        if (hasDot)
        {
            pctPos = j + 1;

            while (pctPos < s.Length && IsAsciiDigit(s[pctPos]))
                pctPos++;
        }

        var isPct = pctPos < s.Length && s[pctPos] == '%';

        if (isPct)
        {
            outList.Add(new("bai", 3));
            outList.Add(new("fen", 1));
            outList.Add(new("zhi", 1));
        }

        if (j - start <= 12)
            EmitIntMandarin(val, outList);
        else
        {
            for (var k = start; k < j; k++)
                EmitDigit(s[k] - '0', outList);
        }

        if (hasDot)
        {
            outList.Add(new("dian", 3));
            var k = j + 1;

            while (k < s.Length && IsAsciiDigit(s[k]))
            {
                EmitDigit(s[k] - '0', outList);
                k++;
            }

            j = k;
        }

        return isPct ?
                   pctPos + 1 :
                   j;
    }

    private static int ReadAsciiWord
    (
        string              s,
        int                 start,
        List<SyllableToken> outList
    )
    {
        var end = start;

        while (end < s.Length && IsAsciiAlpha(s[end]))
            end++;

        var word = s[start..end];

        if (WordMap.TryGetValue(word, out var mapped))
        {
            outList.AddRange(mapped);
            return end;
        }

        var limit = Math.Min(end, start + 8);

        for (var i = start; i < limit; i++)
        {
            var upper = char.ToUpperInvariant(s[i]);
            var idx   = upper - 'A';

            if ((uint)idx < (uint)LetterMap.Length)
                outList.AddRange(LetterMap[idx]);
        }

        return end;
    }

    private static void ReadHanziSegment
    (
        string              segment,
        List<SyllableToken> outList
    )
    {
        var pinyinList = WordsHelper.GetPinyinList(segment, true);

        foreach (var raw in pinyinList)
        {
            if (TryParseMarkedPinyin(raw, out var pinyin, out var tone))
                outList.Add(new(pinyin, tone));
        }
    }

    private static bool TryParseMarkedPinyin
    (
        string     raw,
        out string pinyin,
        out int    tone
    )
    {
        pinyin = string.Empty;
        tone   = 5;

        if (string.IsNullOrWhiteSpace(raw))
            return false;

        var sb = new StringBuilder(raw.Length);

        foreach (var ch in raw)
        {
            var lower = char.ToLowerInvariant(ch);

            if (ToneCharMap.TryGetValue(lower, out var mapped))
            {
                sb.Append(mapped.BaseChar);
                tone = mapped.Tone;
            }
            else
            {
                var chToAppend = lower switch
                {
                    'ü'               => 'v',
                    >= 'a' and <= 'z' => lower,
                    _                 => '\0'
                };

                if (chToAppend != '\0')
                    sb.Append(chToAppend);
            }
        }

        if (sb.Length == 0)
            return false;

        pinyin = sb.ToString();
        return true;
    }

    private static void ApplyToneSandhi
    (
        List<SyllableToken> syls
    )
    {
        for (var k = 0; k < syls.Count; k++)
        {
            var cur = syls[k];

            if (cur.Sep != 0 || k + 1 >= syls.Count)
                continue;

            var next = syls[k + 1];

            switch (cur)
            {
                case { Pinyin: "yi", Tone: 1 }:
                {
                    if (k > 0 && syls[k - 1].Pinyin == "di")
                        continue;

                    if (k + 2 < syls.Count && next.Pinyin == "er" && syls[k + 2].Pinyin == "san")
                        continue;

                    var newTone = k > 0 && syls[k - 1].Pinyin == next.Pinyin ?
                                      5 :
                                      next.Tone switch
                                      {
                                          4             => 2,
                                          >= 1 and <= 3 => 4,
                                          _             => cur.Tone
                                      };

                    if (newTone != cur.Tone)
                        syls[k] = cur with { Tone = newTone };

                    break;
                }
                case { Pinyin: "bu", Tone: 4 }:
                {
                    if (k > 0 && syls[k - 1].Pinyin == next.Pinyin)
                        syls[k] = cur with { Tone = 5 };
                    else if (next.Tone == 4)
                        syls[k] = cur with { Tone = 2 };

                    break;
                }
            }
        }

        for (var k = 0; k < syls.Count;)
        {
            var j = k;

            while (j < syls.Count && syls[j].Tone == 3)
            {
                var sep = syls[j].Sep;
                j++;

                if (sep != 0)
                    break;
            }

            if (j - k >= 2)
            {
                for (var m = k; m < j - 1; m++)
                    syls[m] = syls[m] with { Tone = 2 };
            }

            k = j == k ?
                    k + 1 :
                    j;
        }
    }

    private static void EmitDigit
    (
        int                 digit,
        List<SyllableToken> outList
    )
    {
        if ((uint)digit < (uint)DigitTokens.Length)
            outList.Add(DigitTokens[digit]);
    }

    private static void EmitIntMandarin
    (
        ulong               n,
        List<SyllableToken> outList
    )
    {
        if (n == 0)
        {
            EmitDigit(0, outList);
            return;
        }

        var numStart = outList.Count;

        if (n >= 100000000UL)
        {
            Emit4(n / 100000000UL, false);
            outList.Add(new("yi", 4));
            n %= 100000000UL;

            if (n is > 0 and < 10000000UL)
                EmitDigit(0, outList);
        }

        if (n >= 10000UL)
        {
            Emit4(n / 10000UL, false);
            outList.Add(new("wan", 4));
            n %= 10000UL;

            if (n is > 0 and < 1000UL)
                EmitDigit(0, outList);
        }

        if (n > 0)
        {
            if (n is >= 10 and <= 19 && outList.Count == numStart)
            {
                outList.Add(new("shi", 2));

                if (n > 10)
                    EmitDigit((int)(n - 10), outList);
            }
            else
                Emit4(n, false);
        }

        return;

        void Emit4
        (
            ulong v,
            bool  leadZero
        )
        {
            var segStart = outList.Count;
            var needZero = leadZero;

            ReadOnlySpan<ulong> units = [1000, 100, 10, 1];
            string[]            uPy   = ["qian", "bai", "shi", string.Empty];
            byte[]              uTone = [1, 3, 2, 0];

            for (var i = 0; i < 4; i++)
            {
                var q = v / units[i];
                v %= units[i];

                if (q > 0)
                {
                    if (needZero)
                    {
                        EmitDigit(0, outList);
                        needZero = false;
                    }

                    if (!(i == 2 && q == 1 && !leadZero && outList.Count == numStart))
                        EmitDigit((int)q, outList);

                    if (uTone[i] != 0)
                        outList.Add(new(uPy[i], uTone[i]));
                }
                else
                    needZero = outList.Count > segStart;
            }
        }
    }

    private static bool IsAsciiDigit
    (
        char c
    ) =>
        c is >= '0' and <= '9';

    private static bool IsAsciiAlpha
    (
        char c
    ) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsHanzi
    (
        char c
    ) =>
        c is >= '\u3400' and <= '\u9FD5';

    private readonly record struct SyllableToken
    (
        string Pinyin,
        int    Tone,
        int    Sep = 0
    );

    #region 常量

    private static readonly SyllableToken[] DigitTokens =
    [
        new("ling", 2), new("yi", 1), new("er", 4), new("san", 1), new("si", 4),
        new("wu", 3), new("liu", 4), new("qi", 1), new("ba", 1), new("jiu", 3)
    ];

    private static readonly SyllableToken[][] LetterMap =
    [
        [new("ei", 1)],
        [new("bi", 4)],
        [new("xi", 1)],
        [new("di", 4)],
        [new("yi", 4)],
        [new("ai", 4), new("fu", 5)],
        [new("ji", 4)],
        [new("ei", 1), new("chi", 5)],
        [new("ai", 4)],
        [new("zhei", 4)],
        [new("kei", 1)],
        [new("ai", 4), new("er", 5)],
        [new("ai", 4), new("mu", 5)],
        [new("en", 1)],
        [new("ou", 1)],
        [new("pi", 4)],
        [new("qiu", 1)],
        [new("a", 4), new("er", 5)],
        [new("ai", 4), new("si", 5)],
        [new("ti", 4)],
        [new("you", 1)],
        [new("wei", 4)],
        [new("da", 4), new("bu", 5)],
        [new("ai", 4), new("ke", 5)],
        [new("wai", 1)],
        [new("zei", 4)]
    ];

    private static readonly FrozenDictionary<char, (char BaseChar, int Tone)> ToneCharMap =
        new Dictionary<char, (char BaseChar, int Tone)>
        {
            ['ā'] = ('a', 1), ['á'] = ('a', 2), ['ǎ'] = ('a', 3), ['à'] = ('a', 4),
            ['ē'] = ('e', 1), ['é'] = ('e', 2), ['ě'] = ('e', 3), ['è'] = ('e', 4),
            ['ī'] = ('i', 1), ['í'] = ('i', 2), ['ǐ'] = ('i', 3), ['ì'] = ('i', 4),
            ['ō'] = ('o', 1), ['ó'] = ('o', 2), ['ǒ'] = ('o', 3), ['ò'] = ('o', 4),
            ['ū'] = ('u', 1), ['ú'] = ('u', 2), ['ǔ'] = ('u', 3), ['ù'] = ('u', 4),
            ['ǖ'] = ('v', 1), ['ǘ'] = ('v', 2), ['ǚ'] = ('v', 3), ['ǜ'] = ('v', 4),
            ['ń'] = ('n', 2), ['ň'] = ('n', 3), ['ǹ'] = ('n', 4), ['ḿ'] = ('m', 2),
            ['ê'] = ('e', 5)
        }.ToFrozenDictionary();

    private static readonly FrozenDictionary<string, SyllableToken[]> WordMap =
        new Dictionary<string, SyllableToken[]>(StringComparer.OrdinalIgnoreCase)
        {
            // 职能与通用缩写
            ["MT"]  = [new("ai", 4), new("mu", 5), new("ti", 4)],
            ["ST"]  = [new("ai", 4), new("si", 5), new("ti", 4)],
            ["OT"]  = [new("ou", 1), new("ti", 4)],
            ["DPS"] = [new("di", 4), new("pi", 4), new("ai", 4), new("si", 5)],
            ["AOE"] = [new("ei", 1), new("ou", 1), new("yi", 4)],
            ["DOT"] = [new("di", 4), new("ou", 1), new("ti", 4)],
            ["HOT"] = [new("ei", 1), new("chi", 5), new("ou", 1), new("ti", 4)],
            ["CD"]  = [new("xi", 1), new("di", 4)],
            ["GCD"] = [new("ji", 4), new("xi", 1), new("di", 4)],
            ["LB"]  = [new("ai", 4), new("er", 5), new("bi", 4)],
            ["HP"]  = [new("ei", 1), new("chi", 5), new("pi", 4)],
            ["MP"]  = [new("ai", 4), new("mu", 5), new("pi", 4)],
            ["TP"]  = [new("ti", 4), new("pi", 4)],
            ["KB"]  = [new("kei", 1), new("bi", 4)],
            ["KO"]  = [new("kei", 1), new("ou", 1)],
            ["GG"]  = [new("ji", 4), new("ji", 4)],
            ["AFK"] = [new("ei", 1), new("ai", 4), new("fu", 5), new("kei", 1)],
            ["NPC"] = [new("en", 1), new("pi", 4), new("xi", 1)],
            ["PVP"] = [new("pi", 4), new("wei", 4), new("pi", 4)],
            ["PVE"] = [new("pi", 4), new("wei", 4), new("yi", 4)],
            ["TTS"] = [new("ti", 4), new("ti", 4), new("ai", 4), new("si", 5)],
            ["ACT"] = [new("ei", 1), new("xi", 1), new("ti", 4)],
            ["EX"]  = [new("yi", 4), new("ai", 4), new("ke", 5)],
            ["OK"]  = [new("ou", 1), new("kei", 1)],

            // 战斗高频词
            ["BOSS"]      = [new("bo", 1), new("si", 5)],
            ["BUFF"]      = [new("ba", 1), new("fu", 5)],
            ["DEBUFF"]    = [new("di", 4), new("ba", 1), new("fu", 5)],
            ["TANK"]      = [new("tan", 3), new("ke", 4)],
            ["HEAL"]      = [new("xi", 1), new("er", 5)],
            ["HEALER"]    = [new("nai", 3), new("ma", 1)],
            ["ADD"]       = [new("ai", 4), new("de", 5)],
            ["ADDS"]      = [new("ai", 4), new("de", 5), new("si", 5)],
            ["CAST"]      = [new("du", 2), new("tiao", 2)],
            ["PHASE"]     = [new("jie", 1), new("duan", 4)],
            ["MARKER"]    = [new("biao", 1), new("dian", 3)],
            ["TOWER"]     = [new("cai", 3), new("ta", 3)],
            ["TETHER"]    = [new("lian", 2), new("xian", 4)],
            ["FLARE"]     = [new("he", 2), new("bao", 4)],
            ["GAZE"]      = [new("bei", 4), new("dui", 4)],
            ["KNOCKBACK"] = [new("ji", 1), new("tui", 4)],
            ["WIPE"]      = [new("tuan", 2), new("mie", 4)],
            ["CLEAR"]     = [new("tong", 1), new("guan", 1)],
            ["READY"]     = [new("zhun", 3), new("bei", 4)],
            ["CHECK"]     = [new("que", 4), new("ren", 4)],
            ["PULL"]      = [new("kai", 1), new("guai", 4)],
            ["RESET"]     = [new("chong", 2), new("zhi", 4)],
            ["SKIP"]      = [new("tiao", 4), new("guo", 4)],
            ["PROC"]      = [new("chu", 4), new("fa", 1)],
            ["CRIT"]      = [new("bao", 4), new("ji", 1)],
            ["INVULN"]    = [new("wu", 2), new("di", 2)],
            ["MIT"]       = [new("jian", 3), new("shang", 1)],
            ["RAID"]      = [new("tuan", 2), new("ben", 3)],
            ["PARTY"]     = [new("xiao", 3), new("dui", 4)],
            ["ALLIANCE"]  = [new("tuan", 2), new("dui", 4)],
            ["ULTIMATE"]  = [new("jue", 2), new("ben", 3)],
            ["SAVAGE"]    = [new("ling", 2), new("shi", 4)],
            ["EXTREME"]   = [new("ji", 2), new("shen", 2)],
            ["NORMAL"]    = [new("pu", 3), new("tong", 1)],
            ["GO"]        = [new("zou", 3)],
            ["STOP"]      = [new("ting", 2)],
            ["OUT"]       = [new("chu", 1), new("qu", 4)],
            ["IN"]        = [new("jin", 4), new("lai", 2)],
            ["LEFT"]      = [new("zuo", 3)],
            ["RIGHT"]     = [new("you", 4)],
            ["SAFE"]      = [new("an", 1), new("quan", 2)],
            ["STACK"]     = [new("fen", 1), new("tan", 1)],
            ["SPREAD"]    = [new("fen", 1), new("san", 4)],

            // FF14 全职业缩写
            ["PLD"] = [new("qi", 2), new("shi", 4)],
            ["WAR"] = [new("zhan", 4), new("shi", 4)],
            ["DRK"] = [new("an", 4), new("qi", 2)],
            ["GNB"] = [new("jue", 2), new("qiang", 1)],
            ["WHM"] = [new("bai", 2), new("mo", 2)],
            ["SCH"] = [new("xue", 2), new("zhe", 3)],
            ["AST"] = [new("zhan", 1), new("xing", 1)],
            ["SGE"] = [new("xian", 2), new("zhe", 3)],
            ["MNK"] = [new("wu", 3), new("seng", 1)],
            ["DRG"] = [new("long", 2), new("qi", 2)],
            ["NIN"] = [new("ren", 3), new("zhe", 3)],
            ["SAM"] = [new("wu", 3), new("shi", 4)],
            ["RPR"] = [new("lian", 2), new("dao", 1)],
            ["VPR"] = [new("kui", 2), new("she", 2)],
            ["BRD"] = [new("shi", 1), new("ren", 2)],
            ["MCH"] = [new("ji", 1), new("gong", 1)],
            ["DNC"] = [new("wu", 3), new("zhe", 3)],
            ["BLM"] = [new("hei", 1), new("mo", 2)],
            ["SMN"] = [new("zhao", 4), new("huan", 4)],
            ["RDM"] = [new("chi", 4), new("mo", 2)],
            ["PCT"] = [new("hua", 4), new("jia", 1)],
            ["BLU"] = [new("qing", 1), new("mo", 2)]
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    #endregion
}
