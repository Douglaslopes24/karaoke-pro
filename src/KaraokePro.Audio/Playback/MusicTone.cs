using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Playback;

/// <summary>
/// Graves, agudos e equalizador da música. Entra na saída logo depois dela e antes do que a análise
/// guarda: o que se desconta dos microfones é o som que as caixas tocam de verdade.
/// </summary>
public sealed class MusicTone : IMixerInput
{
    private const double BassHertz = 120;
    private const double TrebleHertz = 5000;

    private readonly ToneBand _bass = ToneBand.LowShelf(BassHertz, channels: 2);
    private readonly ToneBand _treble = ToneBand.HighShelf(TrebleHertz, channels: 2);
    private readonly GraphicEqualizer _equalizer = new();

    /// <param name="equalizerDb">Na ordem de <see cref="GraphicEqualizer.Hertz"/>.</param>
    public void Set(double bassDb, double trebleDb, IReadOnlyList<double> equalizerDb)
    {
        (_bass.GainDb, _treble.GainDb) = (bassDb, trebleDb);
        _equalizer.Set(equalizerDb);
    }

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        _bass.Process(stereo);
        _treble.Process(stereo);
        _equalizer.Process(stereo);
    }
}
