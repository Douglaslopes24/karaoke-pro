namespace KaraokePro.Audio.Voice;

/// <summary>Conversão entre frequência e altura em semitons, na numeração MIDI: 69 é o Lá de 440 Hz.</summary>
public static class Notes
{
    private static readonly string[] Names = ["Dó", "Dó#", "Ré", "Ré#", "Mi", "Fá", "Fá#", "Sol", "Sol#", "Lá", "Lá#", "Si"];

    /// <summary>Zero para uma frequência nula: não há nota.</summary>
    public static double FromHertz(double hertz) => hertz > 0 ? 69 + (12 * Math.Log2(hertz / 440)) : 0;

    public static double ToHertz(double note) => 440 * Math.Pow(2, (note - 69) / 12);

    /// <summary>"Lá 4", com o Dó central na oitava 4.</summary>
    public static string Name(double note)
    {
        var nearest = (int)Math.Round(note);
        return $"{Names[nearest % 12]} {(nearest / 12) - 1}";
    }
}
