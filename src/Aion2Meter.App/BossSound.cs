using System.IO;
using System.Media;
using Aion2Meter.Core;

namespace Aion2Meter.App;

/// <summary>Plays one of the app's own alert sounds (<see cref="AlertTone"/>) at the volume set in the settings; every alert has its own sound (settings: "알림음").</summary>
internal static class BossSound
{
    private static SoundPlayer? _player;   // kept until the next play: a SoundPlayer that is collected stops playing

    /// <summary>Plays the sound with this index (<see cref="AlertTone.ToneNames"/>); a sound problem never stops the app.</summary>
    public static void PlayTone(int tone, int volume)
    {
        try
        {
            _player?.Stop();
            _player = new SoundPlayer(new MemoryStream(AlertTone.BuildTone(tone, volume)));
            _player.Play();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException or TimeoutException)
        {
            Log.Write("sound: " + e.Message);
        }
    }
}
