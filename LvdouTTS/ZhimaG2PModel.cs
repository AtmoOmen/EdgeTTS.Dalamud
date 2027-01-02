namespace LvdouTTS;

internal sealed class ZhimaG2PModel
{
    private readonly uint[]   codePoints;
    private readonly uint[]   override2Keys;
    private readonly uint[]   override3Keys;
    private readonly byte[]   override3Values;
    private readonly byte[]   candidateCounts;
    private readonly int[]    candidateOffsets;
    private readonly ushort[] candidatePinyins;
    private readonly byte[]   candidateTones;
    private readonly uint     hashMask;

    private ZhimaG2PModel
    (
        uint[]   codePoints,
        uint[]   override2Keys,
        uint[]   override3Keys,
        byte[]   override3Values,
        byte[]   candidateCounts,
        int[]    candidateOffsets,
        ushort[] candidatePinyins,
        byte[]   candidateTones,
        uint     hashMask
    )
    {
        this.codePoints       = codePoints;
        this.override2Keys    = override2Keys;
        this.override3Keys    = override3Keys;
        this.override3Values  = override3Values;
        this.candidateCounts  = candidateCounts;
        this.candidateOffsets = candidateOffsets;
        this.candidatePinyins = candidatePinyins;
        this.candidateTones   = candidateTones;
        this.hashMask         = hashMask;
    }

    public static ZhimaG2PModel LoadFromEmbeddedResource()
    {
        using var stream = typeof(ZhimaG2PModel).Assembly.GetManifestResourceStream(EMBEDDED_MODEL_NAME);

        if (stream == null)
            throw new FileNotFoundException($"未找到内嵌 G2P 模型资源: {EMBEDDED_MODEL_NAME}");

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Load(memory.ToArray());
    }

    public static ZhimaG2PModel Load
    (
        ReadOnlySpan<byte> data
    )
    {
        if (data.Length < 24         ||
            data[0]     != (byte)'Z' ||
            data[1]     != (byte)'G' ||
            data[2]     != (byte)'2' ||
            data[3] is not ((byte)'U' or (byte)'V'))
            throw new InvalidDataException("无效的 ZG2U/ZG2V 模型文件头");

        var hashMask = data[3] == (byte)'V' ?
                           0xFFFFFFu :
                           0xFFFFu;

        var offset = 4;
        var nK     = ReadUInt16LE(data, ref offset);
        var nOv2   = ReadUInt16LE(data, ref offset);
        var nOv3   = ReadUInt16LE(data, ref offset);
        var nGr    = ReadUInt16LE(data, ref offset);
        var kCp    = data[offset++];
        var kOv2   = data[offset++];
        var kOv3   = data[offset++];

        var ncOffset = offset;
        offset += MAX_CANDIDATES;

        var toneOffset = offset;
        offset += TONE_COUNT;

        var pyOffset = offset;
        offset += PINYIN_NIB_LEN;

        var grOffset = offset;
        offset += nGr;

        if (offset > data.Length)
            throw new InvalidDataException("ZG2U 模型数据不完整");

        var ncQuant   = data.Slice(ncOffset,   MAX_CANDIDATES);
        var toneQuant = data.Slice(toneOffset, TONE_COUNT);
        var pyQuant   = data.Slice(pyOffset,   PINYIN_NIB_LEN);
        var grData    = data.Slice(grOffset,   nGr);

        var bitReader = new BitReader(grData);
        var cps       = bitReader.ReadGolombRice(nK,   kCp,  HANZI_BASE_CODEPOINT);
        var ov2Keys   = bitReader.ReadGolombRice(nOv2, kOv2, 0u);
        var ov3Keys   = bitReader.ReadGolombRice(nOv3, kOv3, 0u);
        var ov3Values = new byte[nOv3];

        for (var i = 0; i < nOv3; i++)
            ov3Values[i] = (byte)bitReader.ReadBits(2);

        var ncCDF   = BuildU8CDF(ncQuant,   MAX_CANDIDATES);
        var toneCDF = BuildU8CDF(toneQuant, TONE_COUNT);
        var pyCDF   = BuildNibbleCDF(pyQuant, PINYIN_COUNT);

        var decoder = new ArithmeticDecoder(data[offset..]);
        var counts  = new byte[nK];
        var offsets = new int[nK];
        var total   = 0;

        for (var i = 0; i < nK; i++)
        {
            offsets[i] = total;
            var nc = (byte)(decoder.Decode(ncCDF, MAX_CANDIDATES) + 1);
            counts[i] =  nc;
            total     += nc;
        }

        var pinyins = new ushort[total];
        var tones   = new byte[total];

        for (var i = 0; i < total; i++)
            pinyins[i] = (ushort)decoder.Decode(pyCDF, PINYIN_COUNT);

        for (var i = 0; i < total; i++)
            tones[i] = (byte)(decoder.Decode(toneCDF, TONE_COUNT) + 1);

        return new ZhimaG2PModel(cps, ov2Keys, ov3Keys, ov3Values, counts, offsets, pinyins, tones, hashMask);
    }

