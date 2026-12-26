using System.Numerics;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Voice;

/// <summary>
/// Desconta do microfone a música que chega pelas caixas. Sabe exatamente o que está tocando e
/// aprende o caminho até o microfone: volume, atraso, reflexos da sala.
///
/// O filtro que vale é cuidadoso: adaptativo em frequência, dividido em partes, com passo de Kalman. Além
/// do caminho, guarda quanta dúvida tem dele em cada raia; quando alguém canta por cima, aprende devagar
/// em vez de desaprender, e o que ainda não sabe descontar informa em <see cref="Residue"/>. O caminho
/// inteiro leva segundos para ser aprendido, mas o volume dele aparece logo: entre uma palavra e outra,
/// tudo o que o microfone ouve com a música tocando é o máximo que ela pode estar vazando.
///
/// Um segundo filtro, o batedor, aprende depressa e sem prudência. Serve para notar que a sala mudou:
/// ligaram o microfone no meio da música, trocaram a caixa de lugar. Só que quem canta a melodia junto
/// com a música também o engana por um instante. A diferença é que o caminho da caixa continua o mesmo, e
/// a fase de uma voz escorrega: o que o batedor achou só é aceito se ainda servir meio segundo depois.
/// </summary>
public sealed class EchoCanceller
{
    /// <summary>Amostras por bloco.</summary>
    public const int Block = 256;

    /// <summary>Raias de <see cref="Residue"/>.</summary>
    public const int Bins = Block + 1;

    // Quanto o caminho pode mudar de um bloco para o outro: o microfone anda na mão de quem canta.
    private const double Persistence = 0.9985;

    /// <summary>O vazamento mais forte que se espera encontrar, em relação ao som digital.</summary>
    private const double StrongestLeak = 6;

    /// <summary>O vazamento de uma frequência pode passar bastante do que se mediu na faixa inteira.</summary>
    private const double LeakMargin = 6;

    /// <summary>O microfone pode ter chegado mais perto da caixa: a medida antiga vale cada vez menos, 2 dB por segundo.</summary>
    private const double LeakRise = 1.005;

    /// <summary>Um corte de 20 ms entre duas notas da música não diz nada do vazamento: vale o mais forte destes blocos.</summary>
    private const int HeardBlocks = 3;

    // Um tom novo na música é uma raia bem mais forte do que vinha sendo. Do caminho já se sabe o volume, mas
    // o que se aprendeu com o tom anterior não garante a fase deste: metade dele volta a ser dúvida.
    private const double NewTone = 12;
    private const double NewToneDoubt = 0.5;

    /// <summary>Um microfone no mudo manda zeros, ou quase: -90 dB. Com ele não se aprende nada.</summary>
    private const double Mute = Block * 1e-9;

    // Um desconto que piora o som é tolerado por uns 200 ms.
    private const double Memory = 0.95;
    private const double Harmful = 1.3;

    /// <summary>Por quantos blocos o que o batedor achou é posto à prova: meio segundo.</summary>
    private const int TrialBlocks = 48;

    // Vazamento de verdade fica abaixo de 0,2 na prova; gente cantando junto com a melodia, acima de 0,8.
    private const double TrialPasses = 0.4;

    /// <summary>Com menos do que isto sobrando da entrada, o filtro cuidadoso vai bem e não há o que trocar.</summary>
    private const double Failing = 0.3;

    // Quantas partes de cada filtro são aparadas por bloco.
    private const int Constrained = 6;
    private const int ConstrainedOfScout = 1;

    /// <summary>Uma oitava por faixa.</summary>
    private static readonly int[] Bands = [0, 4, 8, 16, 32, 64, 128, Bins];

