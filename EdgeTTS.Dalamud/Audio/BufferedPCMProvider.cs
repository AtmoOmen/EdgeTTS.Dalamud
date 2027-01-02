using NAudio.Wave;

namespace EdgeTTS.Dalamud.Audio;

internal sealed class BufferedPCMProvider : ISampleProvider
{
    private readonly Lock           syncLock = new();
    private readonly Queue<float[]> queue    = new();
    private readonly int            sentenceGapSamples;

    private float[]? current;
    private int      currentOffset;
    private int      remainingGap;
    private bool     hasOutputAny;
    private bool     isCompleted;
    private float    volume = 1f;

    public BufferedPCMProvider
    (
        int   sampleRate,
        float speedScale = 1f
    )
    {
        WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);

        var clampedSpeed = MathF.Max(0.2f, speedScale);
        sentenceGapSamples = Math.Clamp((int)(sampleRate * 0.16f / clampedSpeed), MIN_GAP_SAMPLES, MAX_GAP_SAMPLES);
    }

    public WaveFormat WaveFormat { get; }

    public void SetVolume
    (
        int value
    ) =>
        Volatile.Write(ref volume, Math.Clamp(value, 0, 100) / 100f);

    public void Enqueue
    (
        float[] samples
    )
    {
        if (samples.Length == 0)
            return;

        lock (syncLock)
        {
            if (isCompleted)
                return;

            queue.Enqueue(samples);
        }
    }

    public void CompleteInput()
    {
        lock (syncLock)
            isCompleted = true;
    }

    public void Clear()
    {
        lock (syncLock)
        {
            queue.Clear();
            current       = null;
            currentOffset = 0;
            remainingGap  = 0;
            isCompleted   = true;
        }
    }

    public int Read
    (
        float[] buffer,
        int     offset,
        int     count
    )
    {
        var gain    = Volatile.Read(ref volume);
        var written = 0;

        while (written < count)
        {
            if (remainingGap > 0)
            {
                var silence = Math.Min(remainingGap, count - written);
                Array.Clear(buffer, offset + written, silence);
                remainingGap -= silence;
                written      += silence;
                continue;
            }

            if (current == null || currentOffset >= current.Length)
            {
                float[]? next;
                bool     completed;

                lock (syncLock)
                {
                    if (queue.Count > 0)
                    {
                        next      = queue.Dequeue();
                        completed = false;
                    }
                    else
                    {
                        next      = null;
                        completed = isCompleted;
                    }
                }

                if (next == null)
                {
                    if (completed)
                        break;

                    Array.Clear(buffer, offset + written, count - written);
                    written = count;
                    break;
                }

                current       = next;
                currentOffset = 0;

                if (hasOutputAny)
                {
                    remainingGap = sentenceGapSamples;
                    continue;
                }

                hasOutputAny = true;
            }

            var available = current.Length - currentOffset;
            var toCopy    = Math.Min(available, count - written);

            for (var i = 0; i < toCopy; i++)
                buffer[offset + written + i] = Math.Clamp(current[currentOffset + i] * gain, -1f, 1f);

            currentOffset += toCopy;
            written       += toCopy;
        }

        return written;
    }

    #region 常量

    private const int MIN_GAP_SAMPLES = 1200;
    private const int MAX_GAP_SAMPLES = 4800;

    #endregion
}
