using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Media.MediaFoundation;

namespace SonosWindowsBridge.Audio.Encoders;

internal delegate void ByteConsumer(ReadOnlySpan<byte> data);

/// <summary>Synchroner Datenfluss durch einen Media-Foundation-Transform (Resampler, Encoder).</summary>
internal sealed class TransformPump : IDisposable
{
    private readonly IMFTransform _transform;
    private readonly IMFSample _outputSample;
    private readonly IMFMediaBuffer _outputBuffer;
    private readonly MFT_OUTPUT_DATA_BUFFER[] _output = new MFT_OUTPUT_DATA_BUFFER[1];
    private readonly long _bytesPerSecond;
    private long _inputBytes;
    private byte[] _managed;

    /// <summary>Die Medientypen müssen auf <paramref name="transform"/> bereits gesetzt sein.</summary>
    public TransformPump(IMFTransform transform, int inputBytesPerSecond)
    {
        _transform = transform;
        _bytesPerSecond = inputBytesPerSecond;

        MFT_OUTPUT_STREAM_INFO info;
        unsafe
        {
            transform.GetOutputStreamInfo(0, &info);
        }

        var size = Math.Max(info.cbSize, 1u << 16);
        PInvoke.MFCreateMemoryBuffer(size, out _outputBuffer).ThrowOnFailure();
        PInvoke.MFCreateSample(out _outputSample).ThrowOnFailure();
        _outputSample.AddBuffer(_outputBuffer);
        _managed = new byte[size];

        transform.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_BEGIN_STREAMING, 0);
        transform.ProcessMessage(MFT_MESSAGE_TYPE.MFT_MESSAGE_NOTIFY_START_OF_STREAM, 0);
    }

    public unsafe void Process(ReadOnlySpan<byte> input, ByteConsumer consumer)
    {
        if (input.IsEmpty)
        {
            return;
        }

        PInvoke.MFCreateMemoryBuffer((uint)input.Length, out var buffer).ThrowOnFailure();
        PInvoke.MFCreateSample(out var sample).ThrowOnFailure();

        byte* data;
        buffer.Lock(&data);
        input.CopyTo(new Span<byte>(data, input.Length));
        buffer.Unlock();
        buffer.SetCurrentLength((uint)input.Length);
        sample.AddBuffer(buffer);
        sample.SetSampleTime(_inputBytes * 10_000_000 / _bytesPerSecond);
        sample.SetSampleDuration(input.Length * 10_000_000L / _bytesPerSecond);
        _inputBytes += input.Length;

        _transform.ProcessInput(0, sample, 0);
        Marshal.ReleaseComObject(sample);
        Marshal.ReleaseComObject(buffer);

        Drain(consumer);
    }

    public void Dispose()
    {
        Marshal.ReleaseComObject(_outputSample);
        Marshal.ReleaseComObject(_outputBuffer);
        Marshal.ReleaseComObject(_transform);
    }

    private unsafe void Drain(ByteConsumer consumer)
    {
        while (true)
        {
            _outputBuffer.SetCurrentLength(0);
            _output[0] = new MFT_OUTPUT_DATA_BUFFER { pSample = _outputSample };

            var result = _transform.ProcessOutput(0, 1, _output, out _);
            if (result == Windows.Win32.Foundation.HRESULT.MF_E_TRANSFORM_NEED_MORE_INPUT)
            {
                return;
            }

            result.ThrowOnFailure();

            byte* data;
            uint length;
            _outputBuffer.Lock(&data, null, &length);
            if (_managed.Length < length)
            {
                _managed = new byte[length];
            }

            new ReadOnlySpan<byte>(data, (int)length).CopyTo(_managed);
            _outputBuffer.Unlock();

            if (length == 0)
            {
                return;
            }

            consumer(_managed.AsSpan(0, (int)length));
        }
    }
}

internal static class MediaTypes
{
    public static IMFMediaType Audio(Guid subtype, int sampleRate, int bits)
    {
        PInvoke.MFCreateMediaType(out var type).ThrowOnFailure();
        Set(type, PInvoke.MF_MT_MAJOR_TYPE, PInvoke.MFMediaType_Audio);
        Set(type, PInvoke.MF_MT_SUBTYPE, subtype);
        Set(type, PInvoke.MF_MT_AUDIO_NUM_CHANNELS, 2u);
        Set(type, PInvoke.MF_MT_AUDIO_SAMPLES_PER_SECOND, (uint)sampleRate);
        Set(type, PInvoke.MF_MT_AUDIO_BITS_PER_SAMPLE, (uint)bits);
        return type;
    }

    public static IMFMediaType Uncompressed(Guid subtype, int sampleRate, int bits)
    {
        var type = Audio(subtype, sampleRate, bits);
        var blockAlign = (uint)(2 * bits / 8);
        Set(type, PInvoke.MF_MT_AUDIO_BLOCK_ALIGNMENT, blockAlign);
        Set(type, PInvoke.MF_MT_AUDIO_AVG_BYTES_PER_SECOND, blockAlign * (uint)sampleRate);
        Set(type, PInvoke.MF_MT_ALL_SAMPLES_INDEPENDENT, 1u);
        return type;
    }

    public static unsafe void Set(IMFMediaType type, Guid key, uint value) => type.SetUINT32(&key, value);

    private static unsafe void Set(IMFMediaType type, Guid key, Guid value) => type.SetGUID(&key, &value);
}
