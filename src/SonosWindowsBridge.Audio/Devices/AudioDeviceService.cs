using System.ComponentModel;
using System.Runtime.InteropServices;
using SonosWindowsBridge.Audio.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.Media.Audio.Endpoints;
using Windows.Win32.System.Com;

namespace SonosWindowsBridge.Audio.Devices;

/// <summary>
/// Geräteliste, Standardgeräte, Sessions und Hot-Plug-Überwachung.
/// <see cref="DevicesChanged"/> kommt auf einem Thread-Pool-Thread.
/// </summary>
public sealed class AudioDeviceService : IDisposable
{
    private IMMDeviceEnumerator? _watching;
    private NotificationClient? _client;

    public event Action? DevicesChanged;

    /// <summary>Startet die Hot-Plug-Überwachung (Mehrfachaufruf ist unschädlich).</summary>
    public void StartWatching()
    {
        if (_watching is not null)
        {
            return;
        }

        // Registrierung im MTA, damit Rückrufe nicht an einem UI-Thread hängen.
        Task.Run(() =>
        {
            _client = new NotificationClient(() => ThreadPool.QueueUserWorkItem(_ => DevicesChanged?.Invoke()));
            _watching = ComClasses.CreateDeviceEnumerator();
            _watching.RegisterEndpointNotificationCallback(_client);
        }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        if (_watching is null)
        {
            return;
        }

        var enumerator = _watching;
        var client = _client!;
        _watching = null;
        _client = null;

        Task.Run(() =>
        {
            enumerator.UnregisterEndpointNotificationCallback(client);
            Marshal.ReleaseComObject(enumerator);
        }).GetAwaiter().GetResult();
    }

    /// <summary>Alle Endpunkte beider Richtungen, auch deaktivierte und abgesteckte.</summary>
    public static IReadOnlyList<AudioDevice> GetDevices()
    {
        var enumerator = ComClasses.CreateDeviceEnumerator();
        var result = new List<AudioDevice>();

        foreach (var flow in new[] { AudioFlow.Playback, AudioFlow.Recording })
        {
            var multimedia = TryGetDefaultId(enumerator, flow, AudioRole.Multimedia);
            var communications = TryGetDefaultId(enumerator, flow, AudioRole.Communications);

            enumerator.EnumAudioEndpoints(ToDataFlow(flow), (DEVICE_STATE)0xF, out var collection);
            collection.GetCount(out var count);

            for (uint i = 0; i < count; i++)
            {
                collection.Item(i, out var device);
                var id = GetId(device);
                var state = GetState(device);
                var (rate, channels) = state == AudioDeviceState.Active ? GetMixFormat(device) : (0, 0);

                result.Add(new AudioDevice(
                    id, GetName(device), flow, state, id == multimedia, id == communications, rate, channels));
            }
        }

        return result;
    }

    public static string? GetDefaultDeviceId(AudioFlow flow = AudioFlow.Playback, AudioRole role = AudioRole.Multimedia) =>
        TryGetDefaultId(ComClasses.CreateDeviceEnumerator(), flow, role);

    /// <summary>App-Sessions aller aktiven Wiedergabegeräte (ohne Systemklänge).</summary>
    public static IReadOnlyList<AudioSession> GetSessions()
    {
        var enumerator = ComClasses.CreateDeviceEnumerator();
        enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE.DEVICE_STATE_ACTIVE, out var collection);
        collection.GetCount(out var deviceCount);

        var result = new List<AudioSession>();
        var names = ProcessSnapshot.Capture();

        for (uint d = 0; d < deviceCount; d++)
        {
            collection.Item(d, out var device);
            var deviceName = GetName(device);
            var manager = Activate<IAudioSessionManager2>(device);
            var sessions = manager.GetSessionEnumerator();
            sessions.GetCount(out var sessionCount);

            for (var s = 0; s < sessionCount; s++)
            {
                sessions.GetSession(s, out var control);
                try
                {
                    var control2 = (IAudioSessionControl2)control;
                    control2.GetProcessId(out var pid);
                    if (pid == 0)
                    {
                        continue;
                    }

                    var state = GetSessionState(control);
                    var peak = 0f;
                    if (control is IAudioMeterInformation meter)
                    {
                        meter.GetPeakValue(out peak);
                    }

                    result.Add(new AudioSession(
                        (int)pid,
                        names.NameOf((int)pid) ?? $"PID {pid}",
                        deviceName,
                        state == AudioSessionState.AudioSessionStateActive,
                        peak));
                }
                catch (COMException)
                {
                    // Session ist während der Aufzählung verschwunden.
                }
            }
        }

        return result;
    }

