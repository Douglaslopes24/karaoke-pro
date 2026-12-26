using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;
using KaraokePro.Audio.Voice;

namespace KaraokePro.Audio.Capture;

/// <summary>O que a proteção contra microfonia está fazendo.</summary>
/// <param name="Cuts">Frequências cortadas agora.</param>
/// <param name="LoweredDb">Quanto a voz foi abaixada nas caixas porque só os cortes não bastavam.</param>
/// <param name="Hertz">A última frequência que apitou; zero se nenhuma.</param>
/// <param name="Times">Quantas vezes já apitou.</param>
public sealed record HowlState(int Cuts = 0, double LoweredDb = 0, double Hertz = 0, long Times = 0);

/// <summary>
/// Reconhece a microfonia e corta só a frequência que apita. Todo corte começa como uma pergunta: com o
/// caminho cortado um apito morre, e o que continua soando vinha de alguém. Se o apito foi mais rápido e já
/// tomou conta, cala a voz nas caixas por um instante, abaixa-a e a devolve devagar: subindo aos poucos,
/// cada frequência se mostra ainda baixinho e recebe o corte dela.
/// </summary>
/// <param name="music">O que as caixas tocam: um tom que está na música não é apito. Nulo se não há como saber.</param>
public sealed class HowlGuard(EchoReference? music = null)
{
    // O apito é reconhecido ainda baixo. Passando do segundo limite, quem o pega é o silêncio.
    private const double FaintestDb = -42;
    private const double GrownDb = -18;
    private const double AloneShare = 0.85;
    private const double LateSeconds = 1;

    // Cortado o caminho, o apito acaba em uma volta ou duas, mais o tempo da janela em que ele é visto. O
    // que cai depois disso acabou sozinho.
    private const double AnswerDb = 8;
    private const double AnswerLaps = 2;
    private const double ArrivalMs = 65;

    // Quem cresce depressa está muito acima do ponto e pede um corte mais fundo. A volta do som pelas
    // caixas é avaliada por alto.
    private const double LapSeconds = 0.1;
    private const double SpareDb = 12;
    private const double LeastCutDb = 15;
    private const double MostCutDb = 30;
    private const double InnocentMs = 15_000;

    // O primeiro corte dura pouco, para o caso de ter sido engano. Se o apito volta, fica cada vez mais.
    private const double FirstHoldMs = 20_000;
    private const double LongestHoldMs = 30 * 60_000;
    private const double HoldGrowth = 4;
    private const double ReturnDbPerSecond = 1;

    // Um segundo inteiro de nota pura e alta: ou é um assobio comprido, ou o apito tomou conta. O silêncio
    // nas caixas responde assim que o som que estava a caminho acaba de chegar.
    private const double LoudDb = -20;
    private const int LongFrames = 94;
    private const int Lapse = 8;
    private const double HushDb = 24;
    private const double HushMs = 600;
    private const int QuietFrames = 8;
    private const double LowerALotDb = 6;

    // Uma frequência atrás da outra: os cortes não vão bastar.
    private const int Crowd = 4;
    private const double CrowdedMs = 6000;
    private const double LowerDb = 3;
    private const double MostLoweredDb = 30;
    private const double DuckDb = 12;
    private const double DuckMs = 250;
    private const double LoweredHoldMs = 8000;
    private const double CalmMs = 60_000;

    // A música chega ao microfone sempre mais fraca do que sai das caixas, e com o atraso delas.
    private const double LeakDb = 3;
    private const double MusicMs = 700;

    private readonly HowlEar _ear = new(FaintestDb);
    private readonly Notch[] _notches = [.. Enumerable.Range(0, 8).Select(_ => new Notch())];
    private readonly (double Hertz, double UntilMs)[] _innocents = new (double, double)[8];
    private readonly double[] _confirmedAt = [.. Enumerable.Repeat(double.NegativeInfinity, Crowd)];
    private long _frame;
    private double _heardAtMs;
    private int _innocent;
    private int _confirmed;
    private int _long;
    private double _hushedAtMs = double.NaN;
    private double _hushedDb;
    private int _quiet;
    private double _whistlesUntilMs = double.NegativeInfinity;
    private double _duckUntilMs = double.NegativeInfinity;
    private double _loweredDb;
    private double _loweredAtMs;
    private double _loweredHoldMs = LoweredHoldMs;
    private double _wholeAgainAtMs = double.NegativeInfinity;
    private float _gain = 1;
    private volatile bool _isOn = true;
    private volatile bool _isForgiven;
    private volatile bool _isHowling;
    private volatile HowlState _state = new();

