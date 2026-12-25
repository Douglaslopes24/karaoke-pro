namespace KaraokePro.Audio.Devices;

public enum AudioDirection
{
    Output,
    Input,
}

/// <summary>Como o dispositivo está ligado ao computador; muda o que esperar dele.</summary>
public enum AudioConnection
{
    Unknown,

    /// <summary>Placa de som da máquina: P2, alto-falantes internos.</summary>
    Jack,
    Usb,

    /// <summary>Atraso alto e variável; como microfone, também qualidade de telefone.</summary>
    Bluetooth,

    /// <summary>Televisão ou monitor.</summary>
    Hdmi,
    Asio,
    Virtual,
}

public sealed record AudioDevice
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required AudioDirection Direction { get; init; }

    public AudioConnection Connection { get; init; }

    /// <summary>Canais e frequência que o dispositivo usa agora; nenhum valor é presumido.</summary>
    public int Channels { get; init; }

    public int SampleRate { get; init; }

    /// <summary>É o dispositivo padrão do Windows.</summary>
    public bool IsDefault { get; init; }
}

/// <param name="Exclusive">Tenta o modo exclusivo; se o dispositivo não aceitar, usa o compartilhado.</param>
/// <param name="BufferMs">Áudio preparado com antecedência. Menos é mais rápido, mais é mais seguro.</param>
public sealed record OutputRequest(string DeviceId, bool Exclusive = false, int BufferMs = 30);

/// <summary>
/// Pede os próximos quadros, em estéreo intercalado a <see cref="AudioFormat.SampleRate"/>.
/// <paramref name="playsAtMs"/> é quando o primeiro deles sairá na caixa, no relógio do sistema.
/// Chamado na linha de execução do áudio: não pode esperar por nada.
/// </summary>
public delegate void RenderCallback(Span<float> stereo, double playsAtMs);

public interface IOutputStream : IDisposable
{
    AudioDevice Device { get; }

    bool IsExclusive { get; }

    /// <summary>Do pedido dos quadros até eles saírem.</summary>
    double LatencyMs { get; }
}

/// <summary>O dispositivo não abriu; a mensagem é para quem usa.</summary>
public sealed class AudioDeviceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Acesso ao som do computador. Há uma versão para o Windows e uma simulada.</summary>
public interface IAudioBackend : IDisposable
{
    /// <summary>Um dispositivo entrou, saiu ou o padrão mudou.</summary>
    event Action? DevicesChanged;

    IReadOnlyList<AudioDevice> Devices(AudioDirection direction);

    /// <param name="failed">Chamado uma vez se o dispositivo sumir ou falhar depois de aberto; o fluxo não volta sozinho.</param>
    /// <exception cref="AudioDeviceException">O dispositivo não existe, está ocupado ou recusou o formato.</exception>
    IOutputStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed);
}

public static class AudioFormat
{
    /// <summary>Tudo dentro do programa corre a 48 kHz; cada dispositivo é convertido na entrada ou na saída.</summary>
    public const int SampleRate = 48_000;

    public const double FramesPerMs = SampleRate / 1000.0;
}
