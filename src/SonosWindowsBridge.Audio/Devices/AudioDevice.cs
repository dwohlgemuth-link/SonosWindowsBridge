namespace SonosWindowsBridge.Audio.Devices;

public enum AudioFlow
{
    Playback,
    Recording
}

public enum AudioRole
{
    Console,
    Multimedia,
    Communications
}

public enum AudioDeviceState
{
    Active,
    Disabled,
    NotPresent,
    Unplugged
}

/// <summary>Ein Windows-Audio-Endpunkt. <see cref="Id"/> ist stabil und eignet sich zum Speichern.</summary>
public sealed record AudioDevice(
    string Id,
    string Name,
    AudioFlow Flow,
    AudioDeviceState State,
    bool IsDefaultMultimedia,
    bool IsDefaultCommunications,
    int MixSampleRate,
    int MixChannels);

/// <summary>Eine Audio-Session einer App auf einem Wiedergabegerät.</summary>
public sealed record AudioSession(
    int ProcessId,
    string ProcessName,
    string DeviceName,
    bool IsActive,
    float Peak);
