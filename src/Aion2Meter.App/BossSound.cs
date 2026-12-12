using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Aion2Meter.Core;

namespace Aion2Meter.App;

/// <summary>Plays one of the app's own alert sounds (<see cref="AlertTone"/>) at the volume set in the settings; every alert has its own sound (settings: "알림음").</summary>
internal static class BossSound
{
    private static SoundPlayer? _player;   // kept until the next play: a SoundPlayer that is collected stops playing

    /// <summary>True while alerts must stay silent (the meter windows are hidden and the user asked for that): set by the controller.</summary>
    public static Func<bool>? Muted;

    /// <summary>Plays the sound with this index (<see cref="AlertTone.ToneNames"/>); a sound problem never stops the app.</summary>
    public static void PlayTone(int tone, int volume)
    {
        if (Muted?.Invoke() == true) return;
        if (tone >= AlertTone.CustomBase)
        {
            if (PlayCustom(tone - AlertTone.CustomBase, volume)) return;
            tone = 0;   // the file is gone or cannot be played: the first built-in sound
        }
        PlayBuiltIn(tone, volume);
    }

    /// <summary>The file of a sound the user added (by its id), null when there is none: set by the controller.</summary>
    public static Func<int, string?>? CustomFile;

    private static MediaPlayer? _media;
    private static DispatcherTimer? _stop;
    private const double CustomSeconds = 3;   // an alert is short: a longer file is cut after this

    /// <returns>false when there is nothing to play (no such sound, the file is gone, no window system yet).</returns>
    private static bool PlayCustom(int id, int volume)
    {
        var path = CustomFile?.Invoke(id);
        var dispatcher = Application.Current?.Dispatcher;
        if (path is null || !File.Exists(path) || dispatcher is null) return false;
        dispatcher.BeginInvoke(() =>
        {
            try
            {
                _stop?.Stop();
                _media?.Close();
                var player = _media = new MediaPlayer { Volume = Math.Pow(Math.Clamp(volume, 0, 100) / 100.0, 1.5) };
                player.MediaFailed += (_, e) =>
                {
                    Log.Write("sound: " + e.ErrorException?.Message);
                    if (_media == player) PlayBuiltIn(0, volume);
                };
                player.Open(new Uri(path));
                player.Play();
                var stop = _stop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(CustomSeconds) };
                stop.Tick += (_, _) => { stop.Stop(); if (_media == player) { player.Stop(); player.Close(); } };
                stop.Start();
            }
            catch (Exception e) when (e is InvalidOperationException or UriFormatException or IOException)
            {
                Log.Write("sound: " + e.Message);
                PlayBuiltIn(0, volume);
            }
        });
        return true;
    }

    private static void PlayBuiltIn(int tone, int volume)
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