    public bool IsOn
    {
        get => _isOn;
        set => _isOn = value;
    }

    public HowlState State => _state;

    /// <summary>Há um apito agora: o que o microfone capta não é só a voz.</summary>
    public bool IsHowling => _isHowling;

    private double NowMs => _frame * HowlEar.HopMs;

    private bool IsHushed => !double.IsNaN(_hushedAtMs);

    /// <summary>Alguém mexeu no volume: a voz volta à altura pedida, e os cortes continuam.</summary>
    public void Forgive() => _isForgiven = true;

    /// <summary>Linha da captura: observa o som do microfone e o devolve com os cortes.</summary>
    /// <param name="startsAtMs">Quando a primeira amostra foi captada.</param>
    public void Process(Span<float> samples, double startsAtMs)
    {
        if (!_isOn)
        {
            // O que estava cortado volta sem estalo.
            (_loweredDb, _duckUntilMs, _hushedAtMs, _long, _isHowling) = (0, double.NegativeInfinity, double.NaN, 0, false);
            foreach (var notch in _notches)
            {
                notch.Release();
            }

            Cut(samples);
            Publish();
            return;
        }

        while (samples.Length > 0)
        {
            var part = samples[..Math.Min(samples.Length, _ear.Missing)];
            startsAtMs += part.Length / AudioFormat.FramesPerMs;
            if (_ear.Hear(part))
            {
                (_frame, _heardAtMs) = (_frame + 1, startsAtMs);
                Look();
            }

            Cut(part);
            samples = samples[part.Length..];
        }
    }

    private void Cut(Span<float> samples)
    {
        foreach (var notch in _notches)
        {
            notch.Process(samples);
        }

        var wanted = (float)Math.Pow(10, -(_loweredDb + (IsHushed ? HushDb : NowMs < _duckUntilMs ? DuckDb : 0)) / 20);
        if (wanted == 1 && _gain == 1)
        {
            return;
        }

        // Abaixa em poucos milésimos e devolve devagar.
        var glide = wanted < _gain ? 0.004f : 0.0004f;
        foreach (ref var sample in samples)
        {
            _gain += (wanted - _gain) * glide;
            sample *= _gain;
        }

        _gain = Math.Abs(_gain - 1) < 1e-4f && wanted == 1 ? 1 : _gain;
    }

    private void Look()
    {
        var (purest, purestDb) = (0, double.NegativeInfinity);
        foreach (var k in _ear.Peaks)
        {
            var levelDb = _ear.LevelDb(k);
            (purest, purestDb) = levelDb > purestDb && _ear.IsPure(k) ? (k, levelDb) : (purest, purestDb);
            if (levelDb < GrownDb && !IsHushed)
            {
                Examine(k, levelDb);
            }
        }

        Tend();
        Hush(purest, purestDb);
        Return();
        _isHowling = IsHushed || Array.Exists(_notches, n => n.IsAsking);
        Publish();
    }

    /// <summary>Se este tom vem voltando mais forte, corta e espera a resposta. O que ele fez antes do último corte já foi julgado.</summary>
    private void Examine(int k, double levelDb)
    {
        var hertz = _ear.Hertz(k);
        if (IsInnocent(hertz))
        {
            return;
        }

        var notch = Near(hertz);
        var growth = _ear.GrowthOf(k, notch is null ? int.MaxValue : (int)Math.Min(int.MaxValue, (NowMs - notch.AskedAtMs) / HowlEar.HopMs));
        if (growth is not { } seen || IsLate(seen, levelDb) || IsMusic(hertz, levelDb))
        {
            return;
        }

        notch ??= Spare();
        if (notch.DepthDb > 0 && notch.Covers(hertz))
        {
            notch.Deepen(hertz);
        }
        else
        {
            notch.Place(hertz, Math.Clamp((seen.DbPerSecond * LapSeconds) + SpareDb, LeastCutDb, MostCutDb));
        }

        notch.AnswerMs = (seen.LapMs * AnswerLaps) + ArrivalMs;
        notch.Ask(NowMs, levelDb);
    }

    /// <summary>Confere se cada corte respondeu à pergunta e desfaz os que já não fazem falta.</summary>
    private void Tend()
    {
        foreach (var notch in _notches)
        {
            if (notch.IsAsking)
            {
                var (fell, waited) = (notch.Fell(_ear.LevelAround(notch.Hertz, notch.WidthHertz * 2)), NowMs - notch.AskedAtMs);
                if (fell > AnswerDb)
                {
                    Confirm(notch);
                }
                else if (waited > notch.AnswerMs)
                {
                    AskAgain(notch);
                }
            }
            else if (notch.DepthDb > 0 && NowMs - notch.AskedAtMs > notch.HoldMs)
            {
                notch.Relax(ReturnDbPerSecond * HowlEar.HopMs / 1000);
            }
        }
    }

