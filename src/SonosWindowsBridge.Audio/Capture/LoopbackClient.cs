using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Devices;
using SonosWindowsBridge.Audio.Dsp;
using SonosWindowsBridge.Audio.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;

namespace SonosWindowsBridge.Audio.Capture;

/// <summary>Kanalzahl und Lautsprechermaske eines Mitschnitts.</summary>
internal readonly record struct ChannelLayout(int Channels, uint Mask)
{
    public static ChannelLayout Stereo => new(2, 0);
}

/// <summary>
/// Ein WASAPI-Loopback-Client (Endpunkt oder Prozessbaum), liefert Float32-Stereo. 5.1/7.1 wird in
/// voller Kanalzahl mitgeschnitten und selbst heruntergemischt.
/// </summary>
internal sealed class LoopbackClient : IDisposable
{
    private const long BufferDuration = 2_000_000; // 200 ms in 100-ns-Einheiten
    private const uint SilentFlag = 0x2;
    private const ushort ExtensibleTag = 0xFFFE;
    private static readonly Guid FloatSubFormat = new("00000003-0000-0010-8000-00aa00389b71");

    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;

    private readonly int _channels;
    private readonly uint _channelMask;
    private float[] _multi = [];

    private LoopbackClient(
        IAudioClient client, int sampleRate, ChannelLayout layout, uint extraFlags, EventWaitHandle signal)
    {
        _client = client;
        _channels = layout.Channels;
        _channelMask = layout.Mask;
        SampleRate = sampleRate;

        var flags = PInvoke.AUDCLNT_STREAMFLAGS_LOOPBACK
            | PInvoke.AUDCLNT_STREAMFLAGS_EVENTCALLBACK
            | PInvoke.AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
            | extraFlags;

        unsafe
        {
            // WAVEFORMATEXTENSIBLE als Rohbytes; bei Stereo zählen nur die ersten 18 (WAVEFORMATEX).
            var multichannel = _channels > 2;
            var format = stackalloc byte[40];
            *(WAVEFORMATEX*)format = new WAVEFORMATEX
            {
                wFormatTag = (ushort)(multichannel ? ExtensibleTag : PInvoke.WAVE_FORMAT_IEEE_FLOAT),
                nChannels = (ushort)_channels,
                nSamplesPerSec = (uint)sampleRate,
                wBitsPerSample = 32,
                nBlockAlign = (ushort)(_channels * 4),
                nAvgBytesPerSec = (uint)(sampleRate * _channels * 4),
                cbSize = (ushort)(multichannel ? 22 : 0)
            };
            *(ushort*)(format + 18) = 32;
            *(uint*)(format + 20) = _channelMask;
            *(Guid*)(format + 24) = FloatSubFormat;

            client.Initialize(
                AUDCLNT_SHAREMODE.AUDCLNT_SHAREMODE_SHARED, flags, BufferDuration, 0, (WAVEFORMATEX*)format, null);
            client.SetEventHandle((HANDLE)signal.SafeWaitHandle.DangerousGetHandle());

            var iid = typeof(IAudioCaptureClient).GUID;
            client.GetService(&iid, out var service);
            _capture = (IAudioCaptureClient)Marshal.GetObjectForIUnknown((nint)service);
            Marshal.Release((nint)service);
        }

        client.Start();
    }

    public int SampleRate { get; }

    public bool IsDownmixing => _channels > 2;

    public float CenterGain { get; set; } = 0.70794576f;

    public float SurroundGain { get; set; } = 0.70794576f;

    /// <summary>Samplerate und Kanalbelegung der Windows-Mischung dieses Geräts.</summary>
    public static unsafe (int SampleRate, ChannelLayout Layout) GetMixFormat(string deviceId)
    {
        var client = AudioDeviceService.Activate<IAudioClient>(AudioDeviceService.GetDevice(deviceId));
        WAVEFORMATEX* format;
        client.GetMixFormat(&format);
        var rate = (int)format->nSamplesPerSec;
        var channels = (int)format->nChannels;
        var mask = format->wFormatTag == ExtensibleTag && format->cbSize >= 22 ? *(uint*)((byte*)format + 20) : 0u;
        PInvoke.CoTaskMemFree(format);
        Marshal.ReleaseComObject(client);

        // Nur 5.1 und 7.1 selbst mischen; alles andere bleibt wie bisher bei der Windows-Konvertierung.
        return (rate, channels is 6 or 8 ? new ChannelLayout(channels, mask) : ChannelLayout.Stereo);
    }

