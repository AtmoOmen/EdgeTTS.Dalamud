using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Text;
using ToolGood.Words.Pinyin;

namespace LvdouTTS;

public static class LvdouTextFrontend
{
    private static readonly Lazy<ZhimaG2PModel>                G2PModel = new(ZhimaG2PModel.LoadFromEmbeddedResource, LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly ConcurrentDictionary<char, string> SingleCharCache = new();

    public static void WarmUp()
    {
        _ = G2PModel.Value;
        _ = WordsHelper.GetPinyinList("中", true);
    }

    public static IReadOnlyList<string> ConvertToSentencePinyins
    (
        string                               text,
        IReadOnlyDictionary<string, string>? pinyinLexicon = null
    ) =>
        Analyze(text, pinyinLexicon).Sentences;

    public static LvdouFrontendResult Analyze
    (
        string                               text,
        IReadOnlyDictionary<string, string>? pinyinLexicon = null
    )
    {
        if (string.IsNullOrWhiteSpace(text))
            return new LvdouFrontendResult();

        var state      = new AnalysisState();
        var normalized = NormalizeText(text, state);

        if (string.IsNullOrWhiteSpace(normalized))
        {
            return new LvdouFrontendResult
            {
                HasHanzi             = state.HasHanzi,
                HasNonChineseScript  = state.HasNonChineseScript,
                HasUnmappedASCIIWord = state.HasUnmappedASCIIWord,
                Warnings             = state.Warnings
            };
        }

        var sentences = SplitSentences(normalized);
        var results   = new List<string>(sentences.Count);
        var lexicon   = BuildLexiconLookup(pinyinLexicon);

        foreach (var sentence in sentences)
        {
            var reading = ConvertSentence(sentence, lexicon, state);

            if (reading.Length > 0)
                results.Add(reading);
        }

        return new LvdouFrontendResult
        {
            Sentences            = results,
            HasHanzi             = state.HasHanzi,
            HasNonChineseScript  = state.HasNonChineseScript,
            HasUnmappedASCIIWord = state.HasUnmappedASCIIWord,
            Warnings             = state.Warnings
        };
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

    private static string NormalizeText
    (
        string        text,
        AnalysisState state
    )
    {
        var sb = new StringBuilder(text.Length);

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                var rune = Rune.GetRuneAt(text, i);
                i++;

                if (IsSupplementaryHanzi(rune.Value))
                    state.HasHanzi = true;

                continue;
            }

            if (IsControlChar(c))
                continue;

            var mapped = c switch
            {
                >= '\uFF10' and <= '\uFF19' => (char)(c - '\uFF10' + '0'),
                >= '\uFF21' and <= '\uFF3A' => (char)(c - '\uFF21' + 'A'),
                >= '\uFF41' and <= '\uFF5A' => (char)(c - '\uFF41' + 'a'),
                '＋'                         => '+',
                '－' or '—' or '–'           => '-',
                '／'                         => '/',
                '％'                         => '%',
                '．'                         => '.',
                '：'                         => ':',
                '～'                         => '~',
                _                           => c
            };

            if (IsNonChineseScript(mapped))
                state.HasNonChineseScript = true;
            else if (IsHanzi(mapped))
                state.HasHanzi = true;

            sb.Append(mapped);
        }

        return sb.ToString().Replace("……", "，").Replace("...", "，");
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

            while (i + 1 < text.Length && text[i + 1] is '”' or '’' or '」' or '』' or '》' or '）' or ')' or ']' or '】')
                i++;

            var segment = text[start..(i + 1)].Trim();

            if (segment.Length > 0)
                AddWithLengthSplit(segment, list);

            start = i + 1;
        }

        if (start < text.Length)
        {
            var tail = text[start..].Trim();

            if (tail.Length > 0)
                AddWithLengthSplit(tail, list);
        }

