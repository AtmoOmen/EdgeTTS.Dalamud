namespace EdgeTTS.Dalamud.Text;

internal static class BuiltInFF14Lexicon
{
    #region 常量

    public static readonly IReadOnlyList<PronunciationRule> Rules =
    [
        // 通用文本替换（EdgeTTS 与绿豆均生效）
        new() { Pattern = "欧米茄", Replacement  = "欧米加", Kind  = ReplacementRuleKind.Text },
        new() { Pattern = "歐米茄", Replacement  = "歐米加", Kind  = ReplacementRuleKind.Text },
        new() { Pattern = "要塞", Replacement   = "要赛", Kind   = ReplacementRuleKind.Text },
        new() { Pattern = "拾级迷宫", Replacement = "十级迷宫", Kind = ReplacementRuleKind.Text },

        // 绿豆专属 FF14 缩写与术语拼音
        new() { Pattern = "MT", Replacement     = "ai4 mu5 ti4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "ST", Replacement     = "ai4 si5 ti4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "OT", Replacement     = "ou1 ti4", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DPS", Replacement    = "di4 pi4 ai4 si5", Kind  = ReplacementRuleKind.Pinyin },
        new() { Pattern = "AOE", Replacement    = "ei1 ou1 yi4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DOT", Replacement    = "di4 ou1 ti4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "HOT", Replacement    = "ei1 chi5 ou1 ti4", Kind = ReplacementRuleKind.Pinyin },
        new() { Pattern = "CD", Replacement     = "xi1 di4", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "GCD", Replacement    = "ji4 xi1 di4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "LB", Replacement     = "ai4 er5 bi4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "HP", Replacement     = "ei1 chi5 pi4", Kind     = ReplacementRuleKind.Pinyin },
        new() { Pattern = "MP", Replacement     = "ai4 mu5 pi4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "TP", Replacement     = "ti4 pi4", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "KB", Replacement     = "kei1 bi4", Kind         = ReplacementRuleKind.Pinyin },
        new() { Pattern = "KO", Replacement     = "kei1 ou1", Kind         = ReplacementRuleKind.Pinyin },
        new() { Pattern = "GG", Replacement     = "ji4 ji4", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "AFK", Replacement    = "ei1 ai4 fu5 kei1", Kind = ReplacementRuleKind.Pinyin },
        new() { Pattern = "NPC", Replacement    = "en1 pi4 xi1", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "PVP", Replacement    = "pi4 wei4 pi4", Kind     = ReplacementRuleKind.Pinyin },
        new() { Pattern = "PVE", Replacement    = "pi4 wei4 yi4", Kind     = ReplacementRuleKind.Pinyin },
        new() { Pattern = "ACT", Replacement    = "ei1 xi1 ti4", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "EX", Replacement     = "yi4 ai4 ke5", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "BOSS", Replacement   = "bo1 si5", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "BUFF", Replacement   = "ba1 fu5", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DEBUFF", Replacement = "di4 ba1 fu5", Kind      = ReplacementRuleKind.Pinyin },
        new() { Pattern = "TANK", Replacement   = "tan3 ke4", Kind         = ReplacementRuleKind.Pinyin },
        new() { Pattern = "HEAL", Replacement   = "xi1 er5", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "HEALER", Replacement = "nai3 ma1", Kind         = ReplacementRuleKind.Pinyin },
        new() { Pattern = "ADD", Replacement    = "ai4 de5", Kind          = ReplacementRuleKind.Pinyin },
        new() { Pattern = "ADDS", Replacement   = "ai4 de5 si5", Kind      = ReplacementRuleKind.Pinyin },

        // FF14 全职业缩写
        new() { Pattern = "PLD", Replacement = "qi2 shi4", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "WAR", Replacement = "zhan4 shi4", Kind  = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DRK", Replacement = "an4 qi2", Kind     = ReplacementRuleKind.Pinyin },
        new() { Pattern = "GNB", Replacement = "jue2 qiang1", Kind = ReplacementRuleKind.Pinyin },
        new() { Pattern = "WHM", Replacement = "bai2 mo2", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "SCH", Replacement = "xue2 zhe3", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "AST", Replacement = "zhan1 xing1", Kind = ReplacementRuleKind.Pinyin },
        new() { Pattern = "SGE", Replacement = "xian2 zhe3", Kind  = ReplacementRuleKind.Pinyin },
        new() { Pattern = "MNK", Replacement = "wu3 seng1", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DRG", Replacement = "long2 qi2", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "NIN", Replacement = "ren3 zhe3", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "SAM", Replacement = "wu3 shi4", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "RPR", Replacement = "lian2 dao1", Kind  = ReplacementRuleKind.Pinyin },
        new() { Pattern = "VPR", Replacement = "kui2 she2", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "BRD", Replacement = "shi1 ren2", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "MCH", Replacement = "ji1 gong1", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "DNC", Replacement = "wu3 zhe3", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "BLM", Replacement = "hei1 mo2", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "SMN", Replacement = "zhao4 huan4", Kind = ReplacementRuleKind.Pinyin },
        new() { Pattern = "RDM", Replacement = "chi4 mo2", Kind    = ReplacementRuleKind.Pinyin },
        new() { Pattern = "PCT", Replacement = "hua4 jia1", Kind   = ReplacementRuleKind.Pinyin },
        new() { Pattern = "BLU", Replacement = "qing1 mo2", Kind   = ReplacementRuleKind.Pinyin }
    ];

    #endregion
}
