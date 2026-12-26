namespace KaraokePro.Core.Settings;

/// <summary>O tom da música e o lugar em que as vozes parecem estar. É só para quem ouve: a análise da voz não passa por aqui.</summary>
public sealed record MixSettings : ISettingsSection<MixSettings>
{
    public const int MostDb = 12;
    public const int EqualizerBands = 7;
    public const int ShortestEchoMs = 80;
    public const int LongestEchoMs = 600;
    public const double SmallestPlaceSeconds = 0.4;
    public const double LargestPlaceSeconds = 5;

    public static string SectionName => "mix";

    public static bool AppliesAtOnce => true;

    /// <summary>Graves da música, em decibéis.</summary>
    public int Bass { get; init; }

    /// <summary>Agudos da música, em decibéis.</summary>
    public int Treble { get; init; }

    /// <summary>Equalizador da música: sete faixas, da mais grave à mais aguda, em decibéis.</summary>
    public IReadOnlyList<int> Equalizer { get; init; } = new int[EqualizerBands];

    /// <summary>Força do eco nas vozes, de 0 a 100, em passos que o ouvido percebe como iguais.</summary>
    public int Echo { get; init; } = 35;

    /// <summary>Tempo entre uma repetição e a seguinte.</summary>
    public int EchoMs { get; init; } = 260;

    /// <summary>Quanto sobra de uma repetição para a seguinte, em porcentagem.</summary>
    public int EchoRepeats { get; init; } = 30;

    /// <summary>Força do reverb nas vozes, de 0 a 100, em passos que o ouvido percebe como iguais.</summary>
    public int Reverb { get; init; } = 45;

    /// <summary>Tamanho do lugar: quanto o som demora para sumir.</summary>
    public double ReverbSeconds { get; init; } = 1.8;

    /// <summary>Reconhece e corta a microfonia.</summary>
    public bool CutsHowl { get; init; } = true;

    public MixSettings Normalize() => this with
    {
        Bass = Math.Clamp(Bass, -MostDb, MostDb),
        Treble = Math.Clamp(Treble, -MostDb, MostDb),
        Equalizer = [.. (Equalizer ?? []).Concat(new int[EqualizerBands]).Take(EqualizerBands).Select(db => Math.Clamp(db, -MostDb, MostDb))],
        Echo = Math.Clamp(Echo, 0, 100),
        EchoMs = Math.Clamp(EchoMs, ShortestEchoMs, LongestEchoMs),
        EchoRepeats = Math.Clamp(EchoRepeats, 0, 80),
        Reverb = Math.Clamp(Reverb, 0, 100),
        ReverbSeconds = double.IsFinite(ReverbSeconds) ? Math.Round(Math.Clamp(ReverbSeconds, SmallestPlaceSeconds, LargestPlaceSeconds), 1) : new MixSettings().ReverbSeconds,
    };

    // As faixas são comparadas pelo conteúdo: salvar o mesmo não avisa ninguém.
    public bool Equals(MixSettings? other) => other is not null
        && (Bass, Treble, Echo, EchoMs, EchoRepeats) == (other.Bass, other.Treble, other.Echo, other.EchoMs, other.EchoRepeats)
        && (Reverb, ReverbSeconds, CutsHowl) == (other.Reverb, other.ReverbSeconds, other.CutsHowl)
        && Equalizer.SequenceEqual(other.Equalizer);

    public override int GetHashCode() => HashCode.Combine(Bass, Treble, Echo, Reverb);
}
