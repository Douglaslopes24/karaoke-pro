using KaraokePro.Audio.Playback;
using KaraokePro.Audio.Voice;
using KaraokePro.Scoring;

namespace KaraokePro.Server.Performances;

/// <summary>
/// Anota em que ponto da música caiu cada medida de um microfone. Quem entrega as medidas é a linha da
/// análise da voz: aqui só se guarda.
/// </summary>
internal sealed class VoiceRecorder
{
    /// <summary>Quanto a música pode andar além do relógio antes de se dizer que ela pulou.</summary>
    private const double JumpMs = 60;

    /// <summary>Quem recomeça uma música que mal começou não tem ponto antigo a descartar.</summary>
    private const double JustStartedMs = 1000;

    private readonly Lane _lane;
    private readonly Lock _lock = new();
    private readonly VoiceTrack _track = new();
    private volatile Func<double, SongPosition> _positionAt;
    private double _delayMs;
    private double _lastSongMs;
    private double _lastTimeMs;
    private bool _isOldTake;
    private int _same;

    /// <param name="positionAt">Em que ponto da música o ouvinte estava num instante.</param>
    /// <param name="restartedAtMs">
    /// A mesma música recomeçou neste instante, mas ainda soa o ponto antigo: nada vale até ela pular. Nulo
    /// quando se acompanha desde a chamada.
    /// </param>
    public VoiceRecorder(Lane lane, Func<double, SongPosition> positionAt, double? restartedAtMs = null)
    {
        _lane = lane;
        _positionAt = positionAt;
        _lastTimeMs = restartedAtMs ?? 0;
        _lastSongMs = restartedAtMs is null ? double.NaN : positionAt(_lastTimeMs).Ms;
        _isOldTake = _lastSongMs > JustStartedMs;
    }

    /// <summary>O que foi ouvido até a última <see cref="Update"/>.</summary>
    public VoiceTrack Heard { get; } = new();

    /// <summary>Quanto este microfone ouve depois da hora marcada para a música soar.</summary>
    public double DelayMs
    {
        get => Volatile.Read(ref _delayMs);
        set => Volatile.Write(ref _delayMs, value);
    }

    /// <summary>A música saiu do palco; a voz que ainda está a caminho usa o que se sabia dela.</summary>
    public void Close(PositionTrack history) => _positionAt = ms => history.At(ms) ?? default;

    public void Hear(VoiceFrame frame)
    {
        var timeMs = frame.TimeMs - DelayMs;
        var position = _positionAt(timeMs);
        if (!position.IsMoving)
        {
            return;
        }

        lock (_lock)
        {
            var (advanced, elapsed) = (position.Ms - _lastSongMs, timeMs - _lastTimeMs);
            (_lastSongMs, _lastTimeMs) = (position.Ms, timeMs);
            if (_isOldTake)
            {
                if (Math.Abs(advanced - elapsed) <= JumpMs)
                {
                    return;
                }

                _isOldTake = false;
                advanced = elapsed;
            }

            var flags = (SampleFlags)frame.Flags;
            if (advanced < -JumpMs)
            {
                // Voltar a um trecho em que ninguém tinha o que cantar não muda nada.
                flags |= _lane.HasNotes(position.Ms, _track.UntilMs) ? SampleFlags.AfterReturn : 0;
                _track.Rewind(position.Ms);
                _same = Math.Min(_same, _track.Count);
            }
            else if (advanced > elapsed + JumpMs)
            {
                flags |= SampleFlags.AfterSkip;
            }

            _track.Add(new VoiceSample(position.Ms, frame.LevelDb, frame.Note, frame.Clarity, flags));
        }
    }

    /// <summary>Traz para <see cref="Heard"/> o que chegou desde a última vez.</summary>
    public void Update()
    {
        lock (_lock)
        {
            Heard.Follow(_track, _same);
            _same = _track.Count;
        }
    }
}