    public static LoopbackClient ForDevice(string deviceId, EventWaitHandle signal)
    {
        var (rate, layout) = GetMixFormat(deviceId);
        return Open(
            () => AudioDeviceService.Activate<IAudioClient>(AudioDeviceService.GetDevice(deviceId)),
            rate, layout, PInvoke.AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY, signal);
    }

    /// <summary>Process Loopback (ab Windows 10 2004): ein Prozessbaum wird ein- oder ausgeschlossen.</summary>
    public static LoopbackClient ForProcess(
        int processId, bool exclude, int sampleRate, ChannelLayout layout, EventWaitHandle signal) =>
        Open(() => ActivateProcessClient(processId, exclude), sampleRate, layout, 0, signal);

    private static LoopbackClient Open(
        Func<IAudioClient> activate, int sampleRate, ChannelLayout layout, uint flags, EventWaitHandle signal)
    {
        try
        {
            return new LoopbackClient(activate(), sampleRate, layout, flags, signal);
        }
        catch (Exception ex) when (layout.Channels > 2 && ex is COMException or ArgumentException)
        {
            // Mehrkanal abgelehnt: Windows mischt wie zuvor selbst auf Stereo.
            return new LoopbackClient(activate(), sampleRate, ChannelLayout.Stereo, flags, signal);
        }
    }

    /// <summary>Liest alle wartenden Pakete. <paramref name="scratch"/> wird bei Bedarf vergrößert.</summary>
    public unsafe void Drain(ref float[] scratch, Action<float[], int> onFrames)
    {
        _capture.GetNextPacketSize(out var packet);

        while (packet > 0)
        {
            byte* data;
            _capture.GetBuffer(&data, out var frames, out var flags, null, null);

            var samples = (int)frames * 2;
            if (scratch.Length < samples)
            {
                scratch = new float[samples];
            }

            if ((flags & SilentFlag) != 0)
            {
                Array.Clear(scratch, 0, samples);
            }
            else if (_channels == 2)
            {
                new ReadOnlySpan<float>(data, samples).CopyTo(scratch);
            }
            else
            {
                var total = (int)frames * _channels;
                if (_multi.Length < total)
                {
                    _multi = new float[total];
                }

                new ReadOnlySpan<float>(data, total).CopyTo(_multi);
                Downmixer.ToStereo(
                    _multi.AsSpan(0, total), _channels, _channelMask, CenterGain, SurroundGain, scratch);
            }

            _capture.ReleaseBuffer(frames);
            onFrames(scratch, (int)frames);
            _capture.GetNextPacketSize(out packet);
        }
    }

    public void Dispose()
    {
        try
        {
            _client.Stop();
        }
        catch (COMException)
        {
            // Gerät bereits entfernt.
        }

        Marshal.ReleaseComObject(_capture);
        Marshal.ReleaseComObject(_client);
    }

    private static unsafe IAudioClient ActivateProcessClient(int processId, bool exclude)
    {
        var parameters = new AUDIOCLIENT_ACTIVATION_PARAMS
        {
            ActivationType = AUDIOCLIENT_ACTIVATION_TYPE.AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
        };
        parameters.Anonymous.ProcessLoopbackParams = new AUDIOCLIENT_PROCESS_LOOPBACK_PARAMS
        {
            TargetProcessId = (uint)processId,
            ProcessLoopbackMode = exclude
                ? PROCESS_LOOPBACK_MODE.PROCESS_LOOPBACK_MODE_EXCLUDE_TARGET_PROCESS_TREE
                : PROCESS_LOOPBACK_MODE.PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
        };

        var variant = new BlobPropVariant
        {
            Type = 65, // VT_BLOB
            Size = (uint)sizeof(AUDIOCLIENT_ACTIVATION_PARAMS),
            Data = (nint)(&parameters)
        };

        using var handler = new CompletionHandler();
        var iid = typeof(IAudioClient).GUID;
        LoopbackActivationNative.ActivateAudioInterfaceAsync(
            PInvoke.VIRTUAL_AUDIO_DEVICE_PROCESS_LOOPBACK, in iid, (nint)(&variant), handler, out var operation);

        if (!handler.Completed.Wait(TimeSpan.FromSeconds(5)))
        {
            throw new TimeoutException("Aktivierung des Process Loopback hat nicht geantwortet.");
        }

        HRESULT result;
        operation.GetActivateResult(&result, out var activated);
        result.ThrowOnFailure();
        return (IAudioClient)activated;
    }

    private sealed class CompletionHandler : IActivateAudioInterfaceCompletionHandler, IDisposable
    {
        public ManualResetEventSlim Completed { get; } = new();

        public void ActivateCompleted(IActivateAudioInterfaceAsyncOperation activateOperation) => Completed.Set();

        public void Dispose() => Completed.Dispose();
    }
}
