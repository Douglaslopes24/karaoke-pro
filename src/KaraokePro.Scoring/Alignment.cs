using KaraokePro.Core.Music;

namespace KaraokePro.Scoring;

/// <summary>
/// Procura um atraso constante entre a voz e a melodia: o que sobrou da medição do microfone, ou o acerto
/// de tempo do arquivo. Só um deslocamento igual para a música inteira; quem canta fora do tempo continua fora.
/// </summary>
internal static class Alignment
{
    private const double GridMs = 10;

    /// <summary>Com pouca voz, qualquer coincidência pareceria um atraso.</summary>
    private const int LeastSamples = 400;

    /// <summary>Abaixo disto a voz não seguia a melodia, e não há o que alinhar.</summary>
    private const double LeastAgreement = 0.4;

    /// <summary>A voz ainda soa um instante depois de solta. Sem contar com isto, toda voz pareceria atrasada.</summary>
    private const double TailMs = 40;

    /// <summary>Cada 100 ms de deslocamento precisam render três pontos percentuais a mais de acordo.</summary>
    private const double CostPerMs = 0.0003;

    public static double Find(Lane lane, ReadOnlySpan<VoiceSample> samples, bool[]? isOther, double tuningCents, bool isDelayMeasured)
    {
        var (earliest, latest) = isDelayMeasured ? (-12, 12) : (-15, 45);
        var targets = Targets(lane);
        var voice = new List<(int Slot, float Pitch)>(samples.Length / 2);
        for (var i = 0; i < samples.Length; i += 2)
        {
            if (samples[i].HasNote && isOther?[i] != true)
            {
                voice.Add(((int)Math.Round(samples[i].SongMs / GridMs), (float)(samples[i].Note - (tuningCents / 100))));
            }
        }

        if (voice.Count < LeastSamples)
        {
            return 0;
        }

        var (best, bestValue) = (0, double.NegativeInfinity);
        for (var shift = earliest; shift <= latest; shift++)
        {
            var agreement = Agreement(voice, targets, shift);
            var value = agreement - (Math.Abs(shift) * GridMs * CostPerMs);
            if (agreement >= LeastAgreement && value > bestValue)
            {
                (best, bestValue) = (shift, value);
            }
        }

        return best * GridMs;
    }

    private static double Agreement(List<(int Slot, float Pitch)> voice, Target[] targets, int shift)
    {
        var sum = 0.0;
        foreach (var (slot, pitch) in voice)
        {
            var at = slot - shift;
            if (at >= 0 && at < targets.Length)
            {
                sum += targets[at].Agreement(pitch);
            }
        }

        return sum / voice.Count;
    }

    private static Target[] Targets(Lane lane)
    {
        var targets = new Target[(int)(lane.EndMs / GridMs) + 1];
        foreach (var passage in lane.Passages)
        {
            Fill(targets, passage.Notes, isAlternative: false);
            Fill(targets, passage.Alternative ?? [], isAlternative: true);
        }

        return targets;
    }

    private static void Fill(Target[] targets, IReadOnlyList<MelodyNote> notes, bool isAlternative)
    {
        // Em ordem: a nota seguinte cobre o rabo da anterior.
        foreach (var note in notes.Where(n => n.Kind != NoteKind.Freestyle))
        {
            var pitch = note.Kind == NoteKind.Rap ? Target.Spoken : (short)note.Midi;
            for (var i = Math.Max(0, (int)Math.Round(note.StartMs / GridMs)); i < Math.Min(targets.Length, (note.EndMs + TailMs) / GridMs); i++)
            {
                targets[i] = isAlternative ? targets[i] with { Second = pitch } : targets[i] with { First = pitch };
            }
        }
    }

    /// <summary>O que se espera num instante; zero é silêncio.</summary>
    private readonly record struct Target(short First, short Second)
    {
        public const short Spoken = -1;

        public double Agreement(double pitch) => Math.Max(Agreement(pitch, First), Agreement(pitch, Second));

        private static double Agreement(double pitch, short target) => target switch
        {
            0 => 0,
            Spoken => 0.5,
            // Estar cantando na hora de cantar já é um sinal, mesmo fora do tom.
            _ => 0.2 + (0.8 * Math.Clamp(1.5 - Math.Abs(HeardVoice.Fold(pitch - target)), 0, 1)),
        };
    }
}
