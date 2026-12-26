using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Playback;

/// <summary>
/// Um estalo a cada segundo inteiro do relógio do servidor, na hora em que é ouvido. A televisão mostra a
/// marca nos mesmos segundos: quem vê e ouve os dois juntos sabe que imagem e som estão acertados.
/// </summary>
public sealed class SyncClicks : IMixerInput
{
    public const double EveryMs = 1000;

    private const int Length = AudioFormat.SampleRate / 25;
    private const double Hertz = 1400;

    private long _second = long.MaxValue;
    private int _since = Length;

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        for (var i = 0; i < stereo.Length / 2; i++)
        {
            // Cada bloco traz a própria hora, que oscila um nada: o mesmo segundo não estala duas vezes.
            var second = (long)Math.Floor((playsAtMs + (i / AudioFormat.FramesPerMs)) / EveryMs);
            if (second > _second)
            {
                _since = 0;
            }

            _second = _second == long.MaxValue ? second : Math.Max(second, _second);

            if (_since < Length)
            {
                var seconds = _since++ / (double)AudioFormat.SampleRate;
                var sample = (float)(0.4 * Math.Min(1, seconds * 4000) * Math.Exp(-seconds * 180) * Math.Sin(Math.Tau * Hertz * seconds));
                stereo[i * 2] += sample;
                stereo[(i * 2) + 1] += sample;
            }
        }
    }
}
