using NAudio.Wave;
using STranslate.Plugin.Tts.FishAudio.Presentation;
using System.IO;
using static TestAssertions;

internal static class PreviewDeviceSuite
{
    internal static void DeviceLifecycle()
    {
        using var wave = new MemoryStream();
        using (var writer = new BinaryWriter(wave, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            const int bytes = 8820;
            writer.Write("RIFF"u8);
            writer.Write(36 + bytes);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(44100);
            writer.Write(88200);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(bytes);
            writer.Write(new byte[bytes]);
        }
        var output = new StreamingWavePlayerDouble();
        using var player = new NAudioPreviewAudioPlayer(() => (output, () => output.Position));
        var events = new List<string>();
        Exception? failure = null;
        player.Opened += (_, _) => events.Add("open");
        player.Ended += (_, _) => events.Add("end");
        player.Failed += error => { failure = error; events.Add("failure"); };
        AssertEqual(TimeSpan.Zero, player.Position, "No clock is available before Open");
        player.Stop();
        player.Volume = 2;
        AssertEqual(1d, player.Volume, "Clamp before attaching the device");
        player.Open(wave);
        AssertEqual(1f, output.Volume, "Apply the initial level to the device");
        AssertEqual(TimeSpan.FromMilliseconds(100), player.Duration, "Read WAVE duration even if the stream started at EOF");
        player.Play();
        AssertEqual(PlaybackState.Playing, output.PlaybackState, "Start the owned device");
        player.Volume = -0.1;
        AssertEqual(0f, output.Volume, "A negative volume mutes the device");
        output.Position = 4410;
        AssertEqual(TimeSpan.FromMilliseconds(50), player.Position, "Render progress follows consumed bytes");
        player.Stop();
        player.Play();
        var deviceFailure = new IOException("test device lost");
        output.UnexpectedStop(deviceFailure);
        AssertEqual(true, ReferenceEquals(deviceFailure, failure), "Distinguish device loss from normal completion");
        player.Dispose();
        output.UnexpectedStop();
        AssertEnumerableEqual(new[] { "open", "end", "failure" }, events, "Disposal disconnects late output events");
        AssertEqual<TimeSpan?>(null, player.Duration, "Disposal releases the reader");
        AssertEqual(TimeSpan.Zero, player.Position, "Disposal releases the output clock");
    }

    internal static void RejectInvalidInput()
    {
        var allocations = 0;
        using var player = new NAudioPreviewAudioPlayer(() =>
        {
            allocations++;
            throw new InvalidOperationException("Output must not open for invalid input");
        });
        try { player.Play(); throw new Exception("Playing before Open must fail"); }
        catch (InvalidOperationException) { }
        using var closed = new MemoryStream();
        closed.Dispose();
        using var forwardOnly = new ForwardOnlyStream();
        foreach (var invalid in new[] { closed, forwardOnly })
        {
            try { player.Open(invalid); throw new Exception("Preview requires seeking and reading"); }
            catch (ArgumentException) { }
        }
        using var truncated = new MemoryStream("RIFFIncomplete"u8.ToArray());
        try { player.Open(truncated); throw new Exception("A truncated preview must not start"); }
        catch (Exception error) when (error is InvalidDataException or EndOfStreamException or FormatException) { }
        AssertEqual(0, allocations, "Never allocate a device for malformed audio");
    }

    private sealed class ForwardOnlyStream : MemoryStream
    {
        public override bool CanSeek => false;
    }
}
