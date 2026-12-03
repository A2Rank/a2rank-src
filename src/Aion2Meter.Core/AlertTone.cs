using System.Text;

namespace Aion2Meter.Core;

/// <summary>The app's own alert sound as a WAV made in memory (no sound file, no Windows system sound).</summary>
public static class AlertTone
{
    private const int Rate = 44100;

    /// <summary>A tone number from here on is a sound the user added (<c>CustomBase</c> + its id); below, an index of <see cref="ToneNames"/>.</summary>
    public const int CustomBase = 100;

    /// <summary>The sounds every alert can be given (the index is what the settings keep): the first five are the ones the alerts had before there was a choice.</summary>
    public static readonly string[] ToneNames = ["차임", "짧은 음", "띵동", "띠링", "높은 짧은 음", "낮은 짧은 음", "삐삐", "삐삐삐", "내려오는 차임", "경고음"];

    /// <summary>The sound with this index (0 to <see cref="ToneNames"/> length - 1; another number is the last one) at <paramref name="volume"/> 0..100.</summary>
    public static byte[] BuildTone(int tone, int volume = 60) => Math.Clamp(tone, 0, ToneNames.Length - 1) switch
    {
        0 => Build(1, volume),
        1 => BuildShort(volume),
        2 => BuildDingDong(volume),
        3 => BuildRising(volume),
        4 => BuildShort(volume, 1568),
        5 => BuildShort(volume, 659.3),
        6 => BuildBeeps(2, volume),
        7 => BuildBeeps(3, volume),
        8 => BuildDescending(volume),
        _ => BuildWarning(volume),
    };