    internal static IMMDevice GetDevice(string id)
    {
        var enumerator = ComClasses.CreateDeviceEnumerator();
        unsafe
        {
            fixed (char* pointer = id)
            {
                enumerator.GetDevice(new PCWSTR(pointer), out var device);
                return device;
            }
        }
    }

    internal static unsafe T Activate<T>(IMMDevice device)
        where T : class
    {
        var iid = typeof(T).GUID;
        device.Activate(&iid, CLSCTX.CLSCTX_ALL, null, out var instance);
        return (T)instance;
    }

    internal static bool IsMuted(string deviceId)
    {
        var volume = Activate<IAudioEndpointVolume>(GetDevice(deviceId));
        unsafe
        {
            BOOL muted;
            volume.GetMute(&muted);
            return muted;
        }
    }

    internal static void SetMuted(string deviceId, bool muted)
    {
        var volume = Activate<IAudioEndpointVolume>(GetDevice(deviceId));
        unsafe
        {
            volume.SetMute(muted, null);
        }
    }

    private static unsafe AudioSessionState GetSessionState(IAudioSessionControl control)
    {
        AudioSessionState state;
        control.GetState(&state);
        return state;
    }

    private static string? TryGetDefaultId(IMMDeviceEnumerator enumerator, AudioFlow flow, AudioRole role)
    {
        try
        {
            enumerator.GetDefaultAudioEndpoint(ToDataFlow(flow), (ERole)(int)role, out var device);
            return GetId(device);
        }
        catch (Exception ex) when (ex is COMException or FileNotFoundException)
        {
            return null; // Kein Gerät dieser Richtung vorhanden.
        }
    }

    private static EDataFlow ToDataFlow(AudioFlow flow) =>
        flow == AudioFlow.Playback ? EDataFlow.eRender : EDataFlow.eCapture;

    private static unsafe string GetId(IMMDevice device)
    {
        PWSTR id;
        device.GetId(&id);
        try
        {
            return id.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(id.Value);
        }
    }

    private static unsafe AudioDeviceState GetState(IMMDevice device)
    {
        DEVICE_STATE state;
        device.GetState(&state);
        return state switch
        {
            DEVICE_STATE.DEVICE_STATE_ACTIVE => AudioDeviceState.Active,
            DEVICE_STATE.DEVICE_STATE_DISABLED => AudioDeviceState.Disabled,
            DEVICE_STATE.DEVICE_STATE_UNPLUGGED => AudioDeviceState.Unplugged,
            _ => AudioDeviceState.NotPresent
        };
    }

    private static unsafe string GetName(IMMDevice device)
    {
        try
        {
            device.OpenPropertyStore(STGM.STGM_READ, out var store);
            var key = PInvoke.PKEY_Device_FriendlyName;
            store.GetValue(&key, out var value);
            try
            {
                return value.Anonymous.Anonymous.Anonymous.pwszVal.ToString();
            }
            finally
            {
                PInvoke.PropVariantClear(ref value);
            }
        }
        catch (COMException)
        {
            return GetId(device);
        }
    }

    private static unsafe (int Rate, int Channels) GetMixFormat(IMMDevice device)
    {
        try
        {
            var client = Activate<IAudioClient>(device);
            WAVEFORMATEX* format;
            client.GetMixFormat(&format);
            try
            {
                return ((int)format->nSamplesPerSec, format->nChannels);
            }
            finally
            {
                PInvoke.CoTaskMemFree(format);
                Marshal.ReleaseComObject(client);
            }
        }
        catch (Exception ex) when (ex is COMException or Win32Exception)
        {
            return (0, 0);
        }
    }

    private sealed class NotificationClient(Action changed) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(PCWSTR pwstrDeviceId, DEVICE_STATE dwNewState) => changed();

        public void OnDeviceAdded(PCWSTR pwstrDeviceId) => changed();

        public void OnDeviceRemoved(PCWSTR pwstrDeviceId) => changed();

        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, PCWSTR pwstrDefaultDeviceId) => changed();

        public void OnPropertyValueChanged(PCWSTR pwstrDeviceId, PROPERTYKEY key)
        {
            // Eigenschaftsänderungen (z. B. Lautstärke) sind für die Geräteliste ohne Belang.
        }
    }
}
