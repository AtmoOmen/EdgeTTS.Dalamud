using System.Buffers;
using System.Numerics.Tensors;

namespace LvdouTTS;

public sealed class LvdouSynthesizer
(
    LvdouModel model
)
{
    public IEnumerable<float[]> SynthesizeSentences
    (
        string           text,
        LvdouVoicePreset preset,
        int              userSpeed = 100,
        int              userPitch = 100
    )
    {
        var sentences = LvdouTextFrontend.ConvertToSentencePinyins(text);

        foreach (var pinyin in sentences)
        {
            var pcm = SynthesizeSentence(pinyin, preset, userSpeed, userPitch);

            if (pcm is { Length: > 0 })
                yield return pcm;
        }
    }

    public float[]? SynthesizeSentence
    (
        string            pinyin,
        LvdouVoicePreset  preset,
        int               userSpeed         = 100,
        int               userPitch         = 100,
        uint              seed              = DEFAULT_SEED,
        Action<string>?   logHandler        = null,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(pinyin))
            return null;

        cancellationToken.ThrowIfCancellationRequested();

        var userPitchSemitones = (Math.Clamp(userPitch, 1, 200) - 100) * 0.06f;
        var baseSpeed          = MathF.Max(0.2f, preset.SpeedScale * Math.Clamp(userSpeed, 1, 200) / 100f);
        var first              = RunPipeline(pinyin, baseSpeed, preset, userPitchSemitones, 0f, 1f, seed, logHandler);

        if (first == null)
            return null;

        var pcm = Mixdown(first.H, first.N, preset.CordGain, preset.AirGain);

        if (preset.CrowdCount > 1)
        {
            var crowd = new float[pcm.Length + (int)(LvdouModel.SAMPLE_RATE * 0.3f)];
            AddScaled(crowd, pcm, 0, 1f);

            for (var k = 1; k < preset.CrowdCount; k++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var up    = (Hash01(k) * 2f) - 1f;
                var speed = MathF.Max(0.2f, baseSpeed                                 * (1f + ((Hash01(k + 40) - 0.5f)     * 0.04f)));
                var voice = RunPipeline(pinyin, speed, preset, userPitchSemitones, up * 7f, MathF.Pow(1.2f, up), (uint)((k * 7919) + 1), logHandler);

                if (voice == null)
                    continue;

                var mixed  = Mixdown(voice.H, voice.N, preset.CordGain, preset.AirGain);
                var offset = (int)(Hash01(k + 80) * 0.07f * LvdouModel.SAMPLE_RATE);
                AddScaled(crowd, mixed, offset, 0.75f);
            }

            var norm = 1.5f / MathF.Sqrt(preset.CrowdCount);

            for (var i = 0; i < crowd.Length; i++)
                crowd[i] = MathF.Tanh(crowd[i] * norm);

            pcm = crowd;
        }

        return ApplyPlaceEffect(pcm, preset.PlaceEffect);
    }

    public static bool IsValidSyllable
    (
        string tonelessPinyin
    )
    {
        if (string.IsNullOrWhiteSpace(tonelessPinyin))
            return false;

        var normalized = tonelessPinyin.Trim().ToLowerInvariant().Replace("ü", "v").Replace("u:", "v");
        var isErhua    = normalized.Length > 2 && normalized[^1] == 'r';

        if (isErhua)
            normalized = normalized[..^1];

        return SplitSyllable(normalized, out _, out _);
    }

    private RenderOutput? RunPipeline
    (
        string           pinyin,
        float            speed,
        LvdouVoicePreset preset,
        float            userPitchSemitones,
        float            extraSemitones,
        float            tractMul,
        uint             seed,
        Action<string>?  logHandler
    )
    {
        var job = Plan(pinyin, speed, logHandler);

        if (job == null)
            return null;

        Pitch(job);
        ApplyTuner(job, preset, userPitchSemitones, extraSemitones, tractMul);
        return Render(job, seed);
    }

    private Job? Plan
    (
        string          pinyin,
        float           speed,
        Action<string>? logHandler
    )
    {
        var cap   = (pinyin.Length * 3) + 8;
        var ids   = new int[cap];
        var tones = new int[cap];
        var brk   = new int[cap];

        var length = ParsePinyin(pinyin, ids, tones, brk, logHandler);

        if (length == 0)
            return null;

        var d   = model.D;
        var x   = new float[length * d];
        var tmp = new float[length * d];
        var hid = new float[model.H];

        for (var i = 0; i < length; i++)
        {
            var prevBrk = i > 0 ?
                              brk[i - 1] :
                              4;
            var phOff   = ids[i]   * d;
            var toneOff = tones[i] * d;
            var brkOff  = brk[i]   * d;
            var prevOff = prevBrk  * d;
            var dstOff  = i        * d;

            for (var k = 0; k < d; k++)
                x[dstOff + k] = model.EPh[phOff + k] + model.ETone[toneOff + k] + model.EBrk[brkOff + k] + model.EPrev[prevOff + k];
        }

        for (var l = 0; l < model.Enc; l++)
            RunBlock(model.Blocks[l], x, length, d, model.H, model.Ke, 1 + (l % 3), tmp, hid);

        var len  = new float[length];
        var dur  = new int[length];
        var durW = model.DurW.AsSpan(0, d);
        var durB = model.DurB[0];

        for (var i = 0; i < length; i++)
            len[i] = MathF.Exp(TensorPrimitives.Dot(durW, x.AsSpan(i * d, d)) + durB) - 1f;

        var acc  = 0.0;
        var last = 0;

        for (var i = 0; i < length; i++)
        {
            var v = (double)len[i] / speed;
            acc += v < 1.0 ?
                       1.0 :
                       v;
            var e = (int)Math.Floor(acc + 0.5);
            dur[i] = e - last;
            last   = e;
        }

        return new Job
        {
            Length = length,
            Dur    = dur,
            X      = x
        };
    }

    private void Pitch
    (
        Job job
    )
    {
        var d      = model.D;
        var dp     = model.Dp;
        var tTotal = 0;

        for (var i = 0; i < job.Length; i++)
        {
            if (job.Dur[i] < 1)
                job.Dur[i] = 1;

            tTotal += job.Dur[i];
        }

        var ix    = new int[tTotal];
        var pos   = new float[tTotal * 5];
        var u     = new float[tTotal * dp];
        var tmp   = new float[tTotal * dp];
        var hid   = new float[2      * dp];
        var lf0   = new float[tTotal];
        var net   = new float[tTotal];
        var tract = new float[tTotal];

        var t = 0;

        for (var i = 0; i < job.Length; i++)
        {
            var n = job.Dur[i];

            for (var o = 0; o < n; o++, t++)
            {
                var edge    = Math.Min(o, n - 1 - o);
                var r       = (o + 0.5f) / n;
                var posBase = t          * 5;

                ix[t]            = i;
                pos[posBase]     = r;
                pos[posBase + 1] = 1f - r;
                pos[posBase + 2] = MathF.Log(1f + n) * 0.25f;
                pos[posBase + 3] = Math.Min(edge, 8) / 8f;
            }
        }

        for (var frame = 0; frame < tTotal; frame++)
        {
            var xSpan   = job.X.AsSpan(ix[frame] * d, d);
            var posSpan = pos.AsSpan(frame       * 5, 4);
            var uOff    = frame * dp;

            for (var k = 0; k < dp; k++)
            {
                u[uOff + k] = TensorPrimitives.Dot(model.PIn.AsSpan(k  * d, d), xSpan) +
                              TensorPrimitives.Dot(model.PPos.AsSpan(k * 4, 4), posSpan);
            }
        }

        for (var l = 0; l < model.Pit; l++)
            RunBlock(model.Blocks[model.Enc + l], u, tTotal, dp, 2 * dp, model.Kd, 1 << (l % 3), tmp, hid);

        var pOut = model.POut.AsSpan(0, dp);
        var pB   = model.Pb[0];

        for (var frame = 0; frame < tTotal; frame++)
        {
            var val = TensorPrimitives.Dot(pOut, u.AsSpan(frame * dp, dp)) + pB;
            lf0[frame]   = val;
            net[frame]   = val;
            tract[frame] = 1f;
        }

        job.Frames = tTotal;
        job.Ix     = ix;
        job.Pos    = pos;
        job.Lf0    = lf0;
        job.Net    = net;
        job.Tract  = tract;
    }

    private static void ApplyTuner
    (
        Job              job,
        LvdouVoicePreset preset,
        float            userPitchSemitones,
        float            extraSemitones,
        float            tractMul
    )
    {
        var frames = job.Frames;
        var mean   = 0f;

        for (var t = 0; t < frames; t++)
            mean += job.Lf0[t] / frames;

        var totalShift = preset.PitchSemitones + userPitchSemitones + extraSemitones;
        var tractValue = preset.TractScale * tractMul;

        for (var t = 0; t < frames; t++)
        {
            var sec = t / FPS;
            var wob = preset.ShakeSemitones *
                      (MathF.Sin(sec * 2f * MathF.PI * 8.5f) + (0.4f * MathF.Sin(sec * 2f * MathF.PI * 13.1f)));

            job.Lf0[t]   = Math.Clamp(mean + ((job.Lf0[t] - mean) * preset.PitchRange) + ((totalShift + wob) * SEMI), PITCH_LO, PITCH_HI);
            job.Tract[t] = tractValue;
        }
    }

    private RenderOutput Render
    (
        Job  job,
        uint seed
    )
    {
        var d      = model.D;
        var frames = job.Frames;
        var bands  = model.Kh + model.Kn + model.Kp;

        var pool = ArrayPool<float>.Shared;
        var y    = pool.Rent(frames * d);
        var tmp  = pool.Rent(frames * d);
        var env  = pool.Rent(frames * bands);
        var hid  = new float[model.H];
        var outH = new float[frames * LvdouModel.HOP];
        var outN = new float[frames * LvdouModel.HOP];

        try
        {
            for (var t = 0; t < frames; t++)
                job.Pos[(t * 5) + 4] = job.Net[t] * 2f;

            for (var t = 0; t < frames; t++)
            {
                var xOff    = job.Ix[t] * d;
                var posSpan = job.Pos.AsSpan(t * 5, 5);
                var yOff    = t * d;

                for (var k = 0; k < d; k++)
                    y[yOff + k] = job.X[xOff + k] + TensorPrimitives.Dot(model.DPos.AsSpan(k * 5, 5), posSpan);
            }

            for (var l = 0; l < model.Dec; l++)
                RunBlock(model.Blocks[model.Enc + model.Pit + l], y, frames, d, model.H, model.Kd, 1 << (l % 3), tmp, hid);

            for (var t = 0; t < frames; t++)
            {
                var ySpan  = y.AsSpan(t * d, d);
                var envOff = t * bands;

                for (var k = 0; k < bands; k++)
                    env[envOff + k] = TensorPrimitives.Dot(model.Out.AsSpan(k * d, d), ySpan) + model.OutB[k];
            }

            Vocode(job.Lf0, env, frames, job.Tract, outH, outN, seed);

            return new RenderOutput
            {
                H = outH,
                N = outN
            };
        }
        finally
        {
            pool.Return(y);
            pool.Return(tmp);
            pool.Return(env);
        }
    }

    private void Vocode
    (
        float[] lf0,
        float[] env,
        int     frames,
        float[] tract,
        float[] outH,
        float[] outN,
        uint    seed
    )
    {
        var sampleCount = frames * LvdouModel.HOP;
        var bands       = model.Kh + model.Kn + model.Kp;
        var pool        = ArrayPool<float>.Shared;

        var pul = pool.Rent(sampleCount + LvdouModel.WIN);
        var noi = pool.Rent(sampleCount + LvdouModel.WIN);

        try
        {
            Array.Clear(pul, 0, sampleCount + LvdouModel.WIN);
            Array.Clear(noi, 0, sampleCount + LvdouModel.WIN);

            var f0 = new float[frames + 1];

            for (var t = 0; t < frames; t++)
                f0[t] = 220f * MathF.Exp(lf0[t]);

            f0[frames] = f0[frames - 1];

            var depth = 0.9 / (1.0 + Math.Exp(-(double)model.NMod[0]));
            var off   = (double)model.NMod[1];
            var ph0   = 0.0;
            var rng   = new XorshiftRng(seed);

            for (var t = 0; t < frames; t++)
            {
                double a  = f0[t];
                var    df = f0[t + 1] - a;

                for (var i = 0; i < LvdouModel.HOP; i++)
                {
                    var ph = ph0 + (((a * i) + (df * i * (i - 1) / (2.0 * LvdouModel.HOP))) / LvdouModel.SAMPLE_RATE);
                    ph -= Math.Floor(ph);

                    var h  = 0.48 * LvdouModel.SAMPLE_RATE / (a + (df * i / LvdouModel.HOP));
                    var nh = Math.Floor(h);
                    var d = ph > 0.5 ?
                                ph - 1.0 :
                                ph;
                    var s = 2.0 * Math.Sin(Math.PI * d);
                    var dk = Math.Abs(s) < 1e-4 ?
                                 nh :
                                 (Math.Sin(2.0 * Math.PI * (nh + 0.5) * d) / s) - 0.5;

                    var j = (t * LvdouModel.HOP) + i;
                    pul[j] = (float)((dk + ((h - nh) * Math.Cos(2.0 * Math.PI * (nh + 1.0) * d))) * Math.Sqrt(2.0 / h));
                    noi[j] = (float)(rng.Gauss()                                                  * (1.0 + (depth * Math.Cos((2.0 * Math.PI * ph) + off))));
                }

                ph0 += ((a * LvdouModel.HOP) + (df * (LvdouModel.HOP - 1) / 2.0)) / LvdouModel.SAMPLE_RATE;
                ph0 -= Math.Floor(ph0);
            }

            var ih          = model.InterpIdxH;
            var wh          = model.InterpWeightH;
            var idxN        = model.InterpIdxN;
            var wn          = model.InterpWeightN;
            var globalPhase = model.GlobalPhase;
            var phaseBasis  = model.PhaseBasis;
            var window      = model.Window;
            var kh          = model.Kh;
            var kn          = model.Kn;
            var kp          = model.Kp;

            var lh = new float[LvdouModel.BINS];
            var ln = new float[LvdouModel.BINS];
            var ex = new float[LvdouModel.BINS];
            var fr = new float[bands];
            var re = new float[LvdouModel.FFT_SIZE];
            var im = new float[LvdouModel.FFT_SIZE];
            var xr = new float[LvdouModel.FFT_SIZE];
            var xi = new float[LvdouModel.FFT_SIZE];
            var yr = new float[LvdouModel.FFT_SIZE];
            var yi = new float[LvdouModel.FFT_SIZE];

            Array.Clear(outH, 0, sampleCount);
            Array.Clear(outN, 0, sampleCount);

            for (var m = 0; m <= 2 * frames; m++)
            {
                var i0 = m != 0 ?
                             (m - 1) >> 1 :
                             -1;
                var w = (m & 1) != 0 ?
                            0f :
                            0.5f;
                var a = Math.Clamp(i0, 0, frames - 1);
                var b = Math.Clamp(i0            + 1, 0, frames - 1);

                var envA = a * bands;
                var envB = b * bands;
                var iw   = 1f - w;

                for (var k = 0; k < bands; k++)
                    fr[k] = (env[envA + k] * iw) + (env[envB + k] * w);

                for (var k = 0; k < LvdouModel.BINS; k++)
                {
                    var hIdx = ih[k];
                    var hW   = wh[k];
                    var nIdx = kh + idxN[k];
                    var nW   = wn[k];

                    lh[k] = (fr[hIdx] * (1f - hW)) + (fr[hIdx + 1] * hW);
                    ln[k] = (fr[nIdx] * (1f - nW)) + (fr[nIdx + 1] * nW);
                }

                var alpha = (tract[a] * iw) + (tract[b] * w);

                if (MathF.Abs(alpha - 1f) > 1e-6f)
                {
                    Warp(lh, alpha, ex);
                    Warp(ln, alpha, ex);
                }

                Array.Copy(globalPhase, ex, LvdouModel.BINS);

                for (var q = 0; q < kp; q++)
                {
                    var fp       = fr[kh + kn + q];
                    var basisOff = q * LvdouModel.BINS;

                    for (var k = 0; k < LvdouModel.BINS; k++)
                        ex[k] += fp * phaseBasis[basisOff + k];
                }

                for (var k = 0; k < LvdouModel.FFT_SIZE; k++)
                {
                    var q = k < LvdouModel.BINS ?
                                k :
                                LvdouModel.FFT_SIZE - k;
                    re[k] = lh[q] / LvdouModel.FFT_SIZE;
                    im[k] = ln[q] / LvdouModel.FFT_SIZE;
                }

                RunFft(re, im);

                for (var k = 1; k < LvdouModel.FFT_SIZE / 2; k++)
                {
                    re[k]                       *= 2f;
                    im[k]                       *= 2f;
                    re[LvdouModel.FFT_SIZE - k] =  0f;
                    im[LvdouModel.FFT_SIZE - k] =  0f;
                }

                RunFft(re, im);

                var baseSample = (m * LvdouModel.SUB) - (2 * LvdouModel.SUB);

                for (var i = 0; i < LvdouModel.FFT_SIZE; i++)
                {
                    var j = baseSample + i;

                    if (i < LvdouModel.WIN && j >= 0 && j < sampleCount)
                    {
                        var winVal = window[i];
                        xr[i] = pul[j] * winVal;
                        xi[i] = noi[j] * winVal;
                    }
                    else
                    {
                        xr[i] = 0f;
                        xi[i] = 0f;
                    }
                }

                RunFft(xr, xi);

                for (var k = 0; k < LvdouModel.BINS; k++)
                {
                    var q = (LvdouModel.FFT_SIZE - k) & (LvdouModel.FFT_SIZE - 1);

                    var ph = (0.5f * (im[k] - im[q])) + ex[k];
                    var pn = -0.5f * (re[k] - re[q]);

                    var ar = 0.5f  * (xr[k] + xr[q]);
                    var ai = 0.5f  * (xi[k] - xi[q]);
                    var br = 0.5f  * (xi[k] + xi[q]);
                    var bi = -0.5f * (xr[k] - xr[q]);

                    var gh = MathF.Exp(Math.Clamp(lh[k], -14f, 6f));
                    var gn = MathF.Exp(Math.Clamp(ln[k], -14f, 6f));

                    var hr = gh * MathF.Cos(ph);
                    var hi = gh * MathF.Sin(ph);
                    var nr = gn * MathF.Cos(pn);
                    var ni = gn * MathF.Sin(pn);

                    var hOutR = (ar * hr) - (ai * hi);
                    var hOutI = (ar * hi) + (ai * hr);
                    var nOutR = (br * nr) - (bi * ni);
                    var nOutI = (br * ni) + (bi * nr);

                    if (k is 0 or LvdouModel.FFT_SIZE / 2)
                    {
                        hOutI = 0f;
                        nOutI = 0f;
                    }

                    yr[k] = (hOutR - nOutI)  / LvdouModel.FFT_SIZE;
                    yi[k] = -(hOutI + nOutR) / LvdouModel.FFT_SIZE;

                    if (k is > 0 and < LvdouModel.FFT_SIZE / 2)
                    {
                        var mirror = LvdouModel.FFT_SIZE - k;
                        yr[mirror] = (hOutR              + nOutI) / LvdouModel.FFT_SIZE;
                        yi[mirror] = (hOutI              - nOutR) / LvdouModel.FFT_SIZE;
                    }
                }

                RunFft(yr, yi);

                for (var i = 0; i < LvdouModel.FFT_SIZE; i++)
                {
                    var j = baseSample + i;

                    if (j < 0 || j >= sampleCount)
                        continue;

                    outH[j] += yr[i];
                    outN[j] -= yi[i];
                }
            }
        }
        finally
        {
            pool.Return(pul);
            pool.Return(noi);
        }
    }

    private void RunFft
    (
        float[] re,
        float[] im
    )
    {
        var rev = model.FftRev;
        var cos = model.FftCos;
        var sin = model.FftSin;

        for (var i = 0; i < LvdouModel.FFT_SIZE; i++)
        {
            int j = rev[i];

            if (j <= i)
                continue;

            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }

        for (int len = 1, stride = LvdouModel.FFT_SIZE / 2; len < LvdouModel.FFT_SIZE; len <<= 1, stride >>= 1)
        {
            var step = len * 2;

            for (var i = 0; i < LvdouModel.FFT_SIZE; i += step)
            {
                for (var k = 0; k < len; k++)
                {
                    var twIdx = k * stride;
                    var wr    = cos[twIdx];
                    var wi    = sin[twIdx];
                    var a     = i + k;
                    var b     = a + len;

                    var xr = (re[b] * wr) - (im[b] * wi);
                    var xi = (re[b] * wi) + (im[b] * wr);

                    re[b] =  re[a] - xr;
                    im[b] =  im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
            }
        }
    }

    private static void RunBlock
    (
        LvdouModel.ConvBlock block,
        float[]              x,
        int                  frames,
        int                  d,
        int                  h,
        int                  kernel,
        int                  dilation,
        float[]              tmp,
        float[]              hid
    )
    {
        var halfKernel = kernel / 2;

        for (var t = 0; t < frames; t++)
        {
            var yOff = t * d;
            Array.Clear(tmp, yOff, d);

            for (var j = 0; j < kernel; j++)
            {
                var srcFrame = t + ((j - halfKernel) * dilation);

                if (srcFrame < 0 || srcFrame >= frames)
                    continue;

                var xOff = srcFrame * d;

                for (var c = 0; c < d; c++)
                    tmp[yOff + c] += block.Dw[(c * kernel) + j] * x[xOff + c];
            }

            var energy = 0.0;

            for (var c = 0; c < d; c++)
            {
                var val = tmp[yOff + c];
                energy += (double)val * val;
            }

            var invRms = (float)(1.0 / Math.Sqrt((energy / d) + 1e-5));

            for (var c = 0; c < d; c++)
                tmp[yOff + c] = (tmp[yOff + c] * invRms * block.G[c]) + block.B[c];
        }

        for (var t = 0; t < frames; t++)
        {
            var ySpan = tmp.AsSpan(t * d, d);
            var xOff  = t * d;

            for (var i = 0; i < h; i++)
            {
                var v = TensorPrimitives.Dot(block.W1.AsSpan(i * d, d), ySpan) + block.B1[i];
                hid[i] = v > 0f ?
                             v :
                             0f;
            }

            var hidSpan = hid.AsSpan(0, h);

            for (var c = 0; c < d; c++)
                x[xOff + c] += TensorPrimitives.Dot(block.W2.AsSpan(c * h, h), hidSpan);
        }
    }

    private static void Warp
    (
        float[] x,
        float   alpha,
        float[] tmp
    )
    {
        for (var k = 0; k < LvdouModel.BINS; k++)
        {
            var p = k / alpha;

            if (p > LvdouModel.BINS - 1.001f)
                p = LvdouModel.BINS - 1.001f;

            var i = (int)p;
            var w = p - i;
            tmp[k] = (x[i] * (1f - w)) + (x[i + 1] * w);
        }

        Array.Copy(tmp, x, LvdouModel.BINS);
    }

    private static float[] Mixdown
    (
        float[] h,
        float[] n,
        float   cord,
        float   air
    )
    {
        var y     = new float[h.Length];
        var quiet = 0.6f + (0.4f * Math.Min(1f, cord));
        var max   = 0f;
        var count = y.Length / LvdouModel.HOP;
        var lv    = new float[count];

        for (var i = 0; i < y.Length; i++)
            y[i] = (h[i] * cord) + (n[i] * air);

        for (var f = 0; f < count; f++)
        {
            var start = f * LvdouModel.HOP;
            var sum   = 0f;

            for (var j = start; j < start + LvdouModel.HOP; j++)
                sum += y[j] * y[j];

            var mean = sum / LvdouModel.HOP;
            lv[f] = mean;

            if (mean > max)
                max = mean;
        }

        var threshold = max * 0.01f;
        var activeSum = 0f;
        var activeCnt = 0;

        for (var f = 0; f < count; f++)
        {
            if (lv[f] <= threshold)
                continue;

            activeSum += lv[f];
            activeCnt++;
        }

        var rms = activeCnt > 0 ?
                      MathF.Sqrt(activeSum / activeCnt) :
                      0f;
        var gain = rms > 1e-5f ?
                       0.17f * quiet / rms :
                       0f;

        for (var i = 0; i < y.Length; i++)
            y[i] = MathF.Tanh(y[i] * gain);

        return y;
    }

    private static float[] ApplyPlaceEffect
    (
        float[]          pcm,
        LvdouPlaceEffect effect
    )
    {
        switch (effect)
        {
            case LvdouPlaceEffect.Phone:
            {
                var y = Biquad(pcm, true, 420f);
                y = Biquad(y, true,  420f);
                y = Biquad(y, false, 3000f);
                y = Biquad(y, false, 3000f);

                for (var i = 0; i < y.Length; i++)
                    y[i] = MathF.Tanh(y[i] * 4f) * 0.5f;

                return y;
            }
            case LvdouPlaceEffect.Cave:
            {
                var dry = Pad(pcm, 1.8f);
                var wet = new float[dry.Length];

                ReadOnlySpan<(float Ms, float Gain)> taps =
                [
                    (43.7f, 0.84f),
                    (51.1f, 0.82f),
                    (58.9f, 0.8f),
                    (67.3f, 0.78f)
                ];

                foreach (var (ms, gain) in taps)
                {
                    var comb = Comb(dry, (int)MathF.Round(ms * LvdouModel.SAMPLE_RATE / 1000f), gain, 0.35f);

                    for (var i = 0; i < comb.Length; i++)
                        wet[i] += comb[i] * 0.11f;
                }

                for (var i = dry.Length - 1; i >= 0; i--)
                {
                    var tail = i > 4800 ?
                                   wet[i - 4800] * 0.5f :
                                   0f;
                    dry[i] = MathF.Tanh((dry[i] * 0.7f) + wet[i] + tail);
                }

                return dry;
            }
            case LvdouPlaceEffect.Horn:
            {
                var y = Biquad(pcm, true, 550f);
                y = Biquad(y, false, 3600f);

                for (var i = 0; i < y.Length; i++)
                    y[i] = MathF.Tanh(y[i] * 7f) * 0.42f;

                y = Pad(y, 1.1f);
                var output = (float[])y.Clone();

                ReadOnlySpan<(float Sec, float Gain)> echoes =
                [
                    (0.27f, 0.42f),
                    (0.54f, 0.24f),
                    (0.81f, 0.12f)
                ];

                foreach (var (sec, gain) in echoes)
                {
                    var delay = (int)MathF.Round(sec * LvdouModel.SAMPLE_RATE);

                    for (var i = delay; i < output.Length; i++)
                        output[i] += y[i - delay] * gain;
                }

                return output;
            }
            default:
                return pcm;
        }
    }

    private static float[] Biquad
    (
        float[] x,
        bool    highPass,
        float   frequency,
        float   q = 0.707f
    )
    {
        var w = 2f * MathF.PI * frequency / LvdouModel.SAMPLE_RATE;
        var c = MathF.Cos(w);
        var a = MathF.Sin(w) / 2f / q;
        var k = highPass ?
                    1f + c :
                    1f - c;
        var b0 = k / 2f / (1f + a);
        var b1 = (highPass ?
                      -k :
                      k) /
                 (1f + a);
        var a1 = -2f * c / (1f + a);
        var a2 = (1f           - a) / (1f + a);
        var y  = new float[x.Length];
        var x1 = 0f;
        var x2 = 0f;
        var y1 = 0f;
        var y2 = 0f;

        for (var i = 0; i < x.Length; i++)
        {
            var v = (b0 * x[i]) + (b1 * x1) + (b0 * x2) - (a1 * y1) - (a2 * y2);
            x2   = x1;
            x1   = x[i];
            y2   = y1;
            y1   = v;
            y[i] = v;
        }

        return y;
    }

    private static float[] Comb
    (
        float[] x,
        int     delay,
        float   gain,
        float   damp
    )
    {
        var y  = new float[x.Length];
        var lp = 0f;

        for (var i = 0; i < x.Length; i++)
        {
            var p = i >= delay ?
                        y[i - delay] :
                        0f;
            lp   = (p * (1f - damp)) + (lp * damp);
            y[i] = x[i]              + (lp * gain);
        }

        return y;
    }

    private static float[] Pad
    (
        float[] x,
        float   seconds
    )
    {
        var y = new float[x.Length + (int)MathF.Round(seconds * LvdouModel.SAMPLE_RATE)];
        Array.Copy(x, y, x.Length);
        return y;
    }

    private static void AddScaled
    (
        float[] target,
        float[] source,
        int     offset,
        float   gain
    )
    {
        for (var i = 0; i < source.Length && offset + i < target.Length; i++)
            target[offset + i] += source[i] * gain;
    }

    private static float Hash01
    (
        int i
    )
    {
        var x = Math.Sin((i * 127.1) + 11.7) * 43758.5453;
        return (float)(x - Math.Floor(x));
    }

    private static int ParsePinyin
    (
        string          text,
        int[]           ids,
        int[]           tones,
        int[]           brk,
        Action<string>? logHandler
    )
    {
        var        n     = 0;
        var        start = 0;
        var        endP  = 0;
        var        i     = 0;
        var        len   = text.Length;
        Span<char> buf   = stackalloc char[12];

        Push(ID_BOS, 0, 5);

        while (i < len)
        {
            var c = text[i];

            if (c is '_' or '?' or '!' or ',' or '.' or ';')
            {
                endP = c switch
                {
                    '?' => ID_Q,
                    '!' => ID_EX,
                    _   => 0
                };
                i++;

                if (ids[n - 1] != ID_BOS && ids[n - 1] != ID_PAU)
                {
                    for (var j = start; j < n; j++)
                        brk[j] = 3;

                    Push(ID_PAU, 0, 3);
                }

                continue;
            }

            var k = 0;

            while (i < len)
            {
                c = text[i];

                if (c is >= 'A' and <= 'Z')
                    c = (char)(c + 32);

                if (c is 'ü' or 'Ü')
                    c = 'v';

                if (c == ':' && k > 0 && buf[k - 1] == 'u')
                {
                    buf[k - 1] = 'v';
                    i++;
                    continue;
                }

                if (c is < 'a' or > 'z')
                    break;

                if (k < 11)
                    buf[k++] = c;

                i++;
            }

            if (k == 0)
            {
                i++;
                continue;
            }

            var tone = 5;

            if (i < len && text[i] is >= '1' and <= '5')
            {
                tone = text[i] - '0';
                i++;
            }

            var isErhua = k > 2 && buf[k - 1] == 'r';

            if (isErhua)
                k--;

            var syl = new string(buf[..k]);

            if (!SplitSyllable(syl, out var ini, out var fin))
            {
                logHandler?.Invoke($"跳过无法切分的音节: {syl}");
                continue;
            }

            endP  = 0;
            start = n;

            if (ini >= 0)
                Push(ini, tone, 5);

            Push(fin, tone, 5);

            if (isErhua)
                Push(ID_ER, 5, 5);
        }

        if (n < 2)
            return 0;

        if (ids[n - 1] == ID_PAU)
            n--;

        for (var j = start; j < n; j++)
            brk[j] = 4;

        if (endP != 0)
            Push(endP, 0, 4);

        Push(ID_EOS, 0, 4);
        return n;

        void Push
        (
            int id,
            int tone,
            int boundary
        )
        {
            ids[n]   = id;
            tones[n] = tone;
            brk[n]   = boundary;
            n++;
        }
    }

    private static bool SplitSyllable
    (
        string  syllable,
        out int ini,
        out int fin
    )
    {
        ini = -1;

        foreach (var (key, value) in ZeroInitialMap)
        {
            if (syllable == key)
            {
                fin = FindSymbol(value, 29);
                return fin >= 0;
            }
        }

        var finalPart = syllable;

        for (var pass = 2; pass > 0 && ini < 0; pass--)
        {
            for (var i = 8; i < 29; i++)
            {
                var symbol = Symbols[i];

                if (symbol.Length == pass && syllable.Length > pass && syllable.StartsWith(symbol, StringComparison.Ordinal))
                {
                    ini       = i;
                    finalPart = syllable[pass..];
                    break;
                }
            }
        }

        var firstChar = ini >= 0 ?
                            Symbols[ini][0] :
                            '\0';
        var isJqx     = firstChar is 'j' or 'q' or 'x';
        var isTwoChar = ini >= 0 && Symbols[ini].Length > 1;

        if (isJqx && finalPart.StartsWith('u'))
        {
            finalPart = finalPart switch
            {
                "u"   => "v",
                "ue"  => "ve",
                "uan" => "van",
                "un"  => "vn",
                _     => finalPart
            };
        }

        finalPart = finalPart switch
        {
            "i" when isTwoChar || firstChar == 'r'  => "iy",
            "i" when firstChar is 'z' or 'c' or 's' => "ix",
            _                                       => NormalizeFinal(finalPart)
        };

        fin = FindSymbol(finalPart, 29);
        return fin >= 0;

        static string NormalizeFinal
        (
            string value
        )
        {
            foreach (var (key, mapped) in NormFinalMap)
            {
                if (value == key)
                    return mapped;
            }

            return value;
        }
    }

    private static int FindSymbol
    (
        string symbol,
        int    startIndex
    )
    {
        for (var i = startIndex; i < Symbols.Length; i++)
        {
            if (Symbols[i] == symbol)
                return i;
        }

        return -1;
    }

    private sealed class Job
    {
        public int Length { get; init; }

        public int Frames { get; set; }

        public int[] Dur { get; init; } = [];

        public float[] X { get; init; } = [];

        public int[] Ix { get; set; } = [];

        public float[] Pos { get; set; } = [];

        public float[] Lf0 { get; set; } = [];

        public float[] Net { get; set; } = [];

        public float[] Tract { get; set; } = [];
    }

    private sealed class RenderOutput
    {
        public float[] H { get; init; } = [];

        public float[] N { get; init; } = [];
    }

    private struct XorshiftRng
    (
        uint seed
    )
    {
        private uint  state = seed;
        private float spare;
        private bool  hasSpare;

        private double NextUniform()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state + 0.5) / 4294967296.0;
        }

        public float Gauss()
        {
            if (hasSpare)
            {
                hasSpare = false;
                return spare;
            }

            var r = Math.Sqrt(-2.0 * Math.Log(NextUniform()));
            var a = 2.0          * Math.PI * NextUniform();
            spare    = (float)(r * Math.Sin(a));
            hasSpare = true;
            return (float)(r * Math.Cos(a));
        }
    }

    #region 常量

    private const int ID_BOS = 1;
    private const int ID_EOS = 2;
    private const int ID_PAU = 5;
    private const int ID_Q   = 6;
    private const int ID_EX  = 7;
    private const int ID_ER  = 35;

    private const uint  DEFAULT_SEED = 0x9E3779B9u;
    private const float FPS          = (float)LvdouModel.SAMPLE_RATE / LvdouModel.HOP;
    private const float PITCH_LO     = -1.3862944f;
    private const float PITCH_HI     = 1.5141277f;
    private const float SEMI         = 0.057762265f;

    private static readonly string[] Symbols =
    [
        "<pad>", "<bos>", "<eos>", "<sp>", "<unk>", "_", "?", "!",
        "b", "p", "m", "f", "d", "t", "n", "l", "g", "k", "h", "j", "q", "x",
        "zh", "ch", "sh", "r", "z", "c", "s",
        "a", "o", "e", "i", "u", "v", "er", "ix", "iy",
        "ai", "ei", "ao", "ou", "ia", "ie", "ua", "uo", "ve",
        "iao", "iou", "uai", "uei",
        "an", "en", "in", "vn", "ian", "uan", "van", "uen",
        "ang", "eng", "ing", "ong", "iang", "uang", "iong", "ueng"
    ];

    private static readonly (string Key, string Value)[] ZeroInitialMap =
    [
        ("yi", "i"), ("yin", "in"), ("ying", "ing"), ("ya", "ia"), ("yo", "uo"),
        ("ye", "ie"), ("yai", "ai"), ("yao", "iao"), ("you", "iou"), ("yan", "ian"),
        ("yang", "iang"), ("yong", "iong"), ("wu", "u"), ("wa", "ua"), ("wo", "uo"),
        ("wai", "uai"), ("wei", "uei"), ("wan", "uan"), ("wen", "uen"), ("wang", "uang"),
        ("weng", "ueng"), ("yu", "v"), ("yue", "ve"), ("yuan", "van"), ("yun", "vn"),
        ("ng", "eng"), ("hng", "eng"), ("m", "en"), ("n", "en"), ("hm", "en")
    ];

    private static readonly (string Key, string Value)[] NormFinalMap =
    [
        ("iu", "iou"), ("ui", "uei"), ("un", "uen"), ("ue", "ve"),
        ("io", "uo"), ("ng", "eng"), ("m", "en"), ("n", "en")
    ];

    #endregion
}
