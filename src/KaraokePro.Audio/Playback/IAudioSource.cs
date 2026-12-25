namespace KaraokePro.Audio.Playback;

/// <summary>Som decodificado, em estéreo intercalado a 48 kHz.</summary>
public interface IAudioSource : IDisposable
{
    /// <summary>Preenche o máximo que puder, esperando se preciso.</summary>
    /// <returns>Quadros lidos; zero no fim da música.</returns>
    /// <exception cref="SongSoundException">O arquivo não pôde ser decodificado.</exception>
    int Read(Span<float> stereo);
}

/// <summary>De onde sai o som de uma música; pode ser aberto várias vezes, em qualquer ponto.</summary>
public interface ISongSound
{
    IAudioSource Open(double startMs);
}

/// <summary>A música não toca; a mensagem é para quem usa.</summary>
public sealed class SongSoundException(string message, Exception? inner = null) : Exception(message, inner);