    public bool TryLookup
    (
        uint       codePoint,
        uint       prevCodePoint,
        uint       nextCodePoint,
        out string pinyin,
        out int    tone,
        out bool   contextOverridden
    )
    {
        pinyin            = string.Empty;
        tone              = 5;
        contextOverridden = false;

        var index = Array.BinarySearch(codePoints, codePoint);

        if (index < 0)
            return false;

        int count  = candidateCounts[index];
        var chosen = 0;

        if (count > 1)
        {
            Span<uint> hashes =
            [
                ContextHash(3, prevCodePoint, codePoint, nextCodePoint, hashMask),
                ContextHash(2, 0,             codePoint, nextCodePoint, hashMask),
                ContextHash(1, prevCodePoint, codePoint, 0,             hashMask)
            ];

            if (count == 2)
            {
                foreach (var hash in hashes)
                {
                    if (Array.BinarySearch(override2Keys, hash) >= 0)
                    {
                        chosen            = 1;
                        contextOverridden = true;
                        break;
                    }
                }
            }
            else
            {
                foreach (var hash in hashes)
                {
                    var pos = Array.BinarySearch(override3Keys, hash);

                    if (pos >= 0 && override3Values[pos] < count)
                    {
                        chosen            = override3Values[pos];
                        contextOverridden = true;
                        break;
                    }
                }
            }
        }

        var entry = candidateOffsets[index] + chosen;
        var pyID  = candidatePinyins[entry];

        if (pyID >= PINYIN_TABLE.Length)
            return false;

        pinyin = PINYIN_TABLE[pyID];
        tone   = candidateTones[entry];
        return true;
    }

    private static ushort ReadUInt16LE
    (
        ReadOnlySpan<byte> data,
        ref int            offset
    )
    {
        var value = (ushort)(data[offset] | (data[offset + 1] << 8));
        offset += 2;
        return value;
    }

    private static uint ContextHash
    (
        ulong tag,
        uint  prevCodePoint,
        uint  curCodePoint,
        uint  nextCodePoint,
        uint  mask
    )
    {
        unchecked
        {
            var h = (tag                   * 0x9E3779B97F4A7C15UL) +
                    ((prevCodePoint + 1UL) * 0xBF58476D1CE4E5B9UL) +
                    ((curCodePoint  + 1UL) * 0x94D049BB133111EBUL) +
                    ((nextCodePoint + 1UL) * 0x517CC1B727220A95UL);
            h ^= h >> 30;
            h *= 0xBF58476D1CE4E5B9UL;
            h ^= h >> 27;
            h *= 0x94D049BB133111EBUL;
            h ^= h >> 31;
            return (uint)(h & mask);
        }
    }

    private static long[] BuildCDFFromWeights
    (
        ReadOnlySpan<double> weights,
        int                  count
    )
    {
        var total = 0.0;

        for (var i = 0; i < count; i++)
            total += weights[i];

        var sum  = 0L;
        var best = 0;
        var freq = new long[count];

        for (var i = 0; i < count; i++)
        {
            var prob = total > 0.0 ?
                           weights[i] / total :
                           1.0        / count;
            var quantized = (long)Math.Round(prob * (CDF_TOTAL - count), MidpointRounding.AwayFromZero);

            if (quantized < 1)
                quantized = 1;

            freq[i] =  quantized;
            sum     += quantized;

            if (quantized > freq[best])
                best = i;
        }

        freq[best] += CDF_TOTAL - sum;

        if (freq[best] < 1)
        {
            sum  = 0;
            best = 0;

            for (var i = 0; i < count; i++)
            {
                if (freq[i] < 1)
                    freq[i] = 1;

                sum += freq[i];

                if (freq[i] > freq[best])
                    best = i;
            }

            freq[best] += CDF_TOTAL - sum;
        }

        var cdf = new long[count + 1];

        for (var i = 0; i < count; i++)
            cdf[i + 1] = cdf[i] + freq[i];

        return cdf;
    }

