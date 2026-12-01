using Aion2Meter.Core;
using Xunit;

public class AlertToneTests
{
    [Fact]
    public void There_are_ten_sounds_and_every_one_is_a_wav_that_differs_from_the_others()
    {
        Assert.Equal(10, AlertTone.ToneNames.Length);
        Assert.Equal(AlertTone.ToneNames.Length, AlertTone.ToneNames.Distinct().Count());
        var all = Enumerable.Range(0, AlertTone.ToneNames.Length).Select(i => AlertTone.BuildTone(i, 60)).ToList();
        foreach (var wav in all)
        {
            Assert.True(wav.Length > 2000);
            Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
            Assert.Contains(wav, b => b != 0);                      // not silence
        }
        Assert.Equal(all.Count, all.Select(w => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(w))).Distinct().Count());
    }

    [Fact]
    public void The_first_five_are_the_sounds_the_alerts_had_before_the_choice()
    {
        Assert.Equal(AlertTone.Build(1, 60), AlertTone.BuildTone(0, 60));
        Assert.Equal(AlertTone.BuildShort(60), AlertTone.BuildTone(1, 60));
        Assert.Equal(AlertTone.BuildDingDong(60), AlertTone.BuildTone(2, 60));
        Assert.Equal(AlertTone.BuildRising(60), AlertTone.BuildTone(3, 60));
        Assert.Equal(AlertTone.BuildShort(60, 1568), AlertTone.BuildTone(4, 60));
        Assert.Equal(AlertTone.BuildTone(9, 60), AlertTone.BuildTone(99, 60));   // another number is the last one
    }

    [Fact]
    public void A_louder_volume_makes_a_louder_sound_and_zero_is_silent()
    {
        for (int i = 0; i < AlertTone.ToneNames.Length; i++)
        {
            int Peak(byte[] wav) { int p = 0; for (int k = 44; k + 1 < wav.Length; k += 2) p = Math.Max(p, Math.Abs(BitConverter.ToInt16(wav, k))); return p; }
            Assert.True(Peak(AlertTone.BuildTone(i, 90)) > Peak(AlertTone.BuildTone(i, 30)));
            Assert.Equal(0, Peak(AlertTone.BuildTone(i, 0)));
        }
    }
}
