namespace LvdouTTS;

public sealed class LvdouModel
{
    public int D { get; private init; }

    public int H { get; private init; }

    public int Enc { get; private init; }

    public int Pit { get; private init; }

    public int Dec { get; private init; }

    public int Dp { get; private init; }

    public int Kh { get; private init; }

    public int Kn { get; private init; }

    public int Kp { get; private init; }

    public int Ke { get; private init; }

    public int Kd { get; private init; }

    public int Bits { get; private init; }

    internal float[] EPh { get; private init; } = [];

    internal float[] ETone { get; private init; } = [];

    internal float[] EBrk { get; private init; } = [];

    internal float[] EPrev { get; private init; } = [];

    internal float[] DurW { get; private init; } = [];

    internal float[] DurB { get; private init; } = [];

    internal float[] PIn { get; private init; } = [];

    internal float[] PPos { get; private init; } = [];

    internal float[] POut { get; private init; } = [];

    internal float[] Pb { get; private init; } = [];

    internal float[] DPos { get; private init; } = [];

    internal float[] Out { get; private init; } = [];

    internal float[] OutB { get; private init; } = [];

    internal float[] Phase { get; private init; } = [];

    internal float[] NMod { get; private init; } = [];

    internal ConvBlock[] Blocks { get; private init; } = [];

    internal float[] FftCos { get; private init; } = [];

    internal float[] FftSin { get; private init; } = [];

    internal ushort[] FftRev { get; private init; } = [];

    internal int[] InterpIdxH { get; private init; } = [];

    internal float[] InterpWeightH { get; private init; } = [];

    internal int[] InterpIdxN { get; private init; } = [];

    internal float[] InterpWeightN { get; private init; } = [];

    internal float[] GlobalPhase { get; private init; } = [];

    internal float[] PhaseBasis { get; private init; } = [];

    internal float[] Window { get; private init; } = [];

    public static LvdouModel LoadFromEmbeddedResource()
    {
        using var stream = typeof(LvdouModel).Assembly.GetManifestResourceStream(EMBEDDED_MODEL_NAME);

        if (stream == null)
            throw new FileNotFoundException($"未找到内嵌模型资源: {EMBEDDED_MODEL_NAME}");

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Load(memory.ToArray());
    }

    public static LvdouModel Load
    (
        ReadOnlySpan<byte> data
    )
    {
        if (data.Length < 24         ||
            data[0]     != (byte)'L' ||
            data[1]     != (byte)'V' ||
            data[2]     != (byte)'D' ||
            data[3]     != (byte)'2')
            throw new InvalidDataException("无效的 LVD2 模型文件头");

        int d    = data[4];
        int h    = data[5];
        int enc  = data[6];
        int pit  = data[7];
        int dec  = data[8];
        int dp   = data[9];
        int kh   = data[10];
        int kn   = data[11];
        int kp   = data[12];
        int ke   = data[13];
        int kd   = data[14];
        int bits = data[15];

        var blockCount = enc + pit + dec;

        if (blockCount > MAX_BLOCKS || d <= 0 || h <= 0 || dp <= 0 || bits <= 0)
            throw new InvalidDataException("LVD2 模型超参超出范围");

        var decoder   = new ArithmeticDecoder(data[16..]);
        var totalBand = kh + kn + kp;

        var ePh   = ReadTensor(ref decoder, VOCAB,     d,         MaxBits(5, bits));
        var eTone = ReadTensor(ref decoder, NTONE,     d,         MaxBits(6, bits));
        var eBrk  = ReadTensor(ref decoder, NBRK,      d,         MaxBits(6, bits));
        var ePrev = ReadTensor(ref decoder, NBRK,      d,         MaxBits(6, bits));
        var durW  = ReadTensor(ref decoder, 1,         d,         MaxBits(8, bits));
        var durB  = ReadTensor(ref decoder, 1,         1,         8);
        var pIn   = ReadTensor(ref decoder, dp,        d,         bits);
        var pPos  = ReadTensor(ref decoder, dp,        4,         MaxBits(6, bits));
        var pOut  = ReadTensor(ref decoder, 1,         dp,        MaxBits(8, bits));
        var pB    = ReadTensor(ref decoder, 1,         1,         8);
        var dPos  = ReadTensor(ref decoder, d,         5,         MaxBits(6, bits));
        var outW  = ReadTensor(ref decoder, totalBand, d,         MaxBits(6, bits));
        var outB  = ReadTensor(ref decoder, 1,         totalBand, 8);

        var blocks = new ConvBlock[blockCount];

        for (var i = 0; i < blockCount; i++)
        {
            var isPit = i >= enc && i < enc + pit;
            var blockD = isPit ?
                             dp :
                             d;
            var blockH = isPit ?
                             2 * dp :
                             h;
            var kernel = i < enc ?
                             ke :
                             kd;

            blocks[i] = new ConvBlock
            {
                Dw = ReadTensor(ref decoder, blockD, kernel, MaxBits(5, bits)),
                W1 = ReadTensor(ref decoder, blockH, blockD, bits),
                W2 = ReadTensor(ref decoder, blockD, blockH, bits),
                G  = ReadTensor(ref decoder, 1,      blockD, 8),
                B  = ReadTensor(ref decoder, 1,      blockD, 8),
                B1 = ReadTensor(ref decoder, 1,      blockH, 8)
            };
        }

        var phase = ReadTensor(ref decoder, 1, 16, 8);
        var nMod  = ReadTensor(ref decoder, 1, 2,  8);

        var fftTable = BuildFFTTables();
        var (interpIdxH, interpWeightH) = BuildMelInterpTable(kh);
        var (interpIdxN, interpWeightN) = BuildMelInterpTable(kn);
        var (globalPhase, phaseBasis)   = BuildPhaseTables(phase, kp);
        var window = BuildWindow();

        return new LvdouModel
        {
            D             = d,
            H             = h,
            Enc           = enc,
            Pit           = pit,
            Dec           = dec,
            Dp            = dp,
            Kh            = kh,
            Kn            = kn,
            Kp            = kp,
            Ke            = ke,
            Kd            = kd,
            Bits          = bits,
            EPh           = ePh,
            ETone         = eTone,
            EBrk          = eBrk,
            EPrev         = ePrev,
            DurW          = durW,
            DurB          = durB,
            PIn           = pIn,
            PPos          = pPos,
            POut          = pOut,
            Pb            = pB,
            DPos          = dPos,
            Out           = outW,
            OutB          = outB,
            Phase         = phase,
            NMod          = nMod,
            Blocks        = blocks,
            FftCos        = fftTable.Cos,
            FftSin        = fftTable.Sin,
            FftRev        = fftTable.Rev,
            InterpIdxH    = interpIdxH,
            InterpWeightH = interpWeightH,
            InterpIdxN    = interpIdxN,
            InterpWeightN = interpWeightN,
            GlobalPhase   = globalPhase,
            PhaseBasis    = phaseBasis,
            Window        = window
        };
    }

