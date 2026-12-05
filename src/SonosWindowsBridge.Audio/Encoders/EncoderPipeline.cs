using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Interop;

namespace SonosWindowsBridge.Audio.Encoders;

/// <summary>
/// DSP-Ausgang (Float32-Stereo) → Noise-Gate → Resampler → Dither → WAV-PCM oder AAC → <see cref="IAudioSink"/>.
/// Der Resampler läuft nur bei abweichender Rate; bei <see cref="Passthrough"/> entfällt für WAV auch das Gate.
/// Bei geschlossenem Gate bekommt der AAC-Encoder nach dem Ausspülen nichts mehr; die Stille liefert dann
/// der Empfänger selbst.
/// Einstellungen dürfen zwischen zwei Aufrufen wechseln. Nur von einem Thread benutzen.
/// </summary>
public sealed class EncoderPipeline : IDisposable
{
    /// <summary>Soviel Null (in Frames) leert Resampler und AAC-Encoder vollständig (5 AAC-Rahmen).</summary>
    private const int FlushFrames = 5 * 1024;

    private readonly MediaFoundationSession _mediaFoundation = new();
    private readonly NoiseGate _gate = new();
    private float[] _gated = new float[8192];
    private readonly IAudioSink _sink;
    private readonly ByteConsumer _toSink;
    private readonly ByteConsumer _toEncoder;
    private readonly ByteConsumer _quantize;
    private MfResampler? _resampler;
    private PcmQuantizer? _quantizer;
    private AacEncoder? _aac;
    private OutputSettings? _settings;
    private int _sourceRate;

    public EncoderPipeline(IAudioSink sink)
    {
        ArgumentNullException.ThrowIfNull(sink);
        _sink = sink;
        _toSink = data => _sink.OnData(data);
        _toEncoder = pcm => _aac!.Encode(pcm, _toSink);
        _quantize = data => (_aac is null ? _toSink : _toEncoder)(_quantizer!.Convert(data));
    }

    public StreamFormat? Format { get; private set; }

    /// <summary>Das Signal soll unverändert bleiben (DSP neutral).</summary>
    public bool Passthrough { get; set; }

    /// <summary>Siehe <see cref="PcmQuantizer.ExactRun"/>.</summary>
    public long ExactRun => _quantizer?.ExactRun ?? 0;

    private bool Bypass => Passthrough && _aac is null;

    public void Process(ReadOnlySpan<float> samples, int sourceRate, OutputSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!ReferenceEquals(settings, _settings) || sourceRate != _sourceRate)
        {
            Configure(sourceRate, settings);
        }

        if (samples.IsEmpty)
        {
            return;
        }

        if (Bypass)
        {
            _gate.Reset();
            Resample(samples);
            return;
        }

        if (_gated.Length < samples.Length)
        {
            _gated = new float[samples.Length];
        }

        var gated = _gated.AsSpan(0, samples.Length);
        _gate.Process(samples, gated);

        if (_aac is not null && _gate.ClosedFrames >= FlushFrames + (samples.Length / 2))
        {
            return;
        }

        Resample(gated);
    }

    /// <summary>
    /// Die Quelle liefert gerade nichts (Loopback ohne Wiedergabe): weich auf Null ausblenden und die
    /// Reste aus Resampler und Encoder spülen, damit sie nicht beim nächsten Ton hörbar werden.
    /// Wiederholte Aufrufe tun nichts.
    /// </summary>
    public void Idle()
    {
        // Ohne Gate gibt es nichts zu spülen; die Nahtstelle überblendet der Empfänger.
        if (_settings is null || Bypass || _gate.ClosedFrames >= FlushFrames)
        {
            return;
        }

        if (_gated.Length < FlushFrames * 2)
        {
            _gated = new float[FlushFrames * 2];
        }

        var flush = _gated.AsSpan(0, FlushFrames * 2);
        _gate.Release(flush);
        Resample(flush);
    }

    public void Dispose()
    {
        Reset();
        _mediaFoundation.Dispose();
    }

    /// <summary>Verwirft Resampler und Encoder; der nächste Aufruf baut sie neu auf.</summary>
    public void Reset()
    {
        _resampler?.Dispose();
        _aac?.Dispose();
        _resampler = null;
        _aac = null;
        _settings = null;
        _gate.Reset();
        Format = null;
    }

    private void Resample(ReadOnlySpan<float> samples)
    {
        if (_resampler is null)
        {
            _quantize(MemoryMarshal.AsBytes(samples));
        }
        else
        {
            _resampler.Process(samples, _quantize);
        }
    }

    private void Configure(int sourceRate, OutputSettings settings)
    {
        var rate = settings.ResolveSampleRate(sourceRate);
        var format = settings.Codec == AudioCodec.Wav
            ? StreamFormat.Wav(rate, settings.BitsPerSample)
            : StreamFormat.Aac(rate, settings.AacBitrateKbps);

        // Gleicher Ausgabestrom (nur die Quelle wechselte): Encoder behalten, nicht neu ankündigen.
        var sameStream = Format is not null
            && _aac is not null == (format.Codec == AudioCodec.Aac)
            && (Format.Codec, Format.SampleRate, Format.BitsPerSample, Format.BitrateKbps)
               == (format.Codec, format.SampleRate, format.BitsPerSample, format.BitrateKbps);

        if (sourceRate != _sourceRate)
        {
            _gate.Configure(sourceRate);
        }

        _resampler?.Dispose();
        _resampler = sourceRate == rate ? null : new MfResampler(sourceRate, rate);
        _quantizer = new PcmQuantizer(format.BitsPerSample);

        if (!sameStream)
        {
            _aac?.Dispose();
            _aac = format.Codec == AudioCodec.Aac ? new AacEncoder(rate, format.BitrateKbps) : null;
            Format = format;
            _sink.OnFormat(format);
        }

        _settings = settings;
        _sourceRate = sourceRate;
    }
}
