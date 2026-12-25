using KaraokePro.Audio.Devices;

namespace KaraokePro.Audio.Playback;

/// <summary>Três notas curtas, da caixa esquerda para a direita, para saber se o som está saindo.</summary>
public sealed class TestChime : IMixerInput
{
    private const double NoteSeconds = 0.32;
    private const double TailSeconds = 0.9;

    private static readonly double[] Notes = [523.25, 659.26, 783.99];

    private long _frame;

    public static async Task PlayAsync(AudioOutput output)
    {
        var chime = new TestChime();
        output.Attach(chime);
        await Task.Delay(TimeSpan.FromSeconds((NoteSeconds * Notes.Length) + TailSeconds + 0.5));
        output.Detach(chime);
    }

    public void Mix(Span<float> stereo, double playsAtMs)
    {
        for (var i = 0; i < stereo.Length; i += 2)
        {
            var seconds = _frame++ / (double)AudioFormat.SampleRate;
            for (var n = 0; n < Notes.Length; n++)
            {
                var since = seconds - (n * NoteSeconds);
                if (since is < 0 or > TailSeconds)
                {
                    continue;
                }

                // Ataque curto e queda natural, sem estalos.
                var level = 0.22 * Math.Min(1, since * 200) * Math.Exp(-5 * since) * Math.Min(1, (TailSeconds - since) * 50);
                var sample = level * Math.Sin(2 * Math.PI * Notes[n] * since);
                var pan = n / (double)(Notes.Length - 1);
                stereo[i] += (float)(sample * Math.Cos(pan * Math.PI / 2));
                stereo[i + 1] += (float)(sample * Math.Sin(pan * Math.PI / 2));
            }
        }
    }
}