    private readonly int _parts;
    private readonly Fft _fft = new(Block * 2);
    private readonly Spectrum[] _music;
    private readonly Route _careful;
    private readonly Route _scout;
    private readonly Route _trial;
    private readonly double[][] _doubt;
    private readonly Spectrum _spectrum = new(Bins);
    private readonly double[] _loudness = Spectrum.Values(Bins);
    private readonly double[] _scale = Spectrum.Values(Bins);
    private readonly double[] _residue = Spectrum.Values(Bins);
    private readonly double[][] _playing;
    private readonly double[][] _heard = Rows(HeardBlocks, () => new double[Bands.Length - 1]);
    private readonly double[] _leak = new double[Bands.Length - 1];
    private readonly float[] _musicFrame = new float[Block * 2];
    private readonly float[] _time = new float[Block * 2];
    private int _newest;
    private int _newestHeard;
    private int _silentBlocks;
    private int _trialAge;
    private (double Input, double Careful, double Trial) _left;
    private double _recentInput;
    private double _recentOutput;

    /// <param name="parts">Alcance: cada parte cobre 10,7 ms do caminho entre a caixa e o microfone.</param>
    public EchoCanceller(int parts = 24)
    {
        _parts = parts;
        _music = Rows(parts, () => new Spectrum(Bins));
        _playing = Rows(parts, () => new double[Bands.Length - 1]);
        _doubt = Rows(parts, () => Spectrum.Values(Bins));
        _careful = new Route(parts);
        _scout = new Route(parts);
        _trial = new Route(parts);
        Reset();
    }

    /// <summary>Energia da música que ainda pode restar em cada raia da saída, pela própria estimativa de erro.</summary>
    public ReadOnlySpan<double> Residue => _residue.AsSpan(0, Bins);

    /// <summary>Quanto da entrada do último bloco era música, de 0 a 1.</summary>
    public double MusicShare { get; private set; }

    public void Reset()
    {
        foreach (var music in _music)
        {
            music.Clear();
        }

        foreach (var row in _playing.Concat(_heard))
        {
            Array.Clear(row);
        }

        _careful.Clear();
        _scout.Clear();
        _trial.Clear();
        DoubtEverything();
        Array.Clear(_residue);
        Array.Clear(_musicFrame);
        _silentBlocks = _parts;
        _trialAge = 0;
        _left = default;
        (_recentInput, _recentOutput) = (0, 0);
        MusicShare = 0;
    }

    /// <summary>O microfone passou a chegar mais forte ou mais fraco: o caminho é o mesmo, em outra medida.</summary>
    public void Rescale(double ratio)
    {
        var power = ratio * ratio;
        _careful.Rescale(ratio);
        _scout.Rescale(ratio);
        _trial.Rescale(ratio);
        foreach (var row in _doubt.Concat(_heard))
        {
            Spectrum.Scale(row, power);
        }

        Spectrum.Scale(_leak, power);
        _left = (_left.Input * power, _left.Careful * power, _left.Trial * power);
        (_recentInput, _recentOutput) = (_recentInput * power, _recentOutput * power);
    }

    /// <param name="microphone">Um bloco do microfone.</param>
    /// <param name="music">O que saía das caixas naquele mesmo intervalo.</param>
    /// <param name="voice">O microfone sem a música. Pode ser o mesmo vetor da entrada.</param>
    public void Process(ReadOnlySpan<float> microphone, ReadOnlySpan<float> music, Span<float> voice)
    {
        _silentBlocks = music.IndexOfAnyExcept(0f) >= 0 ? 0 : _silentBlocks + 1;
        if (_silentBlocks < _parts)
        {
            Remember(music);
            var input = Energy(microphone);
            if (input > Mute)
            {
                Cancel(microphone, input, voice);
                return;
            }
        }

        // Nada tocando, nem reflexo do que tocou, ou microfone no mudo: o som passa intacto.
        microphone.CopyTo(voice);
        Array.Clear(_residue);
        MusicShare = 0;
    }

    private void Remember(ReadOnlySpan<float> music)
    {
        _musicFrame.AsSpan(Block).CopyTo(_musicFrame);
        music.CopyTo(_musicFrame.AsSpan(Block));
        _newest = (_newest + _parts - 1) % _parts;
        _fft.Forward(_musicFrame, _music[_newest]);
        for (var b = 0; b < _leak.Length; b++)
        {
            _playing[_newest][b] = Energy(_music[_newest], b);
        }
    }