    /// <summary>Continua soando com o caminho cortado. Ou o corte foi estreito demais, ou vem de alguém, ou da música.</summary>
    private void AskAgain(Notch notch)
    {
        if (notch.Asked == 1)
        {
            notch.Deepen(notch.Hertz);
            notch.Ask(NowMs, double.NegativeInfinity);
            return;
        }

        _innocents[_innocent++ % _innocents.Length] = (notch.Hertz, NowMs + InnocentMs);
        notch.Release();
    }

    private void Confirm(Notch notch)
    {
        notch.Asked = 0;
        notch.HoldMs = notch.Hits++ == 0 ? FirstHoldMs : Math.Min(LongestHoldMs, notch.HoldMs * HoldGrowth);
        _state = _state with { Hertz = notch.Hertz, Times = _state.Times + 1 };
        _confirmedAt[_confirmed++ % Crowd] = NowMs;
        if (_confirmedAt.Min() > NowMs - CrowdedMs)
        {
            Lower(LowerDb);
            Array.Fill(_confirmedAt, double.NegativeInfinity);
        }
    }

    /// <summary>O apito já tomou conta? Se ele morrer com a voz calada nas caixas, era microfonia.</summary>
    private void Hush(int purest, double purestDb)
    {
        if (!IsHushed)
        {
            _long = purestDb > LoudDb ? _long + 1 : Math.Max(0, _long - Lapse);
            if (_long < LongFrames || purest == 0 || NowMs <= _whistlesUntilMs)
            {
                return;
            }

            if (IsMusic(_ear.Hertz(purest), purestDb))
            {
                _long = 0;
                return;
            }

            (_hushedAtMs, _hushedDb, _quiet) = (NowMs, purestDb, 0);
            return;
        }

        _quiet = purestDb < _hushedDb - AnswerDb ? _quiet + 1 : 0;
        if (_quiet >= QuietFrames)
        {
            Lower(LowerALotDb);
            _state = _state with { Times = _state.Times + 1 };
        }
        else if (NowMs - _hushedAtMs > HushMs)
        {
            _whistlesUntilMs = NowMs + InnocentMs;
        }
        else
        {
            return;
        }

        (_hushedAtMs, _long) = (double.NaN, 0);
    }

    private void Lower(double db)
    {
        // Voltou a apitar assim que a voz subiu: o motivo continua lá, e ela fica baixa pelo dobro do tempo.
        _loweredHoldMs = _loweredDb > 0 || NowMs - _wholeAgainAtMs < CalmMs ? Math.Min(LongestHoldMs, _loweredHoldMs * 2) : LoweredHoldMs;
        _loweredDb = Math.Min(MostLoweredDb, _loweredDb + db);
        (_loweredAtMs, _duckUntilMs) = (NowMs, NowMs + DuckMs);
    }

    /// <summary>Devolve aos poucos a altura da voz.</summary>
    private void Return()
    {
        if (_isForgiven)
        {
            (_isForgiven, _loweredDb, _loweredHoldMs, _wholeAgainAtMs) = (false, 0, LoweredHoldMs, double.NegativeInfinity);
        }
        else if (_loweredDb > 0 && NowMs - _loweredAtMs > _loweredHoldMs)
        {
            _loweredDb = Math.Max(0, _loweredDb - (ReturnDbPerSecond * HowlEar.HopMs / 1000));
            _wholeAgainAtMs = NowMs;
        }
    }

    /// <summary>O corte que cobre esta frequência agora, ou que já a cobriu e se desfez.</summary>
    private Notch? Near(double hertz)
    {
        Notch? near = null;
        foreach (var notch in _notches)
        {
            if (notch.Covers(hertz) && (near is null || Math.Abs(notch.Hertz - hertz) < Math.Abs(near.Hertz - hertz)))
            {
                near = notch;
            }
        }

        return near;
    }

    /// <summary>Um corte livre; se todos trabalham, o que há mais tempo não faz falta.</summary>
    private Notch Spare()
    {
        var spare = _notches[0];
        foreach (var notch in _notches)
        {
            var (isFree, wasFree) = (notch.DepthDb == 0, spare.DepthDb == 0);
            spare = isFree == wasFree ? notch.AskedAtMs < spare.AskedAtMs ? notch : spare : isFree ? notch : spare;
        }

        return spare;
    }

