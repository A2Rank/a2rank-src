using System.IO;
using System.Media;
using System.Reflection;

namespace Aion2Meter.App;

/// <summary>
/// The voice of the party-mark alert: the recordings "일번" ... "영번" (Sounds/mark-1.wav ... mark-10.wav, 16-bit PCM, one format for all) are put one after the other (a short pause between)
/// and played at the chosen volume. False when a recording is missing or not in the shared format, so the caller plays a tone instead.
/// </summary>
internal static class MarkVoice
{
    private static SoundPlayer? _player;   // kept until the next play: a SoundPlayer that is collected stops playing
    private static readonly Dictionary<int, (byte[] Pcm, int Rate, int Channels)> _cache = [];

    private sealed record Clip(byte[] Pcm, int Rate, int Channels);

    private static Clip? Load(int number)
    {
        if (_cache.TryGetValue(number, out var have)) return new Clip(have.Pcm, have.Rate, have.Channels);
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream($"mark-{number}.wav");
        if (stream is null) return null;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var wav = memory.ToArray();
        if (wav.Length < 44 || wav[0] != 'R' || wav[8] != 'W') return null;
        int pos = 12, channels = 0, rate = 0, bits = 0;
        while (pos + 8 <= wav.Length)
        {
            int size = BitConverter.ToInt32(wav, pos + 4);
            string id = System.Text.Encoding.ASCII.GetString(wav, pos, 4);
            if (id == "fmt ") { channels = BitConverter.ToInt16(wav, pos + 10); rate = BitConverter.ToInt32(wav, pos + 12); bits = BitConverter.ToInt16(wav, pos + 22); }
            else if (id == "data")
            {
                if (bits != 16 || channels is < 1 or > 2 || rate <= 0) return null;
                int length = Math.Min(size, wav.Length - pos - 8);
                _cache[number] = (wav.AsSpan(pos + 8, length).ToArray(), rate, channels);
                return new Clip(_cache[number].Pcm, rate, channels);
            }
            pos += 8 + size + (size & 1);
        }
        return null;
    }

    /// <summary>Says the numbers (1..10, 10 being 영번) one after the other.</summary>
    public static bool Play(IReadOnlyList<int> numbers, int volume)
    {
        if (BossSound.Muted?.Invoke() == true) return true;   // silent: true so that no tone is played instead
        try
        {
            var clips = numbers.Select(Load).ToList();
            if (clips.Count == 0 || clips.Any(c => c is null) || clips.Select(c => (c!.Rate, c.Channels)).Distinct().Count() != 1) return false;
            int rate = clips[0]!.Rate, channels = clips[0]!.Channels;
            double gain = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5);
            int gap = rate * channels * 2 * 80 / 1000 / 2 * 2;   // 80 ms of silence (whole samples)
            using var pcm = new MemoryStream();
            for (int i = 0; i < clips.Count; i++)
            {
                if (i > 0) pcm.Write(new byte[gap]);
                var data = clips[i]!.Pcm;
                var scaled = new byte[data.Length - data.Length % 2];
                for (int s = 0; s < scaled.Length; s += 2)
                {
                    short v = (short)Math.Clamp((int)(BitConverter.ToInt16(data, s) * gain), short.MinValue, short.MaxValue);
                    scaled[s] = (byte)v;
                    scaled[s + 1] = (byte)(v >> 8);
                }
                pcm.Write(scaled);
            }
            using var wav = new MemoryStream();
            using (var w = new BinaryWriter(wav, System.Text.Encoding.ASCII, leaveOpen: true))
            {
                w.Write("RIFF"u8); w.Write(36 + (int)pcm.Length); w.Write("WAVEfmt "u8);
                w.Write(16); w.Write((short)1); w.Write((short)channels); w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
                w.Write("data"u8); w.Write((int)pcm.Length); w.Write(pcm.ToArray());
            }
            wav.Position = 0;
            _player?.Stop();
            _player = new SoundPlayer(new MemoryStream(wav.ToArray()));
            _player.Play();
            return true;
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException or ArgumentException)
        {
            Log.Write("mark voice: " + e.Message);
            return false;
        }
    }
}
