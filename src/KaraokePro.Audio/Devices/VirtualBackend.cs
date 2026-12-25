using KaraokePro.Core.Time;

namespace KaraokePro.Audio.Devices;

/// <summary>
/// Dispositivos simulados: servem aos testes e a computadores sem placa de som. Com um relógio
/// manual, o áudio só anda quando <see cref="Advance"/> é chamado e o resultado é sempre o mesmo.
/// </summary>
public sealed class VirtualBackend(IMonotonicClock clock) : IAudioBackend
{
    private const int BlockMs = 10;

    private readonly Lock _lock = new();
    private readonly List<AudioDevice> _devices = [];
    private readonly List<VirtualOutput> _outputs = [];

    public event Action? DevicesChanged;

    /// <summary>Guarda tudo o que sai, para conferir. Desligado fora dos testes: cresceria sem parar.</summary>
    public bool Record { get; init; }

    /// <summary>Faz a próxima abertura falhar com esta mensagem.</summary>
    public string? RefuseToOpen { get; set; }

    public IReadOnlyList<VirtualOutput> Outputs
    {
        get
        {
            lock (_lock)
            {
                return [.. _outputs];
            }
        }
    }

    public IReadOnlyList<AudioDevice> Devices(AudioDirection direction)
    {
        lock (_lock)
        {
            return [.. _devices.Where(d => d.Direction == direction)];
        }
    }

    public AudioDevice Add(string id, AudioDirection direction = AudioDirection.Output, string? name = null, bool isDefault = false, int channels = 2, int sampleRate = AudioFormat.SampleRate, AudioConnection connection = AudioConnection.Virtual)
    {
        var device = new AudioDevice { Id = id, Name = name ?? id, Direction = direction, Channels = channels, SampleRate = sampleRate, IsDefault = isDefault, Connection = connection };
        lock (_lock)
        {
            if (isDefault)
            {
                ClearDefault(direction);
            }

            _devices.Add(device);
        }

        DevicesChanged?.Invoke();
        return device;
    }

    public void SetDefault(string id)
    {
        lock (_lock)
        {
            var index = _devices.FindIndex(d => d.Id == id);
            ClearDefault(_devices[index].Direction);
            _devices[index] = _devices[index] with { IsDefault = true };
        }

        DevicesChanged?.Invoke();
    }

    /// <summary>Puxa o cabo.</summary>
    public void Remove(string id)
    {
        List<VirtualOutput> cut;
        lock (_lock)
        {
            _devices.RemoveAll(d => d.Id == id);
            cut = _outputs.FindAll(o => o.Device.Id == id);
        }

        cut.ForEach(o => o.Fail(new AudioDeviceException("O dispositivo foi desconectado.")));
        DevicesChanged?.Invoke();
    }

    public IOutputStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed)
    {
        lock (_lock)
        {
            var device = _devices.Find(d => d.Id == request.DeviceId && d.Direction == AudioDirection.Output) ?? throw new AudioDeviceException("O dispositivo não existe.");
            if (RefuseToOpen is { } reason)
            {
                throw new AudioDeviceException(reason);
            }

            var output = new VirtualOutput(this, device, request, render, failed, clock, Record);
            _outputs.Add(output);
            return output;
        }
    }

    /// <summary>Faz o tempo andar, bloco a bloco, em todos os dispositivos abertos.</summary>
    public void Advance(double ms)
    {
        if (clock is not ManualClock manual)
        {
            throw new InvalidOperationException("O tempo só pode ser empurrado com um relógio manual.");
        }

        for (var left = ms; left > 0; left -= BlockMs)
        {
            foreach (var output in Outputs)
            {
                output.Render(BlockMs);
            }

            manual.Advance(Math.Min(BlockMs, left));
        }
    }

    public void Dispose()
    {
        foreach (var output in Outputs)
        {
            output.Dispose();
        }
    }

    private void ClearDefault(AudioDirection direction)
    {
        for (var i = 0; i < _devices.Count; i++)
        {
            if (_devices[i].Direction == direction)
            {
                _devices[i] = _devices[i] with { IsDefault = false };
            }
        }
    }

    public sealed class VirtualOutput : IOutputStream
    {
        private readonly VirtualBackend _owner;
        private readonly RenderCallback _render;
        private readonly Action<AudioDeviceException> _failed;
        private readonly IMonotonicClock _clock;
        private readonly List<float>? _recording;
        private readonly Thread? _thread;
        private readonly double _startMs;
        private long _framesDone;
        private volatile bool _stopped;

        internal VirtualOutput(VirtualBackend owner, AudioDevice device, OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed, IMonotonicClock clock, bool record)
        {
            _owner = owner;
            Device = device;
            LatencyMs = request.BufferMs;
            _render = render;
            _failed = failed;
            _clock = clock;
            _recording = record ? [] : null;
            _startMs = clock.NowMs;
            if (clock is not ManualClock)
            {
                _thread = AudioThread.Start("Saída virtual", Run);
            }
        }

        public AudioDevice Device { get; }

        public bool IsExclusive => false;

        public double LatencyMs { get; }

        /// <summary>Quando o primeiro quadro gravado soou.</summary>
        public double RecordingStartMs => _startMs + LatencyMs;

        /// <summary>O que saiu até agora, em estéreo intercalado.</summary>
        public float[] Recording
        {
            get
            {
                lock (_recording!)
                {
                    return [.. _recording];
                }
            }
        }

        public void Dispose()
        {
            _stopped = true;
            if (_thread is not null && _thread != Thread.CurrentThread)
            {
                _thread.Join();
            }

            lock (_owner._lock)
            {
                _owner._outputs.Remove(this);
            }
        }

        internal void Render(double ms)
        {
            if (_stopped)
            {
                return;
            }

            var frames = (int)(ms * AudioFormat.FramesPerMs);
            Span<float> block = stackalloc float[frames * 2];
            block.Clear();
            _render(block, RecordingStartMs + (_framesDone / AudioFormat.FramesPerMs));
            _framesDone += frames;
            if (_recording is not null)
            {
                lock (_recording)
                {
                    _recording.AddRange(block);
                }
            }
        }

        internal void Fail(AudioDeviceException error)
        {
            _stopped = true;
            _failed(error);
        }

        private void Run()
        {
            try
            {
                while (!_stopped)
                {
                    // Atrasado demais (computador suspenso): recomeça daqui em vez de correr atrás.
                    var due = (long)((_clock.NowMs - _startMs) * AudioFormat.FramesPerMs);
                    if (due - _framesDone > AudioFormat.SampleRate / 2)
                    {
                        _framesDone = due;
                    }

                    while (_framesDone <= due && !_stopped)
                    {
                        Render(BlockMs);
                    }

                    Thread.Sleep(BlockMs / 2);
                }
            }
            catch (Exception error)
            {
                Fail(new AudioDeviceException("A saída simulada falhou.", error));
            }
        }
    }
}