    /// <summary>Quick dry beeps (1000 Hz, 0.07 s each).</summary>
    public static byte[] BuildBeeps(int count, int volume = 60)
    {
        const double on = 0.07, gap = 0.07;
        var samples = new short[(int)((count * on + (count - 1) * gap + 0.03) * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int n = 0; n < count; n++)
        {
            int first = (int)(n * (on + gap) * Rate), length = (int)(on * Rate);
            for (int i = 0; i < length && first + i < samples.Length; i++)
            {
                double x = (double)i / Rate;
                double envelope = Math.Min(1, Math.Min(x / 0.004, (on - x) / 0.004));
                double wave = Math.Sin(2 * Math.PI * 1000 * x) + 0.25 * Math.Sin(2 * Math.PI * 3000 * x);
                samples[first + i] = (short)Math.Clamp((int)(wave * envelope * 11000 * gain), short.MinValue, short.MaxValue);
            }
        }
        return Wav(samples);
    }

    /// <summary>The chime the other way round (G6, E6, C6).</summary>
    public static byte[] BuildDescending(int volume = 60)
    {
        double[] notes = [1568.0, 1318.5, 1046.5];
        const double noteStart = 0.15, noteLength = 0.45;
        var samples = new short[(int)((noteStart * 2 + noteLength + 0.05) * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int n = 0; n < notes.Length; n++)
        {
            int first = (int)(n * noteStart * Rate), count = (int)(noteLength * Rate);
            for (int i = 0; i < count && first + i < samples.Length; i++)
            {
                double x = (double)i / Rate;
                double envelope = Math.Min(1, x / 0.005) * Math.Exp(-x * 6.5);
                double wave = Math.Sin(2 * Math.PI * notes[n] * x) + 0.3 * Math.Sin(2 * Math.PI * notes[n] * 2 * x);
                int value = samples[first + i] + (int)(wave * envelope * 13000 * gain);
                samples[first + i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
            }
        }
        return Wav(samples);
    }

    /// <summary>Two low, hard pulses (392 Hz with odd overtones, like a square wave): the one that cannot be missed.</summary>
    public static byte[] BuildWarning(int volume = 60)
    {
        const double on = 0.16, gap = 0.1;
        var samples = new short[(int)((on * 2 + gap + 0.03) * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int n = 0; n < 2; n++)
        {
            int first = (int)(n * (on + gap) * Rate), length = (int)(on * Rate);
            for (int i = 0; i < length && first + i < samples.Length; i++)
            {
                double x = (double)i / Rate;
                double envelope = Math.Min(1, Math.Min(x / 0.006, (on - x) / 0.012));
                double wave = Math.Sin(2 * Math.PI * 392 * x) + Math.Sin(2 * Math.PI * 392 * 3 * x) / 3 + Math.Sin(2 * Math.PI * 392 * 5 * x) / 5;
                samples[first + i] = (short)Math.Clamp((int)(wave * envelope * 9000 * gain), short.MinValue, short.MaxValue);
            }
        }
        return Wav(samples);
    }

    /// <summary>A very short single note (about 0.15 s, E6, quick decay) for the target alert; <paramref name="volume"/> is 0..100.</summary>
    public static byte[] BuildShort(int volume = 60, double frequency = 1318.5)
    {
        var samples = new short[(int)(0.2 * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int i = 0; i < samples.Length; i++)
        {
            double x = (double)i / Rate;
            double envelope = Math.Min(1, x / 0.004) * Math.Exp(-x * 22);
            double wave = Math.Sin(2 * Math.PI * frequency * x) + 0.3 * Math.Sin(2 * Math.PI * frequency * 2 * x);
            samples[i] = (short)Math.Clamp((int)(wave * envelope * 14000 * gain), short.MinValue, short.MaxValue);
        }
        return Wav(samples);
    }

    /// <summary>
    /// A short "띵동" for the debuff alert (about 0.7 s): a high bell note (E6) and a lower one (B5) right after it, each with a ringing decay and a bit of the inharmonic overtone of a bell.
    /// It differs from the target alert (one short note) and from the boss chime (three rising notes); <paramref name="volume"/> is 0..100.
    /// </summary>
    public static byte[] BuildDingDong(int volume = 60)
    {
        double[] notes = [1318.5, 987.8];
        const double noteStart = 0.24, noteLength = 0.45, total = 0.72;
        var samples = new short[(int)(total * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int n = 0; n < notes.Length; n++)
        {
            int first = (int)(n * noteStart * Rate), count = (int)(noteLength * Rate);
            for (int i = 0; i < count && first + i < samples.Length; i++)
            {
                double x = (double)i / Rate;
                double envelope = Math.Min(1, x / 0.004) * Math.Exp(-x * 9);                       // sharp attack, short ring
                double wave = Math.Sin(2 * Math.PI * notes[n] * x) + 0.35 * Math.Sin(2 * Math.PI * notes[n] * 2.76 * x) + 0.2 * Math.Sin(2 * Math.PI * notes[n] * 4 * x);
                int value = samples[first + i] + (int)(wave * envelope * 11000 * gain);
                samples[first + i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
            }
        }
        return Wav(samples);
    }

    /// <summary>
    /// A short "띠링" for the debuff alert of the one I aim at (about 0.5 s): two bell notes going up (C6, then G6, quicker than the 띵동 which goes down), so that the two are told apart by ear;
    /// <paramref name="volume"/> is 0..100.
    /// </summary>
    public static byte[] BuildRising(int volume = 60)
    {
        double[] notes = [1046.5, 1568.0];
        const double noteStart = 0.14, noteLength = 0.38, total = 0.52;
        var samples = new short[(int)(total * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
        for (int n = 0; n < notes.Length; n++)
        {
            int first = (int)(n * noteStart * Rate), count = (int)(noteLength * Rate);
            for (int i = 0; i < count && first + i < samples.Length; i++)
            {
                double x = (double)i / Rate;
                double envelope = Math.Min(1, x / 0.003) * Math.Exp(-x * 11);
                double wave = Math.Sin(2 * Math.PI * notes[n] * x) + 0.3 * Math.Sin(2 * Math.PI * notes[n] * 2 * x);
                int value = samples[first + i] + (int)(wave * envelope * 12000 * gain);
                samples[first + i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
            }
        }
        return Wav(samples);
    }

    /// <summary>16-bit mono WAV: C6, E6, G6 one after the other with a bell-like decay, repeated <paramref name="times"/> times; <paramref name="volume"/> is 0..100.</summary>
    public static byte[] Build(int times = 1, int volume = 70)
    {
        double[] notes = [1046.5, 1318.5, 1568.0];
        const double noteStart = 0.16, noteLength = 0.55, chime = 0.16 * 2 + 0.55, gap = 0.35;
        times = Math.Clamp(times, 1, 5);
        double total = times * chime + (times - 1) * gap + 0.1;
        var samples = new short[(int)(total * Rate)];
        double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);   // a little softer than linear at the low end
        for (int t = 0; t < times; t++)
        {
            double offset = t * (chime + gap);
            for (int n = 0; n < notes.Length; n++)
            {
                int first = (int)((offset + n * noteStart) * Rate), count = (int)(noteLength * Rate);
                for (int i = 0; i < count && first + i < samples.Length; i++)
                {
                    double x = (double)i / Rate;
                    double envelope = Math.Min(1, x / 0.006) * Math.Exp(-x * 5.5);          // quick attack, ringing decay
                    double wave = Math.Sin(2 * Math.PI * notes[n] * x) + 0.3 * Math.Sin(2 * Math.PI * notes[n] * 2 * x);
                    int value = samples[first + i] + (int)(wave * envelope * 14000 * gain);
                    samples[first + i] = (short)Math.Clamp(value, short.MinValue, short.MaxValue);
                }
            }
        }
        return Wav(samples);
    }

    private static byte[] Wav(short[] samples)
    {
        using var stream = new MemoryStream();
        using (var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            int bytes = samples.Length * 2;
            w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(bytes);
            foreach (var s in samples) w.Write(s);
        }
        return stream.ToArray();
    }
}