    private static int MaxBits
    (
        int a,
        int b
    ) =>
        a > b ?
            a :
            b;

    private static float[] ReadTensor
    (
        ref ArithmeticDecoder decoder,
        int                   rows,
        int                   cols,
        int                   bits
    )
    {
        var weights    = new float[rows * cols];
        var itemCoder  = new IntCoder();
        var scaleCoder = new IntCoder();
        var maxQuant   = (1 << (bits - 1)) - 1;
        var exponent   = -40;

        for (var r = 0; r < rows; r++)
        {
            exponent += scaleCoder.Decode(ref decoder, 255);
            var step      = (float)Math.Exp(exponent * 0.125 * LN2);
            var rowOffset = r * cols;

            for (var c = 0; c < cols; c++)
                weights[rowOffset + c] = step * itemCoder.Decode(ref decoder, maxQuant);
        }

        return weights;
    }

    private static FFTTable BuildFFTTables()
    {
        const int HALF = FFT_SIZE / 2;
        var       cos  = new float[HALF];
        var       sin  = new float[HALF];
        var       rev  = new ushort[FFT_SIZE];

        for (var i = 0; i < HALF; i++)
        {
            var angle = 2.0 * Math.PI * i / FFT_SIZE;
            cos[i] = (float)Math.Cos(angle);
            sin[i] = (float)-Math.Sin(angle);
        }

        for (var i = 0; i < FFT_SIZE; i++)
        {
            var r = 0;

            for (var b = 0; b < 10; b++)
                r |= ((i >> b) & 1) << (9 - b);

            rev[i] = (ushort)r;
        }

        return new FFTTable(cos, sin, rev);
    }

    private readonly record struct FFTTable
    (
        float[]  Cos,
        float[]  Sin,
        ushort[] Rev
    );

    private static (int[] Indices, float[] Weights) BuildMelInterpTable
    (
        int bands
    )
    {
        var indices = new int[BINS];
        var weights = new float[BINS];
        var top     = 2595.0 * Math.Log10(1.0 + (SAMPLE_RATE / 1400.0));
        var i       = 1;

        for (var b = 0; b < BINS; b++)
        {
            var freq = (double)b * SAMPLE_RATE / FFT_SIZE;

            while (i < bands - 1 && MelToHz(i, bands, top) <= freq)
                i++;

            var low  = MelToHz(i - 1, bands, top);
            var high = MelToHz(i,     bands, top);
            var a    = (freq - low) / (high - low);

            indices[b] = i - 1;
            weights[b] = (float)Math.Clamp(a, 0.0, 1.0);
        }

        return (indices, weights);
    }

    private static double MelToHz
    (
        int    index,
        int    bands,
        double top
    ) =>
        700.0 * (Math.Pow(10.0, top * index / (bands - 1) / 2595.0) - 1.0);