    private void Cancel(ReadOnlySpan<float> microphone, double input, Span<float> voice)
    {
        Array.Clear(_loudness);
        foreach (var music in _music)
        {
            music.AddPowerTo(_loudness);
        }

        var output = Subtract(_careful, microphone);
        Subtract(_scout, microphone);
        _left = (_left.Input + input, _left.Careful + output, _left.Trial + Subtract(_trial, microphone));
        if (++_trialAge == TrialBlocks)
        {
            if (_left.Trial < _left.Careful * TrialPasses && _left.Careful > _left.Input * Failing)
            {
                _careful.Copy(_scout);
                output = Energy(_careful.Left);
                DoubtEverything();
            }

            _trial.Copy(_scout);
            (_trialAge, _left) = (0, default);
        }

        (_recentInput, _recentOutput) = ((_recentInput * Memory) + input, (_recentOutput * Memory) + output);
        if (_recentOutput > _recentInput * Harmful)
        {
            // Já faz um tempo que o desconto só atrapalha: o caminho não é mais aquele.
            _careful.Clear();
            microphone.CopyTo(_careful.Left);
            DoubtEverything();
            (output, _recentOutput) = (input, 0);
        }

        DoubtNewTones();
        MeasureLeak(microphone);

        // Daqui em diante a entrada pode não existir mais: a saída costuma ser o mesmo vetor.
        // Se neste bloco a previsão só atrapalhou, o microfone passa como veio.
        (output > input * 4 ? microphone : _careful.Left).CopyTo(voice);
        MusicShare = Math.Clamp(1 - (output / input), 0, 1);

        LearnCarefully();
        LearnQuickly();
        Constrain(_careful, Constrained);
        Constrain(_scout, ConstrainedOfScout);
    }

    /// <summary>Tira do microfone a música prevista por um dos caminhos. Devolve a energia do que sobrou.</summary>
    private double Subtract(Route route, ReadOnlySpan<float> microphone)
    {
        _spectrum.Clear();
        for (var p = 0; p < _parts; p++)
        {
            _spectrum.AddProduct(Music(p), route.Path[p]);
        }

        _fft.Inverse(_spectrum, _time);
        for (var i = 0; i < Block; i++)
        {
            route.Left[i] = microphone[i] - _time[Block + i];
        }

        return Energy(route.Left);
    }

    /// <summary>A música de há tantos blocos.</summary>
    private Spectrum Music(int ago) => _music[(_newest + ago) % _parts];

    private void Transform(ReadOnlySpan<float> block, Spectrum spectrum)
    {
        _time.AsSpan(0, Block).Clear();
        block.CopyTo(_time.AsSpan(Block));
        _fft.Forward(_time, spectrum);
    }

    private void MeasureLeft(Route route)
    {
        Transform(route.Left, route.Spectrum);
        for (var k = 0; k < Bins; k++)
        {
            route.Near[k] = (0.7 * route.Near[k]) + (0.3 * route.Spectrum.Power(k));
        }
    }

    private void LearnCarefully()
    {
        MeasureLeft(_careful);
        Array.Clear(_residue);
        for (var p = 0; p < _parts; p++)
        {
            AddDoubt(_doubt[p], Music(p), _residue);
        }

        var trust = _scale;
        for (var k = 0; k < Bins; k++)
        {
            trust[k] = 1 / (_residue[k] + (2 * _careful.Near[k]) + 1e-9);
            _residue[k] /= 2;
        }

        for (var p = 0; p < _parts; p++)
        {
            Correct(_careful.Path[p], _doubt[p], trust, Music(p), _careful.Spectrum);
        }
    }

    /// <summary>A música que pode sobrar por causa do que ainda não se sabe de uma parte do caminho.</summary>
    private static void AddDoubt(double[] doubt, Spectrum music, double[] residue)
    {
        ref var doubts = ref Spectrum.First(doubt);
        ref var real = ref Spectrum.First(music.Real);
        ref var imaginary = ref Spectrum.First(music.Imaginary);
        ref var total = ref Spectrum.First(residue);
        for (nuint k = 0; k < (nuint)residue.Length; k += (nuint)Vector<double>.Count)
        {
            var (a, b) = (Vector.LoadUnsafe(ref real, k), Vector.LoadUnsafe(ref imaginary, k));
            (Vector.LoadUnsafe(ref total, k) + (Vector.LoadUnsafe(ref doubts, k) * ((a * a) + (b * b)))).StoreUnsafe(ref total, k);
        }
    }