    private static long[] BuildU8CDF
    (
        ReadOnlySpan<byte> quantized,
        int                count
    )
    {
        Span<double> weights = stackalloc double[count];

        for (var i = 0; i < count; i++)
        {
            double value = quantized[i];
            weights[i] = value * value;
        }

        return BuildCDFFromWeights(weights, count);
    }

    private static long[] BuildNibbleCDF
    (
        ReadOnlySpan<byte> quantized,
        int                count
    )
    {
        var weights = new double[count];

        for (var i = 0; i < count; i++)
        {
            var raw = quantized[i >> 1];
            var value = (i & 1) != 0 ?
                            (raw >> 4) & 0x0F :
                            raw        & 0x0F;

            if (value < 1)
                value = 1;

            weights[i] = Math.Pow(value, 2.2);
        }

        return BuildCDFFromWeights(weights, count);
    }

    private ref struct BitReader
    {
        private readonly ReadOnlySpan<byte> data;
        private readonly int                totalBits;
        private          int                bitIndex;

        public BitReader
        (
            ReadOnlySpan<byte> data
        )
        {
            this.data = data;
            totalBits = data.Length * 8;
        }

        public int ReadBit()
        {
            if (bitIndex >= totalBits)
                return 0;

            var bit = (data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1;
            bitIndex++;
            return bit;
        }

        public uint ReadBits
        (
            int count
        )
        {
            var value = 0u;

            for (var i = 0; i < count; i++)
                value = (value << 1) | (uint)ReadBit();

            return value;
        }

        public uint[] ReadGolombRice
        (
            int  count,
            int  k,
            uint baseValue
        )
        {
            var output = new uint[count];
            var prev   = unchecked(baseValue - 1u);

            for (var i = 0; i < count; i++)
            {
                var q = 0u;

                while (ReadBit() == 1)
                    q++;

                var r = ReadBits(k);
                prev      = unchecked(prev + 1u + ((q << k) | r));
                output[i] = prev;
            }

            return output;
        }
    }

    private ref struct ArithmeticDecoder
    {
        private readonly ReadOnlySpan<byte> data;
        private readonly int                totalBits;
        private          int                bitIndex;
        private          long               low;
        private          long               high;
        private          long               value;

        public ArithmeticDecoder
        (
            ReadOnlySpan<byte> data
        )
        {
            this.data = data;
            totalBits = data.Length * 8;
            low       = 0;
            high      = (1L << 30) - 1;
            value     = 0;

            for (var i = 0; i < 30; i++)
                value = (value << 1) | (uint)NextBit();
        }

        private int NextBit()
        {
            if (bitIndex >= totalBits)
                return 0;

            var bit = (data[bitIndex >> 3] >> (7 - (bitIndex & 7))) & 1;
            bitIndex++;
            return bit;
        }

        public int Decode
        (
            long[] cdf,
            int    count
        )
        {
            var range  = high - low + 1;
            var scaled = (((value - low + 1) * CDF_TOTAL) - 1) / range;
            var left   = 0;
            var right  = count - 1;

            while (left < right)
            {
                var mid = (left + right + 1) >> 1;

                if (cdf[mid] <= scaled)
                    left = mid;
                else
                    right = mid - 1;
            }

            high =  low + (range * cdf[left + 1] / CDF_TOTAL) - 1;
            low  += range * cdf[left] / CDF_TOTAL;

            while (true)
            {
                if (high < ARITH_HALF)
                {
                    // keep lower half
                }
                else if (low >= ARITH_HALF)
                {
                    value -= ARITH_HALF;
                    low   -= ARITH_HALF;
                    high  -= ARITH_HALF;
                }
                else if (low >= ARITH_QUARTER && high < 3 * ARITH_QUARTER)
                {
                    value -= ARITH_QUARTER;
                    low   -= ARITH_QUARTER;
                    high  -= ARITH_QUARTER;
                }
                else
                    break;

                low   <<= 1;
                high  =   (high  << 1) | 1;
                value =   (value << 1) | (uint)NextBit();
            }

            return left;
        }
    }

    #region 常量

    private const int    PINYIN_COUNT         = 419;
    private const int    PINYIN_NIB_LEN       = (PINYIN_COUNT + 1) >> 1;
    private const int    MAX_CANDIDATES       = 3;
    private const int    TONE_COUNT           = 5;
    private const int    CDF_TOTAL            = 16384;
    private const long   ARITH_HALF           = 1L << 29;
    private const long   ARITH_QUARTER        = 1L << 28;
    private const uint   HANZI_BASE_CODEPOINT = 0x4E00u;
    private const string EMBEDDED_MODEL_NAME  = "LvdouTTS.lvdou-g2p.zg2u";

    private static readonly string[] PINYIN_TABLE =
    [
        "a", "ai", "an", "ang", "ao", "ba", "bai", "ban", "bang", "bao",
        "bei", "ben", "beng", "bi", "bian", "biao", "bie", "bin", "bing", "bo",
        "bu", "ca", "cai", "can", "cang", "cao", "ce", "cen", "ceng", "cha",
        "chai", "chan", "chang", "chao", "che", "chen", "cheng", "chi", "chong", "chou",
        "chu", "chua", "chuai", "chuan", "chuang", "chui", "chun", "chuo", "ci", "cong",
        "cou", "cu", "cuan", "cui", "cun", "cuo", "da", "dai", "dan", "dang",
        "dao", "de", "dei", "den", "deng", "di", "dia", "dian", "diao", "die",
        "ding", "diu", "dong", "dou", "du", "duan", "dui", "dun", "duo", "e",
        "ei", "en", "eng", "er", "fa", "fan", "fang", "fei", "fen", "feng",
        "fiao", "fo", "fou", "fu", "ga", "gai", "gan", "gang", "gao", "ge",
        "gei", "gen", "geng", "gong", "gou", "gu", "gua", "guai", "guan", "guang",
        "gui", "gun", "guo", "ha", "hai", "han", "hang", "hao", "he", "hei",
        "hen", "heng", "hm", "hng", "hong", "hou", "hu", "hua", "huai", "huan",
        "huang", "hui", "hun", "huo", "ji", "jia", "jian", "jiang", "jiao", "jie",
        "jin", "jing", "jiong", "jiu", "ju", "juan", "jue", "jun", "ka", "kai",
        "kan", "kang", "kao", "ke", "kei", "ken", "keng", "kong", "kou", "ku",
        "kua", "kuai", "kuan", "kuang", "kui", "kun", "kuo", "la", "lai", "lan",
        "lang", "lao", "le", "lei", "len", "leng", "li", "lia", "lian", "liang",
        "liao", "lie", "lin", "ling", "liu", "lo", "long", "lou", "lu", "luan",
        "lun", "luo", "lv", "lve", "m", "ma", "mai", "man", "mang", "mao",
        "me", "mei", "men", "meng", "mi", "mian", "miao", "mie", "min", "ming",
        "miu", "mo", "mou", "mu", "n", "na", "nai", "nan", "nang", "nao",
        "ne", "nei", "nen", "neng", "ng", "ni", "nian", "niang", "niao", "nie",
        "nin", "ning", "niu", "nong", "nou", "nu", "nuan", "nun", "nuo", "nv",
        "nve", "o", "ou", "pa", "pai", "pan", "pang", "pao", "pei", "pen",
        "peng", "pi", "pian", "piao", "pie", "pin", "ping", "po", "pou", "pu",
        "qi", "qia", "qian", "qiang", "qiao", "qie", "qin", "qing", "qiong", "qiu",
        "qu", "quan", "que", "qun", "ran", "rang", "rao", "re", "ren", "reng",
        "ri", "rong", "rou", "ru", "rua", "ruan", "rui", "run", "ruo", "sa",
        "sai", "san", "sang", "sao", "se", "sen", "seng", "sha", "shai", "shan",
        "shang", "shao", "she", "shei", "shen", "sheng", "shi", "shou", "shu", "shua",
        "shuai", "shuan", "shuang", "shui", "shun", "shuo", "si", "song", "sou", "su",
        "suan", "sui", "sun", "suo", "ta", "tai", "tan", "tang", "tao", "te",
        "tei", "teng", "ti", "tian", "tiao", "tie", "ting", "tong", "tou", "tu",
        "tuan", "tui", "tun", "tuo", "wa", "wai", "wan", "wang", "wei", "wen",
        "weng", "wo", "wu", "xi", "xia", "xian", "xiang", "xiao", "xie", "xin",
        "xing", "xiong", "xiu", "xu", "xuan", "xue", "xun", "ya", "yan", "yang",
        "yao", "ye", "yi", "yin", "ying", "yo", "yong", "you", "yu", "yuan",
        "yue", "yun", "za", "zai", "zan", "zang", "zao", "ze", "zei", "zen",
        "zeng", "zha", "zhai", "zhan", "zhang", "zhao", "zhe", "zhei", "zhen", "zheng",
        "zhi", "zhong", "zhou", "zhu", "zhua", "zhuai", "zhuan", "zhuang", "zhui", "zhun",
        "zhuo", "zi", "zong", "zou", "zu", "zuan", "zui", "zun", "zuo"
    ];

    #endregion
}
