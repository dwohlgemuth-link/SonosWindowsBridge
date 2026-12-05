using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using SonosWindowsBridge.Audio;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Encoders;
using SonosWindowsBridge.Streaming.Http;
using SonosWindowsBridge.Streaming.Pipeline;

namespace SonosWindowsBridge.AudioCheck;

/// <summary>HTTP-Server und Echtzeit-Pacing über 127.0.0.1 prüfen, ohne Sonos.</summary>
internal static class StreamingSelfTest
{
    private const int BufferMs = 300;
    private const int MetaInterval = 16384;
    private static readonly TimeSpan Duration = TimeSpan.FromSeconds(3);

    public static void Run()
    {
        var failures = 0;
        var hub = new StreamHub(BufferMs) { Title = "Selbsttest" };
        using var server = new StreamServer(hub, IPAddress.Loopback);
        server.Start();
        using var engine = new AudioEngine(hub);
        engine.Start();

        foreach (var codec in new[] { AudioCodec.Wav, AudioCodec.Aac })
        {
            var previous = hub.Path;
            engine.Output = new OutputSettings { Codec = codec };
            var waited = Stopwatch.StartNew();
            while (hub.Format?.Codec != codec && waited.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(10);
            }

            var format = hub.Format!;
            var (head, body) = Fetch(server.EndPoint, hub.Path!);
            var icy = head.Contains("icy-metaint", StringComparison.Ordinal);
            var (audio, titles) = icy ? SplitMetadata(body) : (body, string.Empty);

            Check($"{codec}: HTTP/1.0 200, {format.ContentType}, nicht chunked",
                head.StartsWith("HTTP/1.0 200", StringComparison.Ordinal)
                && head.Contains($"Content-Type: {format.ContentType}", StringComparison.Ordinal)
                && !head.Contains("chunked", StringComparison.OrdinalIgnoreCase));
            Check(
                codec == AudioCodec.Aac ? "Aac: ICY-Titel empfangen" : "Wav: keine ICY-Blöcke im PCM",
                codec == AudioCodec.Aac ? titles.Contains("StreamTitle='Selbsttest';", StringComparison.Ordinal) : !icy);

            var seconds = codec == AudioCodec.Wav
                ? (audio.Length - 44) / (double)(format.SampleRate * 2 * format.BitsPerSample / 8)
                : CountAdtsFrames(audio) * 1024.0 / format.SampleRate;
            var expected = Duration.TotalSeconds + BufferMs / 1000.0;
            Check($"{codec}: {seconds:F2} s Audio in {Duration.TotalSeconds:F0} s (Soll ca. {expected:F2} s)",
                Math.Abs(seconds - expected) < 0.4);

            if (codec == AudioCodec.Wav)
            {
                Check("Wav: Längenfelder 0x7FFFF000, kein Content-Length",
                    BitConverter.ToUInt32(audio, 4) == 0x7FFFF000
                    && BitConverter.ToUInt32(audio, 40) == 0x7FFFF000
                    && !head.Contains("Content-Length", StringComparison.OrdinalIgnoreCase));
            }

            if (codec == AudioCodec.Wav)
            {
                Check("Wav: DLNA-Header, keine ICY-Header",
                    head.Contains("transferMode.dlna.org: Streaming", StringComparison.Ordinal)
                    && head.Contains("Accept-Ranges: none", StringComparison.Ordinal)
                    && !head.Contains("icy-", StringComparison.OrdinalIgnoreCase));
                Check("Wav: Range-Anfrage wird mit 416 abgelehnt",
                    Fetch(server.EndPoint, hub.Path!, "Range: bytes=0-\r\n").Head
                        .StartsWith("HTTP/1.0 416", StringComparison.Ordinal));
            }

            if (previous is not null && previous != hub.Path)
            {
                Check($"{codec}: alte Token-URL abgelehnt",
                    Fetch(server.EndPoint, previous).Head.StartsWith("HTTP/1.0 404", StringComparison.Ordinal));
            }
        }

        CheckProbeAndSwitch();
        CheckQuantizer();
        CheckGate();
        CheckLimiter();
        CheckDownmix();
        CheckBitPerfect();
        CheckFixedGain();

        Console.WriteLine(failures == 0 ? "Streaming-Selbsttest bestanden." : $"{failures} Prüfung(en) fehlgeschlagen.");

        // Ablauf wie bei Sonos: Probe öffnen und sofort schließen, parallel die eigentliche Verbindung.
        void CheckProbeAndSwitch()
        {
            foreach (var (from, to) in new[] { (AudioCodec.Aac, AudioCodec.Wav), (AudioCodec.Wav, AudioCodec.Aac) })
            {
                SwitchTo(from);
                var path = hub.Path!;
                using var probe = Open(server.EndPoint, path, icy: false);
                using var main = Open(server.EndPoint, path, icy: true);
                var both = Receives(probe) && Receives(main);
                probe.Close();
                Thread.Sleep(500);
                Check($"{from}: zwei Verbindungen je Token, zweite überlebt die Probe",
                    both && Receives(main) && hub.ActiveStreams == 1);

                SwitchTo(to);
                Check($"{from} -> {to}: laufende Verbindung bleibt bis zur Übernahme offen",
                    Receives(main) && hub.Path != path && hub.ActiveStreams == 0);
                using var next = Open(server.EndPoint, hub.Path!, icy: false);
                Check($"{from} -> {to}: neue URL liefert Audio", Receives(next));
            }
        }

        void CheckQuantizer()
        {
            float[] input = [0f, 1f, -1f, 0f, 2f, -2f];
            var pcm = MemoryMarshal.Cast<byte, short>(new PcmQuantizer(16).Convert(MemoryMarshal.AsBytes<float>(input)));
            Check("Dither: digitale Null bleibt Null", pcm[0] == 0 && pcm[3] == 0);
            Check("Vollaussteuerung wird nicht abgeschwächt", pcm[1] > 32700 && pcm[2] < -32700);
            Check("Übersteuerung wird begrenzt statt umzuklappen", pcm[4] == short.MaxValue && pcm[5] == short.MinValue);
        }

        // Pegel unter -75 dBFS muss als exakte Null ankommen, AAC darf dabei nichts mehr liefern.
        void CheckGate()
        {
            var noise = new float[960];
            var tone = new float[960];
            for (var i = 0; i < noise.Length; i++)
            {
                noise[i] = i % 4 < 2 ? 1e-4f : -1e-4f; // -80 dBFS
                tone[i] = 0.25f * MathF.Sin(i / 2 * 0.13f);
            }

            foreach (var rate in new[] { OutputSampleRate.Hz48000, OutputSampleRate.Hz44100 })
            {
                foreach (var codec in new[] { AudioCodec.Wav, AudioCodec.Aac })
                {
                    var sink = new CountingSink();
                    using var pipeline = new EncoderPipeline(sink);
                    var settings = new OutputSettings { Codec = codec, SampleRate = rate };

                    void Feed(float[] block, int count)
                    {
                        for (var i = 0; i < count; i++)
                        {
                            pipeline.Process(block, 48000, settings);
                        }
                    }

                    // Nach Ton (a) leiser Rest bzw. (b) abreißende Quelle: danach muss Ruhe sein.
                    foreach (var idle in new[] { false, true })
                    {
                        Feed(tone, 50);
                        if (idle)
                        {
                            pipeline.Idle();
                        }
                        else
                        {
                            Feed(noise, 50);
                        }

                        sink.Reset();
                        Feed(noise, 100);
                        var label = $"{codec} {(int)rate} Hz, {(idle ? "Quelle reißt ab" : "-80 dBFS")}";
                        Check(
                            codec == AudioCodec.Wav ? $"{label}: nur exakte Null" : $"{label}: Encoder ruht",
                            codec == AudioCodec.Wav ? sink.Bytes > 0 && sink.NonZero == 0 : sink.Bytes == 0);
                    }

                    sink.Reset();
                    Feed(tone, 50);
                    Check($"{codec} {(int)rate} Hz: Signal kommt nach Stille wieder", sink.NonZero > 0);
                }
            }

            foreach (var kbps in new[] { 128, 192, 256, 320 })
            {
                var silence = AacEncoder.EncodeSilence(48000, kbps);
                Check($"AAC {kbps} kbps: Stille-Strom aus gültigen ADTS-Rahmen", CountAdtsFrames(silence) > 10);
            }
        }

        // Rauschen, Impulse und Sprünge mit +9 dB: nichts darf über -0,1 dBFS, Leises bleibt unverfälscht.
        void CheckLimiter()
        {
            const float ceiling = 1f;
            var random = new Random(1);
            var loud = new float[96000];
            for (var i = 0; i < loud.Length; i++)
            {
                var level = (i / 7000) % 2 == 0 ? 0.1f : 1.5f;
                loud[i] = i % 9001 == 0 ? 4f : level * ((random.NextSingle() * 2f) - 1f);
            }

            var chain = new DspChain();
            chain.Process(loud, new DspSettings { OutputGainDb = 9 }, 48000);
            Check("Limiter: Spitzen bleiben bei 0 dBFS", loud.Max(MathF.Abs) <= ceiling && loud.Max(MathF.Abs) > 0.9f);

            var quiet = new float[9600];
            for (var i = 0; i < quiet.Length; i++)
            {
                quiet[i] = 0.1f * MathF.Sin(i / 2 * 0.13f);
            }

            var processed = (float[])quiet.Clone();
            new DspChain().Process(processed, new DspSettings { OutputGainDb = 3.5f }, 48000);
            var gain = MathF.Pow(10f, 3.5f / 20f);
            const int Delay = 96 * 2; // 2 ms Vorausschau
            var exact = true;
            for (var i = Delay; i < processed.Length; i++)
            {
                exact &= MathF.Abs(processed[i] - (quiet[i - Delay] * gain)) < 1e-6f;
            }

            Check("Output-Gain +3,5 dB: unter der Schwelle exakt linear", exact);
        }

        // Ganzzahlige 16/24-Bit-Werte müssen bei neutralem DSP Byte für Byte wieder herauskommen.
        void CheckBitPerfect()
        {
            foreach (var (rate, bits) in new[] { (44100, 16), (44100, 24), (48000, 16), (48000, 24) })
            {
                var max = 1 << (bits - 1);
                var random = new Random(bits);
                var values = new int[rate * 4];
                for (var i = 0; i < values.Length; i++)
                {
                    // Vollaussteuerung, kleinste Werte und beliebige dazwischen.
                    values[i] = (i % 1000) switch { 0 => -max, 1 => max - 1, 2 => 1, 3 => -1, _ => random.Next(-max, max) };
                }

                var samples = values.Select(v => v / (float)max).ToArray();

                // Vorher eine Übersteuerung: danach muss der Limiter wieder exakt auf 1,0 stehen.
                var chain = new DspChain();
                var neutral = new DspSettings();
                var over = Enumerable.Repeat(1.5f, 2000).ToArray();
                chain.Process(over, neutral, rate);
                var silence = new float[rate * 4];
                chain.Process(silence, neutral, rate);

                chain.Process(samples, neutral, rate);
                var sink = new CaptureSink();
                using var pipeline = new EncoderPipeline(sink) { Passthrough = neutral.IsNeutral };
                pipeline.Process(samples, rate, new OutputSettings { BitsPerSample = bits });

                var bytes = bits / 8;
                var output = sink.Data.ToArray();
                var delay = rate * 2 / 1000 * 2; // 2 ms Vorausschau, Stereo
                var same = output.Length == values.Length * bytes;
                for (var i = delay; same && i < values.Length; i++)
                {
                    var read = 0;
                    for (var b = 0; b < bytes; b++)
                    {
                        read |= output[(i * bytes) + b] << (8 * b);
                    }

                    read = (read << (32 - bits)) >> (32 - bits);
                    same = read == values[i - delay];
                }

                Check($"Bit-Perfect {bits} Bit {rate} Hz: Ausgabe gleich Eingabe, Rate unverändert",
                    same && sink.SampleRate == rate && pipeline.ExactRun > rate);

                pipeline.Process([0.1234567f, 0.1234567f], rate, new OutputSettings { BitsPerSample = bits });
                Check($"{bits} Bit: gerundete Werte zählen nicht als bitgenau", bits == 24 || pipeline.ExactRun == 0);
            }
        }

        // Fester Gain: ein leises Intro wird um genau denselben Betrag angehoben wie der Rest.
        void CheckFixedGain()
        {
            foreach (var gainDb in new[] { 8f, 19f, 24f })
            {
                var chain = new DspChain();
                var settings = new DspSettings { OutputGainDb = gainDb };
                var input = Enumerable.Repeat(0.01f, 96000).ToArray();
                var output = (float[])input.Clone();
                chain.Process(output, settings, 48000);
                var expected = 0.01f * MathF.Pow(10f, gainDb / 20f);
                Check($"Fester Gain +{gainDb} dB: konstant, kein Nachregeln",
                    output.Skip(192).All(v => MathF.Abs(v - expected) < 1e-6f));
            }
        }

        void CheckDownmix()
        {
            // 5.1: FL, FR, FC, LFE, BL, BR; je ein Kanal pro Frame.
            var source = new float[36];
            for (var c = 0; c < 6; c++)
            {
                source[(c * 6) + c] = 1f;
            }

            var stereo = new float[12];
            Downmixer.ToStereo(source, 6, 0x3F, 0.5f, 0.25f, stereo);
            float[] expected = [1, 0, 0, 1, 0.5f, 0.5f, 0, 0, 0.25f, 0, 0, 0.25f];
            Check("Downmix 5.1: Front, Center, LFE, Surround richtig verteilt", stereo.SequenceEqual(expected));
        }

        void SwitchTo(AudioCodec codec)
        {
            engine.Output = new OutputSettings { Codec = codec };
            var waited = Stopwatch.StartNew();
            while (hub.Format?.Codec != codec && waited.ElapsedMilliseconds < 2000)
            {
                Thread.Sleep(10);
            }
        }

        void Check(string name, bool ok)
        {
            failures += ok ? 0 : 1;
            Console.WriteLine($"  [{(ok ? "OK" : "FEHLER")}] {name}");
        }
    }

