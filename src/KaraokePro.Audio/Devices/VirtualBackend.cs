using KaraokePro.Core.Time;

namespace KaraokePro.Audio.Devices;

/// <summary>O que um microfone simulado ouve, e como se comporta.</summary>
/// <param name="Signal">A amostra de um canal num instante, em milissegundos do relógio.</param>
/// <param name="BurstMs">De quanto em quanto tempo o áudio chega: um Bluetooth entrega vários blocos de uma vez.</param>
/// <param name="JitterMs">Quanto os carimbos de tempo tremem.</param>
public sealed record VirtualSound(Func<double, int, double> Signal, int BurstMs = 10, double JitterMs = 0);

/// <summary>
/// Dispositivos simulados: servem aos testes e a computadores sem placa de som. Com um relógio
/// manual, o áudio só anda quando <see cref="Advance"/> é chamado e o resultado é sempre o mesmo.
/// </summary>
public sealed class VirtualBackend(IMonotonicClock clock) : IAudioBackend
{
    private const int BlockMs = 10;

    private readonly Lock _lock = new();
    private readonly List<AudioDevice> _devices = [];
    private readonly List<VirtualStream> _streams = [];
    private readonly Dictionary<string, VirtualSound> _sounds = [];
    private readonly Dictionary<string, double> _paces = [];

    public event Action? DevicesChanged;

    /// <summary>Guarda tudo o que sai, para conferir. Desligado fora dos testes: cresceria sem parar.</summary>
    public bool Record { get; init; }

    /// <summary>Faz a próxima abertura falhar com esta mensagem.</summary>
    public string? RefuseToOpen { get; set; }

    public IReadOnlyList<VirtualOutput> Outputs => Streams<VirtualOutput>();

    public IReadOnlyList<VirtualInput> Inputs => Streams<VirtualInput>();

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

    /// <summary>Liga um microfone simulado, já com o que ele ouve.</summary>
    public AudioDevice AddMicrophone(string id, VirtualSound sound, string? name = null, int channels = 1, int sampleRate = AudioFormat.SampleRate, AudioConnection connection = AudioConnection.Usb)
    {
        Feed(id, sound);
        return Add(id, AudioDirection.Input, name, channels: channels, sampleRate: sampleRate, connection: connection);
    }

    /// <summary>Muda o que um microfone ouve, mesmo com ele aberto.</summary>
    public void Feed(string id, VirtualSound sound)
    {
        lock (_lock)
        {
            _sounds[id] = sound;
        }
    }

    /// <summary>
    /// Adianta (ou atrasa, se negativo) o relógio de um dispositivo, em partes por milhão, a partir da próxima
    /// vez que abrir. Nenhuma placa de verdade anda exatamente no passo do computador.
    /// </summary>
    public void SetDrift(string id, double partsPerMillion)
    {
        lock (_lock)
        {
            _paces[id] = 1 + (partsPerMillion / 1e6);
        }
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
        List<VirtualStream> cut;
        lock (_lock)
        {
            _devices.RemoveAll(d => d.Id == id);
            cut = _streams.FindAll(s => s.Device.Id == id);
        }

        cut.ForEach(s => s.Fail(new AudioDeviceException("O dispositivo foi desconectado.")));
        DevicesChanged?.Invoke();
    }

    public IAudioStream OpenOutput(OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed)
        => Open(request.DeviceId, AudioDirection.Output, device => new VirtualOutput(this, device, request, render, failed, clock));