    /// <summary>Corrige uma parte do caminho com o que sobrou no microfone, tanto mais quanto maior a dúvida que se tem dela.</summary>
    private static void Correct(Spectrum path, double[] doubt, double[] trust, Spectrum music, Spectrum left)
    {
        const double Keep = Persistence * Persistence;
        ref var pathReal = ref Spectrum.First(path.Real);
        ref var pathImaginary = ref Spectrum.First(path.Imaginary);
        ref var doubts = ref Spectrum.First(doubt);
        ref var trusts = ref Spectrum.First(trust);
        ref var musicReal = ref Spectrum.First(music.Real);
        ref var musicImaginary = ref Spectrum.First(music.Imaginary);
        ref var leftReal = ref Spectrum.First(left.Real);
        ref var leftImaginary = ref Spectrum.First(left.Imaginary);
        for (nuint k = 0; k < (nuint)doubt.Length; k += (nuint)Vector<double>.Count)
        {
            var before = Vector.LoadUnsafe(ref doubts, k);
            var step = before * Vector.LoadUnsafe(ref trusts, k);
            var (a, b) = (Vector.LoadUnsafe(ref musicReal, k), Vector.LoadUnsafe(ref musicImaginary, k));
            var (c, d) = (Vector.LoadUnsafe(ref leftReal, k), Vector.LoadUnsafe(ref leftImaginary, k));
            var real = Vector.LoadUnsafe(ref pathReal, k) + (step * ((a * c) + (b * d)));
            var imaginary = Vector.LoadUnsafe(ref pathImaginary, k) + (step * ((a * d) - (b * c)));
            real.StoreUnsafe(ref pathReal, k);
            imaginary.StoreUnsafe(ref pathImaginary, k);
            var learned = Vector<double>.One - (0.5 * step * ((a * a) + (b * b)));
            ((Keep * learned * before) + ((1 - Keep) * ((real * real) + (imaginary * imaginary)))).StoreUnsafe(ref doubts, k);
        }
    }

    /// <summary>O mesmo passo, sempre com a dúvida de quem acabou de chegar.</summary>
    private void LearnQuickly()
    {
        MeasureLeft(_scout);
        var step = _scale;
        for (var k = 0; k < Bins; k++)
        {
            step[k] = 1 / (_loudness[k] + (2 * _parts / StrongestLeak * _scout.Near[k]) + 1e-9);
        }

        for (var p = 0; p < _parts; p++)
        {
            _scout.Path[p].AddMatch(step, Music(p), _scout.Spectrum);
        }
    }

    private void DoubtNewTones()
    {
        for (var k = 0; k < Bins; k++)
        {
            var now = Music(0).Power(k);
            if (now * (_parts - 1) > NewTone * (_loudness[k] - now))
            {
                for (var p = 0; p < _parts; p++)
                {
                    _doubt[p][k] = Math.Max(_doubt[p][k], NewToneDoubt * _careful.Path[p].Power(k));
                }
            }
        }
    }

