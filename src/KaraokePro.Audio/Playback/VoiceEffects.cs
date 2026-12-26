using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Dsp;

namespace KaraokePro.Audio.Playback;

/// <summary>O lugar em que as vozes parecem estar. Níveis lineares; zero desliga.</summary>
/// <param name="EchoMs">Tempo entre uma repetição e a seguinte.</param>
/// <param name="EchoRepeats">Quanto sobra de uma repetição para a seguinte, de 0 a 1.</param>
/// <param name="ReverbSeconds">Quanto o som demora para sumir.</param>
public sealed record Ambience(float EchoLevel = 0, double EchoMs = 240, float EchoRepeats = 0.3f, float ReverbLevel = 0, double ReverbSeconds = 1.2);

/// <summary>Eco e reverb, um conjunto só para todas as vozes: num palco, todos cantam no mesmo lugar.</summary>
public sealed class VoiceEffects
{
    private const float Silence = 1e-5f;

    // Mais do que o eco mais demorado: depois disso, se nada soou, não há mais nada por vir.
    private const int QuietFrames = AudioFormat.SampleRate * 2;

    private readonly Echo _echo = new();
    private readonly Reverb _reverb = new();
    private readonly float[] _repeats;
    private readonly float[] _place;
    private int _quietFor = QuietFrames;

    /// <param name="largestBlock">Em quadros.</param>
    public VoiceEffects(int largestBlock)
    {
        _repeats = new float[largestBlock];
        _place = new float[largestBlock * 2];
    }

    public void Set(Ambience ambience)
    {
        _echo.Set(ambience.EchoMs, ambience.EchoLevel, ambience.EchoRepeats);
        _reverb.Set(ambience.ReverbSeconds, ambience.ReverbLevel);
    }

    /// <summary>Linha do áudio: soma à saída o ambiente das vozes. O que vem em <paramref name="voices"/> é alterado.</summary>
    public void Process(Span<float> voices, Span<float> stereo)
    {
        if (_quietFor >= QuietFrames && !voices.ContainsAnyExcept(0f))
        {
            return;
        }

        var repeats = _repeats.AsSpan(0, voices.Length);
        var place = _place.AsSpan(0, voices.Length * 2);
        repeats.Clear();
        place.Clear();
        _echo.Process(voices, repeats);
        for (var i = 0; i < voices.Length; i++)
        {
            // As repetições também soam no lugar, junto com a voz.
            voices[i] += repeats[i];
            place[i * 2] = place[(i * 2) + 1] = repeats[i];
        }

        _reverb.Process(voices, place);
        var peak = 0f;
        for (var i = 0; i < place.Length; i++)
        {
            peak = Math.Max(peak, Math.Abs(place[i]));
            stereo[i] += place[i];
        }

        _quietFor = peak > Silence || voices.ContainsAnyExcept(0f) ? 0 : Math.Min(QuietFrames, _quietFor + voices.Length);
    }
}
