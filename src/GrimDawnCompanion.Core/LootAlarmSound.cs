namespace GrimDawnCompanion.Core;

// The loot alarm's sound, made here so the package needs no sound file: three rising bell notes, played
// twice. 16-bit mono PCM in a WAV container, about one second.
public static class LootAlarmSound
{
    public const int SampleRate = 44100;
    private static readonly double[] Notes = [659.25, 830.61, 987.77];
    private const double NoteSeconds = 0.13, GapSeconds = 0.02, PauseSeconds = 0.12, Loudness = 0.8;

    public static byte[] CreateWave()
    {
        var samples = new List<short>();
        for (var round = 0; round < 2; round++)
        {
            foreach (var frequency in Notes)
            {
                var count = (int)(NoteSeconds * SampleRate);
                for (var i = 0; i < count; i++)
                {
                    var time = (double)i / SampleRate;
                    // A short attack against a click, then a bell-like decay; the second harmonic brightens it.
                    var envelope = Math.Min(1.0, time / 0.004) * Math.Exp(-time * 9.0);
                    var value = Math.Sin(2 * Math.PI * frequency * time) + 0.35 * Math.Sin(4 * Math.PI * frequency * time);
                    samples.Add((short)Math.Round(value / 1.35 * envelope * Loudness * short.MaxValue));
                }
                samples.AddRange(new short[(int)(GapSeconds * SampleRate)]);
            }
            samples.AddRange(new short[(int)(PauseSeconds * SampleRate)]);
        }
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII, leaveOpen: true))
        {
            var dataBytes = samples.Count * 2;
            writer.Write("RIFF"u8); writer.Write(36 + dataBytes); writer.Write("WAVE"u8);
            writer.Write("fmt "u8); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(SampleRate); writer.Write(SampleRate * 2); writer.Write((short)2); writer.Write((short)16);
            writer.Write("data"u8); writer.Write(dataBytes);
            foreach (var sample in samples) writer.Write(sample);
        }
        return stream.ToArray();
    }
}
