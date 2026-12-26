using KaraokePro.Audio.Capture;

namespace KaraokePro.Server.Microphones;

/// <summary>Acompanha as medidas de um microfone aberto e diz, em palavras, o que há para corrigir.</summary>
internal sealed class MicrophoneHealth
{
    public const string Mute = "Nenhum som chega. Confira o botão de mudo do microfone e se o Windows deixa os aplicativos usarem o microfone.";
    public const string Overloaded = "O PC não está acompanhando a análise da voz. Feche outros programas.";
    public const string TooClose = "Microfonia demais: a voz foi abaixada nas caixas. Afaste o microfone delas ou abaixe a voz.";
    public const string Howling = "Microfonia: este microfone está ouvindo a si mesmo nas caixas. Afaste-o delas ou abaixe a voz.";
    public const string Clipping = "A entrada está estourando. Abaixe o nível do microfone no Windows, na interface ou na mesa.";
    public const string Breaking = "O som deste microfone está falhando. Troque a porta USB ou aproxime o receptor.";

    private const double HighLoad = 0.8;
    private const double OverloadShownMs = 10_000;
    private const double HowlShownMs = 8000;
    private const double BreaksWindowMs = 30_000;
    private const int ManyBreaks = 3;

    // Um estouro isolado, de um "p" perto demais, não merece aviso; vários seguidos, sim.
    private const double ClippingFadesMs = 2000;
    private const double ManyClips = 4;
    private const double FewClips = 1;

    private readonly Queue<double> _breaksAt = new();
    private double _checkedAt = double.NaN;
    private double _overloadedAt = double.NegativeInfinity;
    private double _howledAt = double.NegativeInfinity;
    private long _howls;
    private double _clips;
    private bool _isClipping;
    private long _dropped;
    private long _breaks;

    /// <param name="howl">O que a proteção contra microfonia está fazendo.</param>
    /// <param name="load">Parte de um núcleo que a análise deste microfone usa.</param>
    /// <param name="dropped">Total de blocos que a análise já perdeu.</param>
    /// <param name="breaks">Total de vezes em que faltou som do dispositivo.</param>
    public string? Check(MicrophoneReading reading, HowlState howl, double load, long dropped, long breaks, double nowMs)
    {
        var isFirst = double.IsNaN(_checkedAt);
        _clips = (_clips * Math.Exp(-(isFirst ? 0 : nowMs - _checkedAt) / ClippingFadesMs)) + (reading.IsClipped ? 1 : 0);
        _isClipping = _clips > (_isClipping ? FewClips : ManyClips);
        if ((!isFirst && dropped > _dropped) || load > HighLoad)
        {
            _overloadedAt = nowMs;
        }

        if (!isFirst && howl.Times > _howls)
        {
            _howledAt = nowMs;
        }

        for (var i = isFirst ? breaks : _breaks; i < breaks; i++)
        {
            _breaksAt.Enqueue(nowMs);
        }

        while (_breaksAt.TryPeek(out var at) && nowMs - at > BreaksWindowMs)
        {
            _breaksAt.Dequeue();
        }

        (_checkedAt, _dropped, _breaks, _howls) = (nowMs, dropped, breaks, howl.Times);
        return reading.IsMute ? Mute
            : nowMs - _overloadedAt < OverloadShownMs ? Overloaded
            : howl.LoweredDb > 0 ? TooClose
            : nowMs - _howledAt < HowlShownMs ? Howling
            : _isClipping ? Clipping
            : _breaksAt.Count >= ManyBreaks ? Breaking
            : null;
    }
}