    private sealed class CaptureSink : IAudioSink
    {
        public MemoryStream Data { get; } = new();

        public int SampleRate { get; private set; }

        public void OnFormat(StreamFormat format) => SampleRate = format.SampleRate;

        public void OnData(ReadOnlySpan<byte> data) => Data.Write(data);
    }

    private sealed class CountingSink : IAudioSink
    {
        public long Bytes { get; private set; }

        public long NonZero { get; private set; }

        public void Reset() => Bytes = NonZero = 0;

        public void OnFormat(StreamFormat format)
        {
        }

        public void OnData(ReadOnlySpan<byte> data)
        {
            Bytes += data.Length;
            NonZero += data.Length - data.Count((byte)0);
        }
    }

    private static TcpClient Open(IPEndPoint endpoint, string path, bool icy, string extra = "")
    {
        var client = new TcpClient();
        client.Connect(endpoint);
        client.ReceiveTimeout = 2000;
        var metadata = icy ? "Icy-MetaData: 1\r\n" : string.Empty;
        client.GetStream().Write(Encoding.ASCII.GetBytes($"GET {path} HTTP/1.1\r\nHost: {endpoint}\r\n{metadata}{extra}\r\n"));
        return client;
    }

    /// <summary>Wartet auf neues Audio; falsch, wenn der Server die Verbindung geschlossen hat.</summary>
    private static bool Receives(TcpClient client)
    {
        var stream = client.GetStream();
        var buffer = new byte[16384];

        // Erst den Rückstau leeren, dann müssen neue Daten kommen.
        while (stream.DataAvailable)
        {
            if (stream.Read(buffer) == 0)
            {
                return false;
            }
        }

        // Nach dem Initial-Burst pausiert der Server bei Stille, bis der Vorlauf wieder dem Soll entspricht.
        Thread.Sleep(500);
        return stream.DataAvailable && stream.Read(buffer) > 0;
    }

