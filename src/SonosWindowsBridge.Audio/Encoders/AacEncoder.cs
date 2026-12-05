using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Interop;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;

namespace SonosWindowsBridge.Audio.Encoders;

/// <summary>PCM 16 Bit Stereo → AAC-LC mit ADTS-Rahmen (Microsoft AAC Encoder MFT).</summary>
public sealed class AacEncoder : IDisposable
{
    private readonly TransformPump _pump;

    internal AacEncoder(int sampleRate, int kbps)
    {
        var transform = CreateTransform(sampleRate);
        var output = MediaTypes.Audio(PInvoke.MFAudioFormat_AAC, sampleRate, 16);
        MediaTypes.Set(output, PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, (uint)(kbps * 1000 / 8));
        MediaTypes.Set(output, PInvoke.MF_MT_AAC_PAYLOAD_TYPE, 1); // ADTS
        MediaTypes.Set(output, PInvoke.MF_MT_AAC_AUDIO_PROFILE_LEVEL_INDICATION, 0x29); // AAC-LC

        try
        {
            transform.SetOutputType(0, output, 0);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException)
        {
            Marshal.ReleaseComObject(transform);
            throw new NotSupportedException(
                $"Der Windows-AAC-Encoder unterstützt {kbps} kbps nicht. Verfügbar: "
                + string.Join(", ", GetSupportedBitrates(sampleRate)) + " kbps.", ex);
        }

        transform.SetInputType(0, MediaTypes.Uncompressed(PInvoke.MFAudioFormat_PCM, sampleRate, 16), 0);
        _pump = new TransformPump(transform, sampleRate * 4);
    }

    /// <summary>Stereo-Bitraten (kbps), die der installierte Encoder bei dieser Samplerate anbietet.</summary>
    public static IReadOnlyList<int> GetSupportedBitrates(int sampleRate)
    {
        using var session = new MediaFoundationSession();
        var transform = CreateTransform(sampleRate);
        var rates = new SortedSet<int>();

        try
        {
            transform.SetInputType(0, MediaTypes.Uncompressed(PInvoke.MFAudioFormat_PCM, sampleRate, 16), 0);

            for (uint index = 0; ; index++)
            {
                transform.GetOutputAvailableType(0, index, out var type);
                if (Get(type, PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND) == sampleRate
                    && Get(type, PInvoke.MF_MT_AUDIO_NUM_CHANNELS) == 2)
                {
                    rates.Add((int)(Get(type, PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND) * 8 / 1000));
                }
            }
        }
        catch (COMException)
        {
            // MF_E_NO_MORE_TYPES beendet die Aufzählung.
        }
        finally
        {
            Marshal.ReleaseComObject(transform);
        }

        return [.. rates];
    }

    /// <summary>Eine Sekunde digitale Stille als ADTS-Strom, aus demselben Encoder wie das Signal.</summary>
    public static byte[] EncodeSilence(int sampleRate, int kbps)
    {
        using var session = new MediaFoundationSession();
        using var encoder = new AacEncoder(sampleRate, kbps);
        using var output = new MemoryStream();
        var block = new byte[1024 * 4];

        for (var encoded = 0; encoded < sampleRate; encoded += 1024)
        {
            encoder.Encode(block, data => output.Write(data));
        }

        return output.ToArray();
    }

    internal void Encode(ReadOnlySpan<byte> pcm, ByteConsumer consumer) => _pump.Process(pcm, consumer);

    public void Dispose() => _pump.Dispose();

    private static IMFTransform CreateTransform(int sampleRate)
    {
        if (sampleRate is not (44100 or 48000))
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRate), "AAC: nur 44100 oder 48000 Hz.");
        }

        return (IMFTransform)ComClasses.CreateAacEncoder();
    }

    private static unsafe uint Get(IMFMediaType type, Guid key)
    {
        type.GetUINT32(&key, out var value);
        return value;
    }
}
