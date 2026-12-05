using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;

namespace SonosWindowsBridge.AudioCheck;

/// <summary>Prüft DSP und Encoder mit einem erzeugten Sinuston, ohne etwas abzuspielen.</summary>
internal static class SelfTest
{
    private const int SourceRate = 48000;

    public static void Run(string directory)
    {
        Console.WriteLine("DSP (1 kHz, -12 dBFS Eingang):");
        Measure("neutral", new DspSettings());
        Measure("Mitten +6 dB", new DspSettings { EqEnabled = true, MidDb = 6 });
        Measure("Balance +100", new DspSettings { Balance = 100 });
        Measure("Preamp +24 dB mit Limiter", new DspSettings { PreampDb = 24 });

        Console.WriteLine();
        Console.WriteLine("Encoder (3 s Sinus):");
        foreach (var rate in new[] { 44100, 48000 })
        {
            Console.WriteLine($"  AAC-Bitraten dieses Windows bei {rate} Hz: "
                + string.Join(", ", AacEncoder.GetSupportedBitrates(rate)) + " kbps");
        }

        foreach (var rate in new[] { OutputSampleRate.Hz44100, OutputSampleRate.Hz48000 })
        {
            Encode(directory, new OutputSettings { SampleRate = rate, BitsPerSample = 16 });
            Encode(directory, new OutputSettings { SampleRate = rate, BitsPerSample = 24 });

            foreach (var kbps in new[] { 128, 192, 256, 320 })
            {
                Encode(directory, new OutputSettings { Codec = AudioCodec.Aac, SampleRate = rate, AacBitrateKbps = kbps });
            }
        }
    }

    private static float[] Sine(int frames)
    {
        var samples = new float[frames * 2];
        for (var i = 0; i < frames; i++)
        {
            samples[2 * i] = samples[(2 * i) + 1] = 0.25f * MathF.Sin(2f * MathF.PI * 1000f * i / SourceRate);
        }

        return samples;
    }

    private static void Measure(string label, DspSettings settings)
    {
        var samples = Sine(SourceRate);
        new DspChain().Process(samples, settings, SourceRate);

        var telemetry = new AudioTelemetry();
        telemetry.Write(samples, SourceRate);
        var snapshot = new TelemetrySnapshot();
        telemetry.Read(snapshot);

        var loudest = 0;
        for (var i = 1; i < snapshot.Spectrum.Length; i++)
        {
            if (snapshot.Spectrum[i] > snapshot.Spectrum[loudest])
            {
                loudest = i;
            }
        }

        Console.WriteLine(
            $"  {label,-28} Peak L {TelemetrySnapshot.ToDb(snapshot.PeakLeft),7:F1}  "
            + $"R {TelemetrySnapshot.ToDb(snapshot.PeakRight),7:F1} dBFS  "
            + $"FFT-Maximum {loudest * SourceRate / (double)AudioTelemetry.FftSize:F0} Hz");
    }

    private static void Encode(string directory, OutputSettings settings)
    {
        var sink = new RecordingSink();
        try
        {
            using var pipeline = new EncoderPipeline(sink);
            var samples = Sine(SourceRate * 3);
            const int Block = 960; // 10 ms, wie im Live-Betrieb
            for (var offset = 0; offset < samples.Length; offset += Block)
            {
                pipeline.Process(samples.AsSpan(offset, Math.Min(Block, samples.Length - offset)), SourceRate, settings);
            }

            sink.Save(directory, "test");
        }
        catch (NotSupportedException ex)
        {
            Console.WriteLine($"  {ex.Message}");
        }
    }
}