    private static (string Head, byte[] Body) Fetch(IPEndPoint endpoint, string path, string extra = "")
    {
        using var client = Open(endpoint, path, icy: true, extra);
        var stream = client.GetStream();

        using var received = new MemoryStream();
        var buffer = new byte[16384];
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < Duration && stream.Read(buffer) is var read and > 0)
        {
            received.Write(buffer, 0, read);
        }

        var all = received.ToArray();
        var end = all.AsSpan().IndexOf("\r\n\r\n"u8);
        return (Encoding.ASCII.GetString(all, 0, end), all[(end + 4)..]);
    }

    private static (byte[] Audio, string Titles) SplitMetadata(byte[] body)
    {
        using var audio = new MemoryStream();
        var titles = new StringBuilder();
        var position = 0;

        while (position < body.Length)
        {
            var take = Math.Min(MetaInterval, body.Length - position);
            audio.Write(body, position, take);
            position += take;

            if (position < body.Length)
            {
                var length = Math.Min(body[position] * 16, body.Length - position - 1);
                titles.Append(Encoding.UTF8.GetString(body, position + 1, length).TrimEnd('\0'));
                position += 1 + length;
            }
        }

        return (audio.ToArray(), titles.ToString());
    }

    /// <summary>Zählt lückenlos aufeinanderfolgende ADTS-Rahmen; bricht bei ungültigem Header ab.</summary>
    private static int CountAdtsFrames(byte[] data)
    {
        var position = 0;
        var frames = 0;

        while (position + 7 <= data.Length && data[position] == 0xFF && (data[position + 1] & 0xF6) == 0xF0)
        {
            var length = ((data[position + 3] & 0x03) << 11) | (data[position + 4] << 3) | (data[position + 5] >> 5);
            if (length <= 7 || position + length > data.Length)
            {
                break;
            }

            position += length;
            frames++;
        }

        return frames;
    }
}
