using System.Numerics;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Voice;

/// <summary>
/// Desconta do microfone a música que chega pelas caixas. Sabe exatamente o que está tocando e
/// aprende o caminho até o microfone: volume, atraso, reflexos da sala.
///
/// É um filtro adaptativo em frequência, dividido em partes, com passo de Kalman: além do caminho,
/// guarda quanta certeza tem dele em cada frequência. Quando alguém canta por cima, aprende devagar
/// em vez de desaprender, e o que ainda não sabe descontar informa em <see cref="Residue"/>.
/// </summary>
public sealed class EchoCanceller
{
    /// <summary>Amostras por bloco.</summary>
    public const int Block = 256;

    /// <summary>Raias de <see cref="Residue"/>.</summary>
    public const int Bins = Block + 1;

    // Quanto o caminho pode mudar de um bloco para o outro: o microfone anda na mão de quem canta.
    private const double Persistence = 0.9985;
    private const double InitialDoubt = 0.25;

    // Um desconto que piora o som é tolerado por uns 200 ms.
    private const double Memory = 0.95;
    private const int ConstrainedPerBlock = 6;

    private readonly int _parts;
    private readonly Fft _fft = new(Block * 2);
    private readonly Complex[][] _music;
    private readonly Complex[][] _path;
    private readonly double[][] _doubt;
    private readonly Complex[] _spectrum = new Complex[Bins];
    private readonly double[] _near = new double[Bins];
    private readonly double[] _trust = new double[Bins];
    private readonly double[] _residue = new double[Bins];
    private readonly float[] _musicFrame = new float[Block * 2];
    private readonly float[] _time = new float[Block * 2];
    private readonly float[] _error = new float[Block];
    private int _newest;
    private int _constrained;
    private int _silentBlocks;
    private double _recentBefore;
    private double _recentAfter;

    /// <param name="parts">Alcance: cada parte cobre 10,7 ms do caminho entre a caixa e o microfone.</param>
    public EchoCanceller(int parts = 24)
    {
        _parts = parts;
        _music = Rows<Complex>();
        _path = Rows<Complex>();
        _doubt = Rows<double>();
        Reset();
    }

    /// <summary>Energia da música que ainda pode restar em cada raia da saída, pela própria estimativa de erro.</summary>
    public ReadOnlySpan<double> Residue => _residue;

    /// <summary>Quanto da entrada do último bloco era música, de 0 a 1.</summary>
    public double MusicShare { get; private set; }

    public void Reset()
    {
        Forget();
        foreach (var music in _music)
        {
            Array.Clear(music);
        }

        Array.Clear(_near);
        Array.Clear(_residue);
        Array.Clear(_musicFrame);
        _silentBlocks = _parts;
        MusicShare = 0;
    }

    /// <summary>O microfone passou a chegar mais forte ou mais fraco: o caminho é o mesmo, em outra medida.</summary>
    public void Rescale(double ratio)
    {
        var power = ratio * ratio;
        for (var p = 0; p < _parts; p++)
        {
            for (var k = 0; k < Bins; k++)
            {
                _path[p][k] *= ratio;
                _doubt[p][k] *= power;
            }
        }

        for (var k = 0; k < Bins; k++)
        {
            _near[k] *= power;
        }

        (_recentBefore, _recentAfter) = (_recentBefore * power, _recentAfter * power);
    }

    /// <param name="microphone">Um bloco do microfone.</param>
    /// <param name="music">O que saía das caixas naquele mesmo intervalo.</param>
    /// <param name="voice">O microfone sem a música. Pode ser o mesmo vetor da entrada.</param>
    public void Process(ReadOnlySpan<float> microphone, ReadOnlySpan<float> music, Span<float> voice)
    {
        _silentBlocks = music.IndexOfAnyExcept(0f) >= 0 ? 0 : _silentBlocks + 1;
        if (_silentBlocks >= _parts)
        {
            // Nada tocando, nem reflexo do que tocou: a voz passa intacta.
            microphone.CopyTo(voice);
            Array.Clear(_residue);
            MusicShare = 0;
            return;
        }

        _musicFrame.AsSpan(Block).CopyTo(_musicFrame);
        music.CopyTo(_musicFrame.AsSpan(Block));
        _newest = (_newest + _parts - 1) % _parts;
        _fft.Forward(_musicFrame, _music[_newest]);

        Subtract(microphone, voice);
        Learn(_error);
    }

