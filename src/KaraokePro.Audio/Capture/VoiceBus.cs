using KaraokePro.Audio.Devices;
using KaraokePro.Audio.Playback;

namespace KaraokePro.Audio.Capture;

/// <summary>Junta as vozes que saem nas caixas e as põe todas no mesmo lugar, com um só eco e um só reverb.</summary>
public sealed class VoiceBus : IMixerInput
{
    // Mais do que qualquer placa pede de uma vez.
    private const int LargestBlock = AudioFormat.SampleRate / 2;

    private readonly VoiceEffects _effects = new(LargestBlock);
    private readonly float[] _voices = new float[LargestBlock];
    private readonly float[] _sent = new float[LargestBlock];
    private readonly Lock _lock = new();
    private volatile VoiceMonitor[] _monitors = [];
    private bool _cutsHowl = true;

    /// <param name="cutsHowl">Reconhece e corta a microfonia em cada voz.</param>
    public void Set(Ambience ambience, bool cutsHowl = true)
    {
        _effects.Set(ambience);
        lock (_lock)
        {
            _cutsHowl = cutsHowl;
            foreach (var monitor in _monitors)
            {
                monitor.Howl.IsOn = cutsHowl;
            }
        }
    }

    public void Add(VoiceMonitor monitor)
    {
        lock (_lock)
        {
            monitor.Howl.IsOn = _cutsHowl;
            _monitors = [.. _monitors, monitor];
        }
    }

    public void Remove(VoiceMonitor monitor)
    {
        lock (_lock)
        {
            _monitors = [.. _monitors.Where(m => m != monitor)];
        }
    }

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        var voices = _voices.AsSpan(0, Math.Min(LargestBlock, stereo.Length / 2));
        var sent = _sent.AsSpan(0, voices.Length);
        voices.Clear();
        sent.Clear();
        foreach (var monitor in _monitors)
        {
            monitor.Mix(voices, sent);
        }

        for (var i = 0; i < voices.Length; i++)
        {
            stereo[i * 2] += voices[i];
            stereo[(i * 2) + 1] += voices[i];
        }

        _effects.Process(sent, stereo);
    }
}