    public IAudioStream OpenInput(InputRequest request, CaptureCallback capture, Action<AudioDeviceException> failed)
        => Open(request.DeviceId, AudioDirection.Input, device => new VirtualInput(this, device, capture, failed, clock));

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
                output.Step();
            }

            manual.Advance(Math.Min(BlockMs, left));

            // Um microfone só entrega o que já aconteceu.
            foreach (var input in Inputs)
            {
                input.Step();
            }
        }
    }

    public void Dispose()
    {
        foreach (var stream in Streams<VirtualStream>())
        {
            stream.Dispose();
        }
    }

    private T Open<T>(string id, AudioDirection direction, Func<AudioDevice, T> open)
        where T : VirtualStream
    {
        lock (_lock)
        {
            var device = _devices.Find(d => d.Id == id && d.Direction == direction) ?? throw new AudioDeviceException("O dispositivo não existe.");
            if (RefuseToOpen is { } reason)
            {
                throw new AudioDeviceException(reason);
            }

            var stream = open(device);
            _streams.Add(stream);
            stream.Start();
            return stream;
        }
    }

    private List<T> Streams<T>()
    {
        lock (_lock)
        {
            return [.. _streams.OfType<T>()];
        }
    }

    private VirtualSound? Sound(string id)
    {
        lock (_lock)
        {
            return _sounds.GetValueOrDefault(id);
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

    public abstract class VirtualStream : IAudioStream
    {
        private readonly VirtualBackend _owner;
        private readonly Action<AudioDeviceException> _failed;
        private readonly IMonotonicClock _clock;
        private Thread? _thread;

        private protected VirtualStream(VirtualBackend owner, AudioDevice device, Action<AudioDeviceException> failed, IMonotonicClock clock)
        {
            _owner = owner;
            Device = device;
            _failed = failed;
            _clock = clock;
            StartMs = clock.NowMs;
            Pace = owner._paces.GetValueOrDefault(device.Id, 1);
            _owed = 1 - Pace;
        }

        public AudioDevice Device { get; }

        public bool IsExclusive => false;

        public double LatencyMs { get; private protected init; }

        private protected double StartMs { get; }

        /// <summary>O passo do relógio da placa em relação ao do computador.</summary>
        private protected double Pace { get; }

        /// <summary>Blocos já feitos.</summary>
        private protected long Blocks { get; private set; }

        /// <summary>Quantos blocos além do instante atual já precisam estar prontos: a saída anda na frente do som.</summary>
        private protected virtual int Ahead => 0;

        public bool IsStopped => Volatile.Read(ref _stopped);

        private bool _stopped;
        private double _owed;

        public void Dispose()
        {
            Volatile.Write(ref _stopped, true);
            if (_thread is not null && _thread != Thread.CurrentThread)
            {
                _thread.Join();
            }

            lock (_owner._lock)
            {
                _owner._streams.Remove(this);
            }
        }

        internal void Start()
        {
            if (_clock is not ManualClock)
            {
                _thread = AudioThread.Start("Dispositivo virtual", Run);
            }
        }

        /// <summary>Dez milissegundos do computador: um bloco, e de vez em quando nenhum ou dois se a placa anda em outro passo.</summary>
        internal void Step()
        {
            SkipSleep();
            for (_owed += Pace; _owed >= 1 && !IsStopped; _owed--)
            {
                Make();
            }
        }

        internal void Fail(AudioDeviceException error)
        {
            Volatile.Write(ref _stopped, true);
            _failed(error);
        }

        private protected abstract void Handle();

        private long Due => (long)((_clock.NowMs - StartMs) * Pace / BlockMs) + Ahead;

        /// <summary>Atrasado demais (computador suspenso): recomeça daqui em vez de correr atrás.</summary>
        private void SkipSleep()
        {
            if (Due - Blocks > 500 / BlockMs)
            {
                Blocks = Due;
            }
        }

        private void Make()
        {
            Handle();
            Blocks++;
        }

        private void Run()
        {
            try
            {
                while (!IsStopped)
                {
                    SkipSleep();
                    for (var due = Due; Blocks < due && !IsStopped;)
                    {
                        Make();
                    }

                    Thread.Sleep(BlockMs / 2);
                }
            }
            catch (Exception error)
            {
                Fail(new AudioDeviceException("O dispositivo simulado falhou.", error));
            }
        }
    }

    public sealed class VirtualOutput : VirtualStream
    {
        // Cinco segundos e meio do que soou, para os microfones simulados que ouvem a caixa.
        private const int Remembered = 1 << 18;

        private readonly RenderCallback _render;
        private readonly List<float>? _recording;
        private readonly float[] _recent = new float[Remembered];
        private long _played;

        internal VirtualOutput(VirtualBackend owner, AudioDevice device, OutputRequest request, RenderCallback render, Action<AudioDeviceException> failed, IMonotonicClock clock)
            : base(owner, device, failed, clock)
        {
            LatencyMs = request.BufferMs;
            _render = render;
            _recording = owner.Record ? [] : null;
        }

        /// <summary>Quando o primeiro quadro gravado soou.</summary>
        public double RecordingStartMs => StartMs + LatencyMs;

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

        private protected override int Ahead => 1;

        /// <summary>O que se ouvia na caixa num instante dos últimos segundos, com os dois lados somados.</summary>
        public double HeardAt(double timeMs)
        {
            var frame = (long)Math.Round((timeMs - RecordingStartMs) * Pace * AudioFormat.FramesPerMs);
            var played = Volatile.Read(ref _played);
            return frame >= 0 && frame < played && frame >= played - Remembered ? _recent[frame & (Remembered - 1)] : 0;
        }

        private protected override void Handle()
        {
            Span<float> block = stackalloc float[(int)(BlockMs * AudioFormat.FramesPerMs) * 2];
            block.Clear();
            _render(block, RecordingStartMs + (Blocks * BlockMs / Pace));
            for (var i = 0; i < block.Length / 2; i++)
            {
                _recent[(_played + i) & (Remembered - 1)] = (block[i * 2] + block[(i * 2) + 1]) / 2;
            }

            Volatile.Write(ref _played, _played + (block.Length / 2));
            if (_recording is not null)
            {
                lock (_recording)
                {
                    _recording.AddRange(block);
                }
            }
        }
    }

    public sealed class VirtualInput : VirtualStream
    {
        private readonly VirtualBackend _owner;
        private readonly InputConverter _converter;
        private readonly Random _shake = new(20);
        private readonly List<(float[] Samples, double AtMs)> _waiting = [];
        private int _lost;
        private bool _afterBreak;

        internal VirtualInput(VirtualBackend owner, AudioDevice device, CaptureCallback capture, Action<AudioDeviceException> failed, IMonotonicClock clock)
            : base(owner, device, failed, clock)
        {
            _owner = owner;
            _converter = new InputConverter(device.SampleRate, device.Channels, capture);
        }

        /// <summary>Perde os próximos blocos, como um USB que engasga.</summary>
        public void Lose(int ms) => Interlocked.Add(ref _lost, ms / BlockMs);

        private protected override void Handle()
        {
            var sound = _owner.Sound(Device.Id);
            if (Volatile.Read(ref _lost) > 0)
            {
                Interlocked.Decrement(ref _lost);
                _afterBreak = true;
                return;
            }

            // Os quadros são contados desde a abertura: numa frequência como 44,1 kHz eles não cabem certo num bloco.
            var from = FrameAt(Blocks * BlockMs);
            var samples = new float[(FrameAt((Blocks + 1) * BlockMs) - from) * Device.Channels];
            var frameMs = 1000.0 / (Device.SampleRate * Pace);
            var startsAtMs = StartMs + (from * frameMs);
            for (var i = 0; sound is not null && i < samples.Length; i++)
            {
                samples[i] = (float)Math.Clamp(sound.Signal(startsAtMs + (i / Device.Channels * frameMs), i % Device.Channels), -1, 1);
            }

            _waiting.Add((samples, startsAtMs + ((_shake.NextDouble() - 0.5) * 2 * (sound?.JitterMs ?? 0))));
            if (_waiting.Count * BlockMs < (sound?.BurstMs ?? BlockMs))
            {
                return;
            }

            foreach (var (block, atMs) in _waiting)
            {
                _converter.Push(block, atMs, _afterBreak);
                _afterBreak = false;
            }

            _waiting.Clear();
        }

        private long FrameAt(double ms) => (long)Math.Round(ms * Device.SampleRate / 1000);
    }
}