    /// <summary>A dúvida nunca precisa passar do vazamento que se ouve quando ninguém canta.</summary>
    private void MeasureLeak(ReadOnlySpan<float> microphone)
    {
        // A medida é na entrada. O que sobra do desconto diria pouco: um acorde longo se aprende num
        // instante, e a nota seguinte chega por frequências de que ainda não se sabe nada.
        Transform(microphone, _spectrum);
        _newestHeard = (_newestHeard + 1) % HeardBlocks;
        Array.Clear(_scale);
        foreach (var doubt in _doubt)
        {
            ref var doubts = ref Spectrum.First(doubt);
            ref var total = ref Spectrum.First(_scale);
            for (nuint k = 0; k < (nuint)doubt.Length; k += (nuint)Vector<double>.Count)
            {
                (Vector.LoadUnsafe(ref total, k) + Vector.LoadUnsafe(ref doubts, k)).StoreUnsafe(ref total, k);
            }
        }

        for (var b = 0; b < _leak.Length; b++)
        {
            // Não se sabe com que atraso o som chega: vale o momento mais fraco da música em todo o alcance do filtro.
            var playing = double.PositiveInfinity;
            foreach (var bands in _playing)
            {
                playing = Math.Min(playing, bands[b]);
            }

            // Cada bloco do microfone tem metade do tamanho do quadro da música.
            _heard[_newestHeard][b] = 2 * Energy(_spectrum, b);
            var heard = 0.0;
            foreach (var bands in _heard)
            {
                heard = Math.Max(heard, bands[b]);
            }

            _leak[b] = Math.Min(Math.Min(_leak[b] * LeakRise, StrongestLeak), playing > 0 ? heard / playing : StrongestLeak);
            var most = _leak[b] * LeakMargin;
            for (var k = Bands[b]; k < Bands[b + 1]; k++)
            {
                _scale[k] = _scale[k] > most ? most / _scale[k] : 1;
            }
        }

        foreach (var doubt in _doubt)
        {
            ref var doubts = ref Spectrum.First(doubt);
            ref var scales = ref Spectrum.First(_scale);
            for (nuint k = 0; k < (nuint)doubt.Length; k += (nuint)Vector<double>.Count)
            {
                (Vector.LoadUnsafe(ref doubts, k) * Vector.LoadUnsafe(ref scales, k)).StoreUnsafe(ref doubts, k);
            }
        }
    }

    /// <summary>O filtro só pode ter metade do tamanho da transformada; o que passar disso é aparado, um pouco de cada vez.</summary>
    private void Constrain(Route route, int count)
    {
        for (var i = 0; i < Math.Min(count, _parts); i++)
        {
            var path = route.Path[route.NextToConstrain];
            _fft.Inverse(path, _time);
            _time.AsSpan(Block).Clear();
            _fft.Forward(_time, path);
            route.NextToConstrain = (route.NextToConstrain + 1) % _parts;
        }
    }

    private void DoubtEverything()
    {
        foreach (var doubt in _doubt)
        {
            Array.Fill(doubt, StrongestLeak / _parts);
        }

        Array.Fill(_leak, StrongestLeak);
    }

    private static T[] Rows<T>(int rows, Func<T> create) => [.. Enumerable.Range(0, rows).Select(_ => create())];

    private static double Energy(ReadOnlySpan<float> samples)
    {
        var sum = 0.0;
        foreach (var sample in samples)
        {
            sum += sample * (double)sample;
        }

        return sum;
    }

    private static double Energy(Spectrum spectrum, int band)
    {
        var sum = 0.0;
        for (var k = Bands[band]; k < Bands[band + 1]; k++)
        {
            sum += spectrum.Power(k);
        }

        return sum;
    }

    /// <summary>Um caminho entre as caixas e o microfone, e o que sobra do microfone quando se desconta a música por ele.</summary>
    private sealed class Route(int parts)
    {
        public Spectrum[] Path { get; } = Rows(parts, () => new Spectrum(Bins));

        /// <summary>O que sobrou no último bloco, no tempo e em frequência.</summary>
        public float[] Left { get; } = new float[Block];

        public Spectrum Spectrum { get; } = new(Bins);

        /// <summary>A força do que sobra em cada raia, na média dos últimos blocos.</summary>
        public double[] Near { get; } = new double[Bins];

        public int NextToConstrain { get; set; }

        public void Clear()
        {
            foreach (var part in Path)
            {
                part.Clear();
            }

            Array.Clear(Near);
        }

        public void Copy(Route other)
        {
            for (var p = 0; p < Path.Length; p++)
            {
                other.Path[p].CopyTo(Path[p]);
            }

            other.Left.CopyTo(Left, 0);
            other.Spectrum.CopyTo(Spectrum);
            other.Near.CopyTo(Near, 0);
        }

        public void Rescale(double ratio)
        {
            foreach (var part in Path)
            {
                part.Scale(ratio);
            }

            Spectrum.Scale(Near, ratio * ratio);
        }
    }
}