        return list;
    }

    private static void AddWithLengthSplit
    (
        string       sentence,
        List<string> output
    )
    {
        if (sentence.Length <= MAX_SENTENCE_LENGTH)
        {
            output.Add(sentence);
            return;
        }

        var start = 0;

        while (start < sentence.Length)
        {
            var remaining = sentence.Length - start;

            if (remaining <= MAX_SENTENCE_LENGTH)
            {
                var tail = sentence[start..].Trim();

                if (tail.Length > 0)
                    output.Add(tail);

                break;
            }

            var limit     = start + MAX_SENTENCE_LENGTH;
            var splitAt   = -1;
            var searchMin = start + (MAX_SENTENCE_LENGTH / 2);

            for (var i = limit; i >= searchMin; i--)
            {
                if (sentence[i] is '，' or ',' or '；' or ';')
                {
                    splitAt = i + 1;
                    break;
                }
            }

            if (splitAt < 0)
            {
                for (var i = limit + 1; i < sentence.Length; i++)
                {
                    if (sentence[i] is '，' or ',' or '；' or ';')
                    {
                        splitAt = i + 1;
                        break;
                    }
                }
            }

            if (splitAt < 0)
                splitAt = sentence.Length;

            var part = sentence[start..splitAt].Trim();

            if (part.Length > 0)
                output.Add(part);

            start = splitAt;
        }
    }

    private static LexiconLookup? BuildLexiconLookup
    (
        IReadOnlyDictionary<string, string>? rawLexicon
    )
    {
        if (rawLexicon == null || rawLexicon.Count == 0)
            return null;

        var byFirstChar = new Dictionary<char, List<LexiconEntry>>();

        foreach (var (key, value) in rawLexicon)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrWhiteSpace(value))
                continue;

            var tokens = ParseLexiconValue(value);

            if (tokens.Count == 0)
                continue;

            var isASCII = IsAllASCIIAlphaNumeric(key);
            var firstChar = isASCII ?
                                char.ToUpperInvariant(key[0]) :
                                key[0];

            if (!byFirstChar.TryGetValue(firstChar, out var list))
            {
                list                   = [];
                byFirstChar[firstChar] = list;
            }

            list.Add(new LexiconEntry(key, [.. tokens], isASCII));
        }

        if (byFirstChar.Count == 0)
            return null;

        foreach (var list in byFirstChar.Values)
            list.Sort((a, b) => b.Key.Length.CompareTo(a.Key.Length));

        return new LexiconLookup(byFirstChar);
    }

    private static List<SyllableToken> ParseLexiconValue
    (
        string value
    )
    {
        var tokens = new List<SyllableToken>();
        var parts  = value.Split([' ', '\t', ',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var part in parts)
        {
            if (TryParseNumberedPinyin(part, out var py, out var tone))
                tokens.Add(new SyllableToken(py, tone, '\0', false));
        }

        return tokens;
    }

    private static bool TryParseNumberedPinyin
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

        var trimmed = raw.Trim().ToLowerInvariant().Replace("ü", "v").Replace("u:", "v");
        var last    = trimmed[^1];

        if (last is >= '1' and <= '5')
        {
            tone    = last - '0';
            trimmed = trimmed[..^1];
        }

        if (trimmed.Length == 0 || !LvdouSynthesizer.IsValidSyllable(trimmed))
            return false;

        pinyin = trimmed;
        return true;
    }

    private static bool TryMatchLexicon
    (
        LexiconLookup?   lexicon,
        string           sentence,
        int              index,
        out LexiconEntry matched
    )
    {
        matched = default;

        if (lexicon == null)
            return false;

        var c = sentence[index];

        if (lexicon.ByFirstChar.TryGetValue(c, out var exactList) && TryMatchEntries(exactList, sentence, index, out matched))
            return true;

        var upper = char.ToUpperInvariant(c);

        if (upper != c && lexicon.ByFirstChar.TryGetValue(upper, out var upperList))
            return TryMatchEntries(upperList, sentence, index, out matched);

        return false;
    }

    private static bool TryMatchEntries
    (
        List<LexiconEntry> entries,
        string             sentence,
        int                index,
        out LexiconEntry   matched
    )
    {
        foreach (var entry in entries)
        {
            var len = entry.Key.Length;

            if (index + len > sentence.Length)
                continue;

            var comparison = entry.IsASCII ?
                                 StringComparison.OrdinalIgnoreCase :
                                 StringComparison.Ordinal;

            if (!sentence.AsSpan(index, len).Equals(entry.Key.AsSpan(), comparison))
                continue;

            if (entry.IsASCII)
            {
                var leftBoundary  = index       == 0               || !IsASCIIAlpha(sentence[index - 1]);
                var rightBoundary = index + len == sentence.Length || !IsASCIIAlpha(sentence[index + len]);

                if (!leftBoundary || !rightBoundary)
                    continue;
            }

            matched = entry;
            return true;
        }

        matched = default;
        return false;
    }

    private static string ConvertSentence
    (
        string         sentence,
        LexiconLookup? lexicon,
        AnalysisState  state
    )
    {
        var syls      = new List<SyllableToken>(sentence.Length * 2);
        var lastIsTok = false;
        var i         = 0;

        while (i < sentence.Length)
        {
            if (TryMatchLexicon(lexicon, sentence, i, out var lexEntry))
            {
                syls.AddRange(lexEntry.Tokens);
                i         += lexEntry.Key.Length;
                lastIsTok =  true;
                continue;
            }

            var c = sentence[i];

            if (c == ':' && lastIsTok && IsASCIIDigit(sentence, i + 1))
            {
                // Avoid splitting time tokens handled during ReadNumber
                i++;
                continue;
            }

            var sep = c switch
            {
                ' ' or '\t' or '\n' or '\r' or '\u3000'                                   => -1,
                '、' or '，' or ',' or '。' or '.' or '；' or ';' or '：' or ':' or '—' or '·' => 1,
                '?' or '？'                                                                => 2,
                '!' or '！'                                                                => 3,
                _                                                                         => 0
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

            if (c is '+' or '-' && !lastIsTok && IsASCIIDigit(sentence, i + 1))
            {
                syls.Add
                (
                    c == '+' ?
                        new SyllableToken("zheng", 4, '\0', false) :
                        new SyllableToken("fu",    4, '\0', false)
                );
                i++;
                c = sentence[i];
            }

            if (IsASCIIDigit(c))
            {
                var afterLetter = i > 0 && IsASCIIAlpha(sentence[i - 1]);
                i         = ReadStructuredNumber(sentence, i, afterLetter, syls);
                lastIsTok = true;
                continue;
            }

            if (IsASCIIAlpha(c))
            {
                i         = ReadASCIIWord(sentence, i, syls, state);
                lastIsTok = true;
                continue;
            }

            if (IsHanzi(c))
            {
                var start = i;

                while (i < sentence.Length && IsHanzi(sentence[i]) && !TryMatchLexicon(lexicon, sentence, i, out _))
                    i++;

                ReadHanziSegment(sentence[start..i], syls, state);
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

    private static int ReadStructuredNumber
    (
        string              s,
        int                 start,
        bool                afterLetter,
        List<SyllableToken> outList
    )
    {
        // 日期 YYYY-MM-DD 或 YYYY/MM/DD
        if (TryReadDate(s, start, out var dateEnd, out var yearStr, out var monthVal, out var dayVal))
        {
            EmitDigits(yearStr, outList);
            outList.Add(new SyllableToken("nian", 2, '年', false));
            EmitIntMandarin(monthVal, false, outList);
            outList.Add(new SyllableToken("yue", 4, '月', false));
            EmitIntMandarin(dayVal, false, outList);
            outList.Add(new SyllableToken("ri", 4, '日', false));
            return dateEnd;
        }

        // 时间 HH:MM 或 HH:MM:SS
        if (TryReadTime(s, start, out var timeEnd, out var hourVal, out var minVal, out var secVal))
        {
            EmitIntMandarin(hourVal, false, outList);
            outList.Add(new SyllableToken("dian", 3, '点', false));

            if (minVal == 0 && secVal < 0)
                outList.Add(new SyllableToken("zheng", 3, '整', false));
            else
            {
                if (minVal is > 0 and < 10)
                    EmitDigit(0, false, outList);

                EmitIntMandarin(minVal, false, outList);
                outList.Add(new SyllableToken("fen", 1, '分', false));

                if (secVal >= 0)
                {
                    if (secVal is > 0 and < 10)
                        EmitDigit(0, false, outList);

                    EmitIntMandarin((ulong)secVal, false, outList);
                    outList.Add(new SyllableToken("miao", 3, '秒', false));
                }
            }

            return timeEnd;
        }

        var end = start;

        while (end < s.Length && IsASCIIDigit(s[end]))
            end++;

        // 版本号（多个点，如 1.1.2.0）
        if (TryReadVersion(s, start, end, out var versionEnd))
        {
            var segStart = start;

            for (var k = start; k <= versionEnd; k++)
            {
                if (k == versionEnd || s[k] == '.')
                {
                    var seg = s[segStart..k];

                    if (seg.Length > 1 && seg[0] == '0')
                        EmitDigits(seg, outList);
                    else if (ulong.TryParse(seg, out var segVal))
                        EmitIntMandarin(segVal, false, outList);

                    if (k < versionEnd)
                        outList.Add(new SyllableToken("dian", 3, '点', false));

                    segStart = k + 1;
                }
            }

            return versionEnd;
        }

        // 范围 N-M 或 N~M
        if (end + 1 < s.Length && s[end] is '-' or '~' && IsASCIIDigit(s[end + 1]))
        {
            var rightEnd = end + 1;

            while (rightEnd < s.Length && IsASCIIDigit(s[rightEnd]))
                rightEnd++;

            var leftStr  = s[start..end];
            var rightStr = s[(end + 1)..rightEnd];

            if (ulong.TryParse(leftStr, out var leftVal) && ulong.TryParse(rightStr, out var rightVal))
            {
                EmitIntMandarin(leftVal, !afterLetter, outList);
                outList.Add(new SyllableToken("dao", 4, '到', false));
                EmitIntMandarin(rightVal, !afterLetter, outList);
                return rightEnd;
            }
        }

        // 分数 A/B
        if (end + 1 < s.Length && s[end] == '/' && IsASCIIDigit(s[end + 1]))
        {
            var denEnd = end + 1;

            while (denEnd < s.Length && IsASCIIDigit(s[denEnd]))
                denEnd++;

            if (denEnd - (end + 1) <= 6                           &&
                end    - start     <= 6                           &&
                ulong.TryParse(s[start..end],        out var num) &&
                ulong.TryParse(s[(end + 1)..denEnd], out var den) &&
                den > 0)
            {
                EmitIntMandarin(den, false, outList);
                outList.Add(new SyllableToken("fen", 1, '分', false));
                outList.Add(new SyllableToken("zhi", 1, '之', false));
                EmitIntMandarin(num, false, outList);
                return denEnd;
            }
        }

        var numStr = s[start..end];
        var hasDot = end + 1       < s.Length && s[end] == '.' && IsASCIIDigit(s[end + 1]);
        var isYear = numStr.Length == 4       && !hasDot       && end < s.Length && s[end] == '年';

        if (isYear)
        {
            EmitDigits(numStr, outList);
            return end;
        }

        var pctPos = end;

        if (hasDot)
        {
            pctPos = end + 1;

            while (pctPos < s.Length && IsASCIIDigit(s[pctPos]))
                pctPos++;
        }

        var isPct = pctPos < s.Length && s[pctPos] == '%';

        if (isPct)
        {
            outList.Add(new SyllableToken("bai", 3, '百', false));
            outList.Add(new SyllableToken("fen", 1, '分', false));
            outList.Add(new SyllableToken("zhi", 1, '之', false));
        }

        var leadingZero = numStr.Length > 1 && numStr[0] == '0';

        if (leadingZero || numStr.Length > 12 || !ulong.TryParse(numStr, out var intVal))
            EmitDigits(numStr, outList);
        else
            EmitIntMandarin(intVal, !afterLetter && !isPct, outList);

        if (hasDot)
        {
            outList.Add(new SyllableToken("dian", 3, '点', false));
            EmitDigits(s[(end + 1)..pctPos], outList);
            end = pctPos;
        }

        return isPct ?
                   pctPos + 1 :
                   end;
    }

    private static bool TryReadDate
    (
        string     s,
        int        start,
        out int    end,
        out string year,
        out ulong  month,
        out ulong  day
    )
    {
        end   = start;
        year  = string.Empty;
        month = 0;
        day   = 0;

        if (start + 7 >= s.Length)
            return false;

        if (!IsASCIIDigit(s[start]) || !IsASCIIDigit(s[start + 1]) || !IsASCIIDigit(s[start + 2]) || !IsASCIIDigit(s[start + 3]))
            return false;

        var sep = s[start + 4];

        if (sep is not ('-' or '/'))
            return false;

        var mStart = start + 5;
        var mEnd   = mStart;

        while (mEnd < s.Length && IsASCIIDigit(s[mEnd]))
            mEnd++;

        if (mEnd - mStart is < 1 or > 2 || mEnd >= s.Length || s[mEnd] != sep)
            return false;

        var dStart = mEnd + 1;
        var dEnd   = dStart;

        while (dEnd < s.Length && IsASCIIDigit(s[dEnd]))
            dEnd++;

        if (dEnd - dStart is < 1 or > 2)
            return false;

        if (!ulong.TryParse(s[mStart..mEnd], out month) || month is 0 or > 12)
            return false;

        if (!ulong.TryParse(s[dStart..dEnd], out day) || day is 0 or > 31)
            return false;

        year = s[start..(start + 4)];
        end  = dEnd;
        return true;
    }

    private static bool TryReadTime
    (
        string    s,
        int       start,
        out int   end,
        out ulong hour,
        out ulong minute,
        out int   second
    )
    {
        end    = start;
        hour   = 0;
        minute = 0;
        second = -1;

        var hEnd = start;

        while (hEnd < s.Length && IsASCIIDigit(s[hEnd]))
            hEnd++;

        if (hEnd - start is < 1 or > 2 || hEnd + 2 >= s.Length || s[hEnd] != ':')
            return false;

        var mStart = hEnd + 1;
        var mEnd   = mStart;

        while (mEnd < s.Length && IsASCIIDigit(s[mEnd]))
            mEnd++;

        if (mEnd - mStart != 2)
            return false;

        if (!ulong.TryParse(s[start..hEnd], out hour) || hour > 23)
            return false;

        if (!ulong.TryParse(s[mStart..mEnd], out minute) || minute > 59)
            return false;

        end = mEnd;

        if (mEnd + 2 < s.Length && s[mEnd] == ':' && IsASCIIDigit(s[mEnd + 1]) && IsASCIIDigit(s[mEnd + 2]))
        {
            var sEnd = mEnd + 1;

            while (sEnd < s.Length && IsASCIIDigit(s[sEnd]))
                sEnd++;

            if (sEnd - (mEnd + 1) == 2 && int.TryParse(s[(mEnd + 1)..sEnd], out var sec) && sec <= 59)
            {
                second = sec;
                end    = sEnd;
            }
        }

        return true;
    }

    private static bool TryReadVersion
    (
        string  s,
        int     start,
        int     firstEnd,
        out int end
    )
    {
        end = start;
        var dots = 0;
        var pos  = firstEnd;

        while (pos + 1 < s.Length && s[pos] == '.' && IsASCIIDigit(s[pos + 1]))
        {
            dots++;
            pos++;

            while (pos < s.Length && IsASCIIDigit(s[pos]))
                pos++;
        }

        if (dots < 2)
            return false;

        end = pos;
        return true;
    }

    private static int ReadASCIIWord
    (
        string              s,
        int                 start,
        List<SyllableToken> outList,
        AnalysisState       state
    )
    {
        var end = start;

        while (end < s.Length && IsASCIIAlpha(s[end]))
            end++;

        var word = s[start..end];

        if (WordMap.TryGetValue(word, out var mapped))
        {
            outList.AddRange(mapped);
            return end;
        }

        state.HasUnmappedASCIIWord = true;

        var limit = Math.Min(end, start + MAX_SPELLED_LETTERS);

        if (end - start > MAX_SPELLED_LETTERS)
            state.Warnings.Add($"英文词“{word}”超过{MAX_SPELLED_LETTERS}个字母, 仅拼读前{MAX_SPELLED_LETTERS}位");

        for (var i = start; i < limit; i++)
        {
            var idx = char.ToUpperInvariant(s[i]) - 'A';

            if ((uint)idx < (uint)LetterMap.Length)
                outList.AddRange(LetterMap[idx]);
        }

        return end;
    }

    private static void ReadHanziSegment
    (
        string              segment,
        List<SyllableToken> outList,
        AnalysisState       state
    )
    {
        var g2p        = G2PModel.Value;
        var pinyinList = WordsHelper.GetPinyinList(segment, true);
        var len        = segment.Length;

        for (var i = 0; i < len; i++)
        {
            var ch = segment[i];

            // 处理常见白名单儿化词合并
            if (ch == '儿' && i > 0 && outList.Count > 0 && IsErhuaWord(segment, i))
            {
                var prev = outList[^1];

                if (!prev.Pinyin.EndsWith('r') && prev.Pinyin != "er")
                {
                    outList[^1] = prev with { Pinyin = prev.Pinyin + "r" };
                    continue;
                }
            }

            var prevCp = i > 0 ?
                             segment[i - 1] :
                             0u;
            var nextCp = i + 1 < len ?
                             segment[i + 1] :
                             0u;

            var zFound = g2p.TryLookup(ch, prevCp, nextCp, out var zPy, out var zTone, out var zOverridden);

            var tgRaw = i < pinyinList.Length ?
                            pinyinList[i] :
                            string.Empty;
            var tgFound = TryParseMarkedPinyin(tgRaw, out var tgPy, out var tgTone);

            var singleDefault      = GetSingleCharDefaultPinyin(ch);
            var tgPhraseOverridden = tgFound && !string.IsNullOrEmpty(singleDefault) && !string.Equals(tgRaw, singleDefault, StringComparison.Ordinal);

            string chosenPy;
            int    chosenTone;

            if (!zFound)
            {
                if (tgFound)
                {
                    chosenPy   = tgPy;
                    chosenTone = tgTone;
                }
                else
                {
                    state.Warnings.Add($"无法识别汉字“{ch}”的读音");
                    continue;
                }
            }
            else if (ch == '地')
            {
                if (zOverridden)
                {
                    chosenPy   = zPy;
                    chosenTone = zTone;
                }
                else if (i >= 2 && segment[i - 1] == segment[i - 2])
                {
                    chosenPy   = "de";
                    chosenTone = 5;
                }
                else if (IsDiNounContext(segment, i) || i == len - 1)
                {
                    chosenPy   = "di";
                    chosenTone = 4;
                }
                else
                {
                    chosenPy   = "de";
                    chosenTone = 5;
                }
            }
            else if (zOverridden || !tgPhraseOverridden)
            {
                chosenPy   = zPy;
                chosenTone = zTone;
            }
            else
            {
                chosenPy   = tgPy;
                chosenTone = tgTone;
            }

            if (string.Equals(chosenPy, "r", StringComparison.Ordinal))
            {
                chosenPy   = "er";
                chosenTone = 5;
            }

            outList.Add(new SyllableToken(chosenPy, chosenTone, ch, true));
        }
    }

    private static string GetSingleCharDefaultPinyin
    (
        char ch
    ) =>
        SingleCharCache.GetOrAdd
        (
            ch,
            static c =>
            {
                var list = WordsHelper.GetPinyinList(c.ToString(), true);
                return list.Length > 0 ?
                           list[0] :
                           string.Empty;
            }
        );

    private static bool IsDiNounContext
    (
        string segment,
        int    index
    )
    {
        if (index > 0)
        {
            var leftWord = segment.Substring(index - 1, 2);

            if (DiNounWords.Contains(leftWord))
                return true;
        }

        if (index + 1 < segment.Length)
        {
            var rightWord = segment.Substring(index, 2);

            if (DiNounWords.Contains(rightWord))
                return true;
        }

        return false;
    }

    private static bool IsErhuaWord
    (
        string segment,
        int    erIndex
    )
    {
        foreach (var word in ErhuaWords)
        {
            var start = erIndex - (word.Length - 1);

            if (start < 0 || start + word.Length > segment.Length)
                continue;

            if (segment.AsSpan(start, word.Length).Equals(word.AsSpan(), StringComparison.Ordinal))
                return true;
        }

        return false;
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

            if (!cur.AllowSandhi || cur.Sep != 0 || k + 1 >= syls.Count)
                continue;

            var next = syls[k + 1];

            switch (cur)
            {
                case { SourceChar: '一', Tone: 1 }:
                {
                    if (k > 0 && YiNoSandhiPrevChars.Contains(syls[k - 1].SourceChar))
                        continue;

                    if (YiNoSandhiNextChars.Contains(next.SourceChar))
                        continue;

                    if (k > 0 && syls[k - 1].SourceChar != '\0' && syls[k - 1].SourceChar == next.SourceChar)
                    {
                        syls[k] = cur with { Tone = 5 };
                        continue;
                    }

                    var newTone = next.Tone switch
                    {
                        4             => 2,
                        >= 1 and <= 3 => 4,
                        _             => cur.Tone
                    };

                    if (newTone != cur.Tone)
                        syls[k] = cur with { Tone = newTone };

                    break;
                }
                case { SourceChar: '不', Tone: 4 }:
                {
                    if (k > 0 && syls[k - 1].SourceChar != '\0' && syls[k - 1].SourceChar == next.SourceChar)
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
                ApplyThirdToneRun(syls, k, j - k);

            k = j == k ?
                    k + 1 :
                    j;
        }
    }

    private static void ApplyThirdToneRun
    (
        List<SyllableToken> syls,
        int                 start,
        int                 length
    )
    {
        switch (length)
        {
            case <= 1:
                return;
            case 2:
                syls[start] = syls[start] with { Tone = 2 };
                return;
            case 3:
                syls[start]     = syls[start] with { Tone = 2 };
                syls[start + 1] = syls[start + 1] with { Tone = 2 };
                return;
            default:
                // 长三声串按双字音步切分（如 4 字 -> 2 3 2 3）
                syls[start] = syls[start] with { Tone = 2 };
                ApplyThirdToneRun(syls, start + 2, length - 2);
                return;
        }
    }

    private static void EmitDigits
    (
        string              digits,
        List<SyllableToken> outList
    )
    {
        foreach (var ch in digits)
            EmitDigit(ch - '0', false, outList);
    }

    private static void EmitDigit
    (
        int                 digit,
        bool                allowSandhi,
        List<SyllableToken> outList
    )
    {
        if ((uint)digit < (uint)DigitTokens.Length)
            outList.Add(DigitTokens[digit] with { AllowSandhi = allowSandhi });
    }

    private static void EmitIntMandarin
    (
        ulong               n,
        bool                allowSandhi,
        List<SyllableToken> outList
    )
    {
        if (n == 0)
        {
            EmitDigit(0, allowSandhi, outList);
            return;
        }

        var numStart = outList.Count;

        if (n >= 100000000UL)
        {
            Emit4(n / 100000000UL, false);
            outList.Add(new SyllableToken("yi", 4, '亿', false));
            n %= 100000000UL;

            if (n is > 0 and < 10000000UL)
                EmitDigit(0, false, outList);
        }

        if (n >= 10000UL)
        {
            Emit4(n / 10000UL, false);
            outList.Add(new SyllableToken("wan", 4, '万', false));
            n %= 10000UL;

            if (n is > 0 and < 1000UL)
                EmitDigit(0, false, outList);
        }

        if (n > 0)
        {
            if (n is >= 10 and <= 19 && outList.Count == numStart)
            {
                outList.Add(new SyllableToken("shi", 2, '十', false));

                if (n > 10)
                    EmitDigit((int)(n - 10), false, outList);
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

            ReadOnlySpan<ulong> units  = [1000, 100, 10, 1];
            string[]            uPy    = ["qian", "bai", "shi", string.Empty];
            char[]              uChars = ['千', '百', '十', '\0'];
            byte[]              uTone  = [1, 3, 2, 0];

            for (var i = 0; i < 4; i++)
            {
                var q = v / units[i];
                v %= units[i];

                if (q > 0)
                {
                    if (needZero)
                    {
                        EmitDigit(0, false, outList);
                        needZero = false;
                    }

                    if (!(i == 2 && q == 1 && !leadZero && outList.Count == numStart))
                        EmitDigit((int)q, allowSandhi && i < 3, outList);

                    if (uTone[i] != 0)
                        outList.Add(new SyllableToken(uPy[i], uTone[i], uChars[i], false));
                }
                else
                    needZero = outList.Count > segStart;
            }
        }
    }

    private static bool IsControlChar
    (
        char c
    ) =>
        (c < 0x20 && c is not ('\n' or '\r' or '\t')) || c is '\u200B' or '\u200C' or '\u200D' or '\uFEFF';

    private static bool IsASCIIDigit
    (
        char c
    ) =>
        c is >= '0' and <= '9';

    private static bool IsASCIIDigit
    (
        string s,
        int    index
    ) =>
        index >= 0 && index < s.Length && IsASCIIDigit(s[index]);

    private static bool IsASCIIAlpha
    (
        char c
    ) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsAllASCIIAlphaNumeric
    (
        string s
    )
    {
        foreach (var c in s)
        {
            if (!IsASCIIAlpha(c) && !IsASCIIDigit(c))
                return false;
        }

        return true;
    }

    private static bool IsHanzi
    (
        char c
    ) =>
        c is >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF' or >= '\uF900' and <= '\uFAFF';

    private static bool IsSupplementaryHanzi
    (
        int codePoint
    ) =>
        codePoint is >= 0x20000 and <= 0x323AF;

    private static bool IsNonChineseScript
    (
        char c
    ) =>
        c is >= '\u3040' and <= '\u30FF' or >= '\uAC00' and <= '\uD7AF' or >= '\u1100' and <= '\u11FF' or >= '\u3130' and <= '\u318F';

    private readonly record struct SyllableToken
    (
        string Pinyin,
        int    Tone,
        char   SourceChar,
        bool   AllowSandhi,
        int    Sep = 0
    );

    private readonly record struct LexiconEntry
    (
        string          Key,
        SyllableToken[] Tokens,
        bool            IsASCII
    );

    private sealed class LexiconLookup
    (
        Dictionary<char, List<LexiconEntry>> byFirstChar
    )
    {
        public Dictionary<char, List<LexiconEntry>> ByFirstChar { get; } = byFirstChar;
    }

    private sealed class AnalysisState
    {
        public bool HasHanzi { get; set; }

        public bool HasNonChineseScript { get; set; }

        public bool HasUnmappedASCIIWord { get; set; }

        public List<string> Warnings { get; } = [];
    }

    #region 常量

    private const int MAX_SENTENCE_LENGTH = 48;
    private const int MAX_SPELLED_LETTERS = 8;

    private static readonly SyllableToken[] DigitTokens =
    [
        new("ling", 2, '零', false),
        new("yi", 1, '一', true),
        new("er", 4, '二', false),
        new("san", 1, '三', false),
        new("si", 4, '四', false),
        new("wu", 3, '五', false),
        new("liu", 4, '六', false),
        new("qi", 1, '七', false),
        new("ba", 1, '八', false),
        new("jiu", 3, '九', false)
    ];

    private static readonly SyllableToken[][] LetterMap =
    [
        [new("ei", 1, '\0', false)],
        [new("bi", 4, '\0', false)],
        [new("xi", 1, '\0', false)],
        [new("di", 4, '\0', false)],
        [new("yi", 4, '\0', false)],
        [new("ai", 4, '\0', false), new("fu", 5, '\0', false)],
        [new("ji", 4, '\0', false)],
        [new("ei", 1, '\0', false), new("chi", 5, '\0', false)],
        [new("ai", 4, '\0', false)],
        [new("zhei", 4, '\0', false)],
        [new("kei", 1, '\0', false)],
        [new("ai", 4, '\0', false), new("er", 5, '\0', false)],
        [new("ai", 4, '\0', false), new("mu", 5, '\0', false)],
        [new("en", 1, '\0', false)],
        [new("ou", 1, '\0', false)],
        [new("pi", 4, '\0', false)],
        [new("qiu", 1, '\0', false)],
        [new("a", 4, '\0', false), new("er", 5, '\0', false)],
        [new("ai", 4, '\0', false), new("si", 5, '\0', false)],
        [new("ti", 4, '\0', false)],
        [new("you", 1, '\0', false)],
        [new("wei", 4, '\0', false)],
        [new("da", 4, '\0', false), new("bu", 5, '\0', false)],
        [new("ai", 4, '\0', false), new("ke", 5, '\0', false)],
        [new("wai", 1, '\0', false)],
        [new("zei", 4, '\0', false)]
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

    private static readonly FrozenSet<char> YiNoSandhiPrevChars =
        new[] { '第', '初', '唯', '统', '单', '十', '百', '千', '万', '亿', '零', '二', '三', '四', '五', '六', '七', '八', '九' }.ToFrozenSet();

    private static readonly FrozenSet<char> YiNoSandhiNextChars =
        new[] { '二', '月', '日', '号', '年', '级', '楼', '层', '区', '队', '组', '班', '运' }.ToFrozenSet();

    private static readonly FrozenSet<string> DiNounWords = new HashSet<string>(StringComparer.Ordinal)
    {
        "场地", "原地", "落地", "倒地", "基地", "营地", "阵地", "领地", "圣地", "禁地",
        "墓地", "战地", "高地", "平地", "空地", "草地", "雪地", "冰地", "沙地", "湿地",
        "山地", "盆地", "田地", "境地", "余地", "质地", "当地", "本地", "异地", "外地",
        "内地", "各地", "实地", "就地", "遍地", "满地", "随地", "着地", "触地", "扫地",
        "占地", "土地", "陆地", "大地", "天地", "绝地", "死地", "险地", "要地", "腹地",
        "洼地", "谷地", "林地", "荒地", "绿地", "驻地", "属地", "封地", "耕地", "农地",
        "园地", "工地", "宅地", "用地", "宝地", "福地", "胜地", "故地", "旧地", "秘地",
        "极地", "野地", "产地", "源地",
        "地火", "地脉", "地雷", "地图", "地形", "地点", "地址", "地域", "地带", "地界",
        "地步", "地段", "地基", "地标", "地道", "地铁", "地毯", "地动", "地震", "地板",
        "地砖", "地牢", "地宫", "地狱", "地下", "地上", "地表", "地底", "地心", "地盘",
        "地位", "地区", "地方", "地球", "地面", "地壳", "地核", "地层", "地势", "地貌",
        "地理", "地质", "地产", "地租", "地税", "地主", "地痞", "地霸", "地头", "地保",
        "地仙", "地灵", "地府", "地煞", "地裂", "地陷", "地崩", "地刺", "地涌", "地爆",
        "地坪", "地窖", "地穴", "地洞", "地沟", "地坑", "地缝", "地隙", "地鼠", "地龙",
        "地精", "地摊", "地铺", "地膜"
    }.ToFrozenSet(StringComparer.Ordinal);

    private static readonly string[] ErhuaWords =
    [
        "一点儿", "一会儿", "哪儿", "这儿", "那儿", "玩儿", "花儿", "事儿",
        "味儿", "劲儿", "画儿", "伴儿", "块儿", "边儿"
    ];

    private static readonly FrozenDictionary<string, SyllableToken[]> WordMap =
        new Dictionary<string, SyllableToken[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["TTS"]  = [new("ti", 4, '\0', false), new("ti", 4, '\0', false), new("ai", 4, '\0', false), new("si", 5, '\0', false)],
            ["AI"]   = [new("ei", 1, '\0', false), new("ai", 4, '\0', false)],
            ["OK"]   = [new("ou", 1, '\0', false), new("kei", 1, '\0', false)],
            ["KB"]   = [new("kei", 1, '\0', false), new("bi", 4, '\0', false)],
            ["MB"]   = [new("zhao", 4, '\0', false)],
            ["GB"]   = [new("ji", 4, '\0', false)],
            ["TB"]   = [new("ti", 4, '\0', false), new("bi", 4, '\0', false)],
            ["HZ"]   = [new("he", 4, '\0', false), new("zi", 1, '\0', false)],
            ["CPU"]  = [new("xi", 1, '\0', false), new("pi", 4, '\0', false), new("you", 1, '\0', false)],
            ["GPU"]  = [new("ji", 4, '\0', false), new("pi", 4, '\0', false), new("you", 1, '\0', false)],
            ["FPS"]  = [new("ai", 4, '\0', false), new("fu", 5, '\0', false), new("pi", 4, '\0', false), new("ai", 4, '\0', false), new("si", 5, '\0', false)],
            ["MS"]   = [new("hao", 2, '\0', false), new("miao", 3, '\0', false)],
            ["UI"]   = [new("you", 1, '\0', false), new("ai", 4, '\0', false)],
            ["API"]  = [new("ei", 1, '\0', false), new("pi", 4, '\0', false), new("ai", 4, '\0', false)],
            ["URL"]  = [new("you", 1, '\0', false), new("a", 4, '\0', false), new("er", 5, '\0', false), new("ai", 4, '\0', false), new("er", 5, '\0', false)],
            ["HTTP"] = [new("ei", 1, '\0', false), new("chi", 5, '\0', false), new("ti", 4, '\0', false), new("ti", 4, '\0', false), new("pi", 4, '\0', false)],
            ["HTTPS"] =
            [
                new("ei", 1, '\0', false), new("chi", 5, '\0', false), new("ti", 4, '\0', false), new("ti", 4, '\0', false), new("pi", 4, '\0', false),
                new("ai", 4, '\0', false), new("si", 5, '\0', false)
            ],
            ["JSON"] = [new("zhei", 4, '\0', false), new("sen", 1, '\0', false)],
            ["XML"] =
            [
                new("ai", 4, '\0', false), new("ke", 5, '\0', false), new("ai", 4, '\0', false), new("mu", 5, '\0', false), new("ai", 4, '\0', false),
                new("er", 5, '\0', false)
            ],
            ["MP3"] = [new("ai", 4, '\0', false), new("mu", 5, '\0', false), new("pi", 4, '\0', false), new("san", 1, '\0', false)],
            ["WAV"] = [new("da", 4, '\0', false), new("bu", 5, '\0', false), new("ei", 1, '\0', false), new("wei", 4, '\0', false)],
            ["PCM"] = [new("pi", 4, '\0', false), new("xi", 1, '\0', false), new("ai", 4, '\0', false), new("mu", 5, '\0', false)],
            ["VIP"] = [new("wei", 4, '\0', false), new("ai", 4, '\0', false), new("pi", 4, '\0', false)],
            ["APP"] = [new("ei", 1, '\0', false), new("pi", 4, '\0', false), new("pi", 4, '\0', false)],
            ["PC"]  = [new("pi", 4, '\0', false), new("xi", 1, '\0', false)],
            ["ID"]  = [new("ai", 4, '\0', false), new("di", 4, '\0', false)],
            ["IP"]  = [new("ai", 4, '\0', false), new("pi", 4, '\0', false)],
            ["TV"]  = [new("ti", 4, '\0', false), new("wei", 4, '\0', false)],
            ["BGM"] = [new("bi", 4, '\0', false), new("ji", 4, '\0', false), new("ai", 4, '\0', false), new("mu", 5, '\0', false)],
            ["PDF"] = [new("pi", 4, '\0', false), new("di", 4, '\0', false), new("ai", 4, '\0', false), new("fu", 5, '\0', false)],
            ["ZIP"] = [new("zei", 4, '\0', false), new("ai", 4, '\0', false), new("pi", 4, '\0', false)]
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    #endregion
}
