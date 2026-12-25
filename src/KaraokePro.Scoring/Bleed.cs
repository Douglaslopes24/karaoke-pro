namespace KaraokePro.Scoring;

/// <summary>Num dueto, cada microfone também ouve de longe a voz do outro. Ela não pode valer pontos para quem está calado.</summary>
internal static class Bleed
{
    /// <summary>A voz de quem segura o microfone chega bem mais forte que a de quem está ao lado.</summary>
    private const double WeakerByDb = 14;

    private const double SameNote = 0.4;
    private const double SameTimeMs = 45;

    /// <summary>Em quais medidas deste microfone o que se ouvia era o outro.</summary>
    public static bool[] Find(ReadOnlySpan<VoiceSample> mine, ReadOnlySpan<VoiceSample> other)
    {
        var isOther = new bool[mine.Length];
        var next = 0;
        for (var i = 0; i < mine.Length; i++)
        {
            while (next < other.Length && other[next].SongMs < mine[i].SongMs - SameTimeMs)
            {
                next++;
            }

            for (var k = next; mine[i].HasNote && k < other.Length && other[k].SongMs <= mine[i].SongMs + SameTimeMs; k++)
            {
                if (other[k].HasNote && other[k].LevelDb - mine[i].LevelDb >= WeakerByDb && Math.Abs(other[k].Note - mine[i].Note) <= SameNote)
                {
                    isOther[i] = true;
                    break;
                }
            }
        }

        return isOther;
    }
}
