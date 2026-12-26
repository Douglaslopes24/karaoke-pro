using KaraokePro.Audio.Playback;

namespace KaraokePro.Server.Stage;

/// <summary>
/// O teste de imagem e som: um estalo nas caixas e uma marca na televisão a cada segundo, na mesma hora.
/// Para sozinho quando alguém vai cantar, ou se for esquecido ligado.
/// </summary>
public sealed class SyncTest : IDisposable
{
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(3);

    private readonly AudioOutput _output;
    private readonly StageService _stage;
    private readonly Timer _end;
    private readonly Lock _lock = new();
    private SyncClicks? _clicks;

    public SyncTest(AudioOutput output, StageService stage)
    {
        (_output, _stage) = (output, stage);
        _end = new Timer(_ => Stop());
        stage.StateChanged += () =>
        {
            if (stage.State.Phase != StagePhase.Idle)
            {
                Stop();
            }
        };
    }

    public event Action? Changed;

    public bool IsOn { get; private set; }

    /// <exception cref="StageException">Há uma música no palco.</exception>
    public void Start()
    {
        lock (_lock)
        {
            if (_stage.State.Phase != StagePhase.Idle)
            {
                throw new StageException("Pare a música antes de fazer o teste.");
            }

            _end.Change(Longest, Timeout.InfiniteTimeSpan);
            if (_clicks is not null)
            {
                return;
            }

            _output.Attach(_clicks = new SyncClicks());
            IsOn = true;
        }

        Changed?.Invoke();
    }

    public void Stop()
    {
        lock (_lock)
        {
            if (_clicks is null)
            {
                return;
            }

            _output.Detach(_clicks);
            (_clicks, IsOn) = (null, false);
            _end.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        Changed?.Invoke();
    }

    public void Dispose() => _end.Dispose();
}
