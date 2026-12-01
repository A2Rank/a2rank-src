#if DEVBUILD
using Aion2Meter.Capture;
using Xunit;

public class RecordAllTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 2, 1, 0, 0, TimeSpan.FromHours(9));

    [Fact]
    public void Without_the_switch_nothing_is_written_until_a_fight_starts()
    {
        string dir = Path.Combine(Path.GetTempPath(), "recall-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var service = new CaptureService();
            service.ArmRecording(dir);
            service.Handle(new byte[80], 1, T0, now: 0);
            Assert.Null(service.RecordingPath);                  // no fight: the frames wait in the ring
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }

    [Fact]
    public void With_the_switch_a_file_is_open_from_the_first_frame_and_stays_open_when_nothing_is_fought()
    {
        string dir = Path.Combine(Path.GetTempPath(), "recall-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var service = new CaptureService { RecordAll = true };
            service.ArmRecording(dir);
            service.Handle(new byte[80], 1, T0, now: 0);
            var path = Assert.IsType<string>(service.RecordingPath);
            service.Handle(new byte[80], 1, T0.AddMinutes(30), now: 30 * 60 * 1000);   // long after any fight would have ended the file
            service.Tick();
            Assert.Equal(path, service.RecordingPath);
            Assert.Equal(path, service.CutRecording());
            Assert.True(new FileInfo(path).Length >= 24 + 2 * 16 + 160);                // the header and both frames
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }
}
#endif