    private void Subtract(ReadOnlySpan<float> microphone, Span<float> voice)
    {
        Array.Clear(_spectrum);
        for (var p = 0; p < _parts; p++)
        {
            var (music, path) = (_music[(_newest + p) % _parts], _path[p]);
            for (var k = 0; k < Bins; k++)
            {
                _spectrum[k] += music[k] * path[k];
            }
        }

        _fft.Inverse(_spectrum, _time);
        double before = 1e-12, after = 1e-12;
        for (var i = 0; i < Block; i++)
        {
            _error[i] = microphone[i] - _time[Block + i];
            before += microphone[i] * (double)microphone[i];
            after += _error[i] * (double)_error[i];
        }

        // Se neste bloco a previsão só atrapalhou, o microfone passa como veio.
        (after > before * 4 ? microphone : _error).CopyTo(voice);

        (_recentBefore, _recentAfter) = ((_recentBefore * Memory) + before, (_recentAfter * Memory) + after);
        if (_recentAfter > _recentBefore * 1.3)
        {
            // Já faz um tempo que atrapalha: trocaram a caixa ou o microfone de lugar. Aprende de novo.
            Forget();
        }

        MusicShare = Math.Clamp(1 - (after / before), 0, 1);
    }

    private void Learn(ReadOnlySpan<float> error)
    {
        _time.AsSpan(0, Block).Clear();
        error.CopyTo(_time.AsSpan(Block));
        _fft.Forward(_time, _spectrum);

        Array.Clear(_residue);
        for (var p = 0; p < _parts; p++)
        {
            var (music, doubt) = (_music[(_newest + p) % _parts], _doubt[p]);
            for (var k = 0; k < Bins; k++)
            {
                _residue[k] += doubt[k] * Power(music[k]);
            }
        }

        for (var k = 0; k < Bins; k++)
        {
            _near[k] = (0.7 * _near[k]) + (0.3 * Power(_spectrum[k]));
            _trust[k] = 1 / (_residue[k] + (2 * _near[k]) + 1e-9);
            _residue[k] /= 2;
        }

        const double Keep = Persistence * Persistence;
        for (var p = 0; p < _parts; p++)
        {
            var (music, path, doubt) = (_music[(_newest + p) % _parts], _path[p], _doubt[p]);
            for (var k = 0; k < Bins; k++)
            {
                var step = doubt[k] * _trust[k];
                path[k] += step * Complex.Conjugate(music[k]) * _spectrum[k];
                doubt[k] = (Keep * (1 - (0.5 * step * Power(music[k]))) * doubt[k]) + ((1 - Keep) * Power(path[k]));
            }
        }

        // O filtro só pode ter metade do tamanho da transformada; o que passar disso é aparado, um pouco de cada vez.
        for (var i = 0; i < Math.Min(ConstrainedPerBlock, _parts); i++)
        {
            var path = _path[_constrained];
            _fft.Inverse(path, _time);
            _time.AsSpan(Block).Clear();
            _fft.Forward(_time, path);
            _constrained = (_constrained + 1) % _parts;
        }
    }

    private void Forget()
    {
        for (var p = 0; p < _parts; p++)
        {
            Array.Clear(_path[p]);
            Array.Fill(_doubt[p], InitialDoubt);
        }

        (_recentBefore, _recentAfter) = (0, 0);
    }

    private T[][] Rows<T>() => [.. Enumerable.Range(0, _parts).Select(_ => new T[Bins])];

    private static double Power(Complex value) => (value.Real * value.Real) + (value.Imaginary * value.Imaginary);
}
