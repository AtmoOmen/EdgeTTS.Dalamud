using System.Text;

namespace EdgeTTS.Dalamud.Text;

internal static class TextPreprocessor
{
    public static PreprocessedText Process
    (
        string                         text,
        bool                           enableBuiltInFF14Lexicon,
        IEnumerable<PronunciationRule> customRules
    )
    {
        if (string.IsNullOrEmpty(text))
            return new PreprocessedText(string.Empty, new Dictionary<string, string>(), false);

        var mergedText   = new Dictionary<string, string>(StringComparer.Ordinal);
        var mergedPinyin = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (enableBuiltInFF14Lexicon)
            ApplyRuleSet(BuiltInFF14Lexicon.Rules, mergedText, mergedPinyin);

        ApplyRuleSet(customRules, mergedText, mergedPinyin);

        var replaced = ApplyTextTrie(text, mergedText, out var changed);
        return new PreprocessedText(replaced, mergedPinyin, changed);
    }

    private static void ApplyRuleSet
    (
        IEnumerable<PronunciationRule> rules,
        Dictionary<string, string>     textRules,
        Dictionary<string, string>     pinyinRules
    )
    {
        foreach (var rule in rules)
        {
            if (!rule.Enabled || string.IsNullOrWhiteSpace(rule.Pattern))
                continue;

            var pattern = rule.Pattern.Trim();

            if (rule.Kind == ReplacementRuleKind.Pinyin)
            {
                if (!string.IsNullOrWhiteSpace(rule.Replacement))
                    pinyinRules[pattern] = rule.Replacement.Trim();
            }
            else
                textRules[pattern] = rule.Replacement;
        }
    }

    private static string ApplyTextTrie
    (
        string                     text,
        Dictionary<string, string> rules,
        out bool                   changed
    )
    {
        changed = false;

        if (rules.Count == 0)
            return text;

        var root = new TrieNode();

        foreach (var (pattern, replacement) in rules)
        {
            var isASCII = IsAllASCIIAlpha(pattern);
            var node    = root;

            foreach (var rawChar in pattern)
            {
                var key = isASCII ?
                              char.ToUpperInvariant(rawChar) :
                              rawChar;

                if (!node.Children.TryGetValue(key, out var next))
                {
                    next               = new TrieNode();
                    node.Children[key] = next;
                }

                node = next;
            }

            node.HasMatch    = true;
            node.Replacement = replacement;
            node.IsASCII     = isASCII;
            node.PatternLen  = pattern.Length;
        }

        StringBuilder? sb    = null;
        var            index = 0;

        while (index < text.Length)
        {
            var       current     = root;
            TrieNode? matchedNode = null;
            var       scan        = index;

            while (scan < text.Length)
            {
                var ch = text[scan];

                if (!current.Children.TryGetValue(ch, out var next))
                {
                    var upper = char.ToUpperInvariant(ch);

                    if (upper == ch || !current.Children.TryGetValue(upper, out next))
                        break;
                }

                current = next;
                scan++;

                if (!current.HasMatch)
                    continue;

                if (current.IsASCII)
                {
                    var leftOk  = index == 0           || !IsASCIIAlpha(text[index - 1]);
                    var rightOk = scan  == text.Length || !IsASCIIAlpha(text[scan]);

                    if (!leftOk || !rightOk)
                        continue;
                }

                matchedNode = current;
            }

            if (matchedNode != null)
            {
                sb ??= new StringBuilder(text.Length);

                if (!changed && index > 0)
                    sb.Append(text, 0, index);

                sb.Append(matchedNode.Replacement);
                index   += matchedNode.PatternLen;
                changed =  true;
            }
            else
            {
                sb?.Append(text[index]);
                index++;
            }
        }

        return sb?.ToString() ?? text;
    }

    private static bool IsASCIIAlpha
    (
        char c
    ) =>
        c is >= 'A' and <= 'Z' or >= 'a' and <= 'z';

    private static bool IsAllASCIIAlpha
    (
        string value
    )
    {
        foreach (var c in value)
        {
            if (!IsASCIIAlpha(c))
                return false;
        }

        return value.Length > 0;
    }

    private sealed class TrieNode
    {
        public Dictionary<char, TrieNode> Children { get; } = new();

        public bool HasMatch { get; set; }

        public string Replacement { get; set; } = string.Empty;

        public bool IsASCII { get; set; }

        public int PatternLen { get; set; }
    }
}
