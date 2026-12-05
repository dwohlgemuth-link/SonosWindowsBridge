using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Interop;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;

namespace SonosWindowsBridge.Audio.Encoders;

/// <summary>
/// Float32-Stereo → Float32-Stereo in der Zielrate (CResamplerMediaObject, höchste Filterqualität).
/// Die Wortbreite reduziert erst der <see cref="PcmQuantizer"/>.
/// </summary>
internal sealed class MfResampler : IDisposable
{
    private readonly TransformPump _pump;

    /// <summary>Entspricht MFPKEY_WMRESAMP_FILTERQUALITY = 60 (Maximum).</summary>
    private const int FilterQuality = 60;

    public MfResampler(int sourceRate, int targetRate)
    {
        var instance = ComClasses.CreateResampler();
        ((IWMResamplerProps)instance).SetHalfFilterLength(FilterQuality);

        var transform = (IMFTransform)instance;
        transform.SetInputType(0, MediaTypes.Uncompressed(PInvoke.MFAudioFormat_Float, sourceRate, 32), 0);
        transform.SetOutputType(0, MediaTypes.Uncompressed(PInvoke.MFAudioFormat_Float, targetRate, 32), 0);
        _pump = new TransformPump(transform, sourceRate * 8);
    }

    public void Process(ReadOnlySpan<float> samples, ByteConsumer consumer) =>
        _pump.Process(MemoryMarshal.AsBytes(samples), consumer);

    public void Dispose() => _pump.Dispose();
}
