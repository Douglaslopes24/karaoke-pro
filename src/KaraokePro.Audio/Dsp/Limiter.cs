namespace KaraokePro.Audio.Dsp;

/// <summary>
/// Última proteção antes da placa: segura os picos sem distorcer. Olha dois milissegundos à frente
/// para baixar o volume antes do pico chegar.
/// </summary>
public sealed class Limiter
{
    /// <summary>Quanto o som sai depois de entrar aqui.</summary>
    public const double DelayMs = Look / Devices.AudioFormat.FramesPerMs;

    private const int Look = 96;

    private readonly float _ceiling;
    private readonly float _release;
    private readonly float[] _delay = new float[Look * 2];
    private readonly float[] _average = new float[Look];
    private readonly (long Frame, float Gain)[] _minimum = new (long, float)[Look + 1];
    private long _frame;
    private int _head;
    private int _count;
    private float _envelope = 1;
    private float _least = 1;
    private double _sum = Look;

    public Limiter(float ceiling = 0.97f, double releaseMs = 150)
    {
        _ceiling = ceiling;
        _release = (float)(1 - Math.Exp(-1000 / (releaseMs * Devices.AudioFormat.SampleRate)));
        Array.Fill(_average, 1);
    }

    /// <summary>O quanto o volume chegou a ser reduzido desde a última leitura: 1 é nada.</summary>
    public float TakeReduction()
    {
        var least = _least;
        _least = 1;
        return least;
    }

    public void Process(Span<float> stereo)
    {
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            var peak = Math.Max(Math.Abs(stereo[i]), Math.Abs(stereo[i + 1]));
            if (!float.IsFinite(peak))
            {
                // Um valor inválido nunca pode chegar às caixas.
                (stereo[i], stereo[i + 1], peak) = (0, 0, 0);
            }

            var needed = WindowMinimum(peak > _ceiling ? _ceiling / peak : 1);
            _envelope = Math.Min(needed, _envelope + ((1 - _envelope) * _release));

            var slot = (int)(_frame % Look);
            _sum += _envelope - _average[slot];
            _average[slot] = _envelope;
            var gain = (float)Math.Min(1, _sum / Look);

            var (left, right) = (_delay[slot * 2], _delay[(slot * 2) + 1]);
            (_delay[slot * 2], _delay[(slot * 2) + 1]) = (stereo[i], stereo[i + 1]);
            stereo[i] = Math.Clamp(left * gain, -1, 1);
            stereo[i + 1] = Math.Clamp(right * gain, -1, 1);
            _least = Math.Min(_least, gain);
            _frame++;
        }
    }

    /// <summary>O menor ganho pedido nos últimos quadros, em tempo constante.</summary>
    private float WindowMinimum(float gain)
    {
        while (_count > 0 && _minimum[(_head + _count - 1) % _minimum.Length].Gain >= gain)
        {
            _count--;
        }

        _minimum[(_head + _count) % _minimum.Length] = (_frame, gain);
        _count++;
        while (_minimum[_head].Frame <= _frame - Look)
        {
            _head = (_head + 1) % _minimum.Length;
            _count--;
        }

        return _minimum[_head].Gain;
    }
}
