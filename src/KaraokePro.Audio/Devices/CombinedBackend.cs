namespace KaraokePro.Audio.Devices;

/// <summary>Os dispositivos do Windows e os drivers ASIO numa lista só. O primeiro é o principal; dele vem o dispositivo padrão.</summary>
public sealed class CombinedBackend(IAudioBackend main, IAudioBackend asio, Func<string, bool> isAsio) : IAudioBackend
{
    public event Action? DevicesChanged
    {
        add => main.DevicesChanged += value;
        remove => main.DevicesChanged -= value;
    }

    public IReadOnlyList<AudioDevice> Devices(AudioDirection direction) => [.. main.Devices(direction), .. asio.Devices(direction)];

    public IAudioStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed)
        => For(request.DeviceId).OpenOutput(request, render, failed);

    public IAudioStream OpenInput(InputRequest request, CaptureCallback capture, Action<AudioDeviceException> failed)
        => For(request.DeviceId).OpenInput(request, capture, failed);

    public void Dispose()
    {
        asio.Dispose();
        main.Dispose();
    }

    private IAudioBackend For(string deviceId) => isAsio(deviceId) ? asio : main;
}