    private static (float[] GlobalPhase, float[] PhaseBasis) BuildPhaseTables
    (
        float[] phase,
        int     kp
    )
    {
        var          globalPhase = new float[BINS];
        var          phaseBasis  = new float[kp * BINS];
        const double HALF        = FFT_SIZE / 2.0;

        for (var b = 0; b < BINS; b++)
        {
            var sum = 0.0;

            for (var q = 1; q <= 16; q++)
                sum += phase[q - 1] * Math.Sin(q * Math.PI * b / HALF) / (1.0 + (q / 4.0));

            globalPhase[b] = (float)sum;
        }

        for (var q = 1; q <= kp; q++)
        {
            var offset = (q - 1) * BINS;
            var denom  = 1.0 + (q / 4.0);

            for (var b = 0; b < BINS; b++)
                phaseBasis[offset + b] = (float)(Math.Sin(q * Math.PI * b / HALF) / denom);
        }

        return (globalPhase, phaseBasis);
    }

    private static float[] BuildWindow()
    {
        var window = new float[WIN];

        for (var i = 0; i < WIN; i++)
            window[i] = (float)(0.25 - (0.25 * Math.Cos(2.0 * Math.PI * i / WIN)));

        return window;
    }

    internal sealed class ConvBlock
    {
        public float[] Dw { get; init; } = [];

        public float[] W1 { get; init; } = [];

        public float[] W2 { get; init; } = [];

        public float[] G { get; init; } = [];

        public float[] B { get; init; } = [];

        public float[] B1 { get; init; } = [];
    }

    private struct BitProb()
    {
        public ushort P = 32768;
        public ushort N;
    }

    private ref struct ArithmeticDecoder
    {
        private readonly ReadOnlySpan<byte> buffer;
        private          int                position;
        private          uint               range = 0xFFFFFFFFu;
        private          uint               code;

        public ArithmeticDecoder
        (
            ReadOnlySpan<byte> data
        )
        {
            buffer = data;

            for (var i = 0; i < 4; i++)
                code = (code << 8) | NextByte();
        }

        private byte NextByte() =>
            position < buffer.Length ?
                buffer[position++] :
                (byte)0;

        public int DecodeBit
        (
            uint p0
        )
        {
            var bound = (range >> 16) * p0;
            int r;

            if (code < bound)
            {
                range = bound;
                r     = 0;
            }
            else
            {
                code  -= bound;
                range -= bound;
                r     =  1;
            }

            while (range < 1u << 24)
            {
                range <<= 8;
                code  =   (code << 8) | NextByte();
            }

            return r;
        }

        public int DecodeBit
        (
            ref BitProb prob
        )
        {
            var r = DecodeBit(prob.P);
            int p = prob.P;
            var d = prob.N + 2;

            p += r != 0 ?
                     -(p / d) :
                     (65536 - p) / d;
            prob.P = (ushort)Math.Clamp(p, 64, 65472);

            if (prob.N < 254)
                prob.N++;

            return r;
        }
    }

    private sealed class IntCoder
    {
        private          BitProb   zero  = new();
        private          BitProb   sign  = new();
        private readonly BitProb[] unary = CreateBitProbs(16);

        private static BitProb[] CreateBitProbs
        (
            int count
        )
        {
            var result = new BitProb[count];

            for (var i = 0; i < count; i++)
                result[i] = new BitProb();

            return result;
        }

        public int Decode
        (
            ref ArithmeticDecoder decoder,
            int                   maxAbs
        )
        {
            if (decoder.DecodeBit(ref zero) == 0)
                return 0;

            var negative = decoder.DecodeBit(ref sign);
            var mag      = 1;

            if (maxAbs <= 15)
            {
                while (mag < maxAbs && decoder.DecodeBit(ref unary[mag]) != 0)
                    mag++;
            }
            else
            {
                var k = 0;

                while (k < 8 && decoder.DecodeBit(ref unary[k]) != 0)
                    k++;

                for (var i = 0; i < k; i++)
                    mag = (mag << 1) | decoder.DecodeBit(32768u);
            }

            return negative != 0 ?
                       -mag :
                       mag;
        }
    }

    #region 常量

    internal const int SAMPLE_RATE = 24000;
    internal const int HOP         = 256;
    internal const int SUB         = 128;
    internal const int WIN         = 512;
    internal const int FFT_SIZE    = 1024;
    internal const int BINS        = (FFT_SIZE / 2) + 1;
    internal const int VOCAB       = 67;
    internal const int NBRK        = 6;
    internal const int NTONE       = 6;

    private const int    MAX_BLOCKS          = 32;
    private const double LN2                 = 0.6931471805599453;
    private const string EMBEDDED_MODEL_NAME = "LvdouTTS.lvdou-89kb.lvd";

    #endregion
}