    /// <summary>
    /// Crescendo assim e sem nada que o encobrisse, um apito teria sido visto há muito tempo, ainda baixinho.
    /// O que já aparece alto é uma voz encorpando a nota.
    /// </summary>
    private static bool IsLate(HowlEar.Growth seen, double levelDb)
        => seen.Share > AloneShare && (levelDb - FaintestDb) / seen.DbPerSecond > LateSeconds;

    /// <summary>As caixas tocaram este mesmo tom há pouco, e mais alto do que ele chega aqui.</summary>
    private bool IsMusic(double hertz, double levelDb)
        => music is not null && music.LoudestDb(hertz, _heardAtMs - MusicMs, _heardAtMs) > levelDb + LeakDb;

    private bool IsInnocent(double hertz)
    {
        foreach (var (innocent, until) in _innocents)
        {
            if (until > NowMs && Math.Abs(innocent - hertz) < Math.Max(8, hertz * 0.015))
            {
                return true;
            }
        }

        return false;
    }

    private void Publish()
    {
        var cuts = 0;
        foreach (var notch in _notches)
        {
            cuts += notch.DepthDb > 0 && !notch.IsAsking ? 1 : 0;
        }

        var lowered = Math.Round(_loweredDb, 1);
        if (_state.Cuts != cuts || _state.LoweredDb != lowered)
        {
            _state = _state with { Cuts = cuts, LoweredDb = lowered };
        }
    }

    /// <summary>Um corte estreito que aparece e some sem estalos.</summary>
    private sealed class Notch
    {
        private const double GlideDb = 0.5;
        private const int Step = 16;

        private Biquad _filter = new(BiquadCoefficients.Identity);
        private double _appliedDb;
        private double _highestDb;

        public double Hertz { get; private set; }

        public double WidthHertz { get; private set; }

        public double DepthDb { get; private set; }

        public double AskedAtMs { get; private set; } = double.NegativeInfinity;

        /// <summary>Quantas perguntas seguidas já fez sem resposta; zero quando não há dúvida.</summary>
        public int Asked { get; set; }

        public bool IsAsking => Asked > 0;

        /// <summary>Até quando esperar pela resposta.</summary>
        public double AnswerMs { get; set; }

        public double HoldMs { get; set; }

        public int Hits { get; set; }

        public bool Covers(double hertz) => Math.Abs(Hertz - hertz) < Math.Max(WidthHertz * 1.5, hertz * 0.05);

        public void Place(double hertz, double depthDb)
        {
            Hits = Covers(hertz) ? Hits : 0;
            (Hertz, WidthHertz, DepthDb) = (hertz, Math.Max(24, hertz / 16), depthDb);
        }

        /// <summary>O corte não bastou, ou o apito escapou para o lado: mais fundo e mais largo, cobrindo os dois.</summary>
        public void Deepen(double hertz)
        {
            WidthHertz = Math.Min(hertz / 3, Math.Max(WidthHertz * 1.6, 2.4 * Math.Abs(hertz - Hertz)));
            Hertz = (Hertz + hertz) / 2;
            DepthDb = Math.Min(MostCutDb, DepthDb + 6);
        }

        public void Ask(double nowMs, double levelDb)
            => (AskedAtMs, _highestDb, Asked) = (nowMs, IsAsking ? Math.Max(_highestDb, levelDb) : levelDb, Asked + 1);

        /// <summary>Quanto o tom caiu desde a pergunta. Antes de cair ele ainda sobe: falta chegar o som que já ia a caminho.</summary>
        public double Fell(double levelDb)
        {
            _highestDb = Math.Max(_highestDb, levelDb);
            return _highestDb - levelDb;
        }

        public void Release() => (DepthDb, Asked) = (0, 0);

        public void Relax(double db) => DepthDb = Math.Max(0, DepthDb - db);

        public void Process(Span<float> samples)
        {
            if (DepthDb == 0 && _appliedDb == 0 && _filter.IsAtRest)
            {
                return;
            }

            for (var start = 0; start < samples.Length; start += Step)
            {
                _appliedDb += Math.Clamp(DepthDb - _appliedDb, -GlideDb, GlideDb);
                _filter.Coefficients = BiquadCoefficients.Peak(AudioFormat.SampleRate, Hertz, -_appliedDb, Hertz / WidthHertz);
                foreach (ref var sample in samples[start..Math.Min(samples.Length, start + Step)])
                {
                    sample = (float)_filter.Process(sample);
                }
            }
        }
    }
}
