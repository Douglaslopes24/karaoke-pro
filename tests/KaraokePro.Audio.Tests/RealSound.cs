namespace KaraokePro.Audio.Tests;

/// <summary>
/// Testes que tocam e ouvem pelo Windows. Precisam de uma saída ligada a uma entrada, com os nomes
/// em KARAOKE_SAIDA e KARAOKE_ENTRADA; no CI é um cabo virtual, em casa pode ser um fio.
/// </summary>
internal static class RealSound
{
    public const string Category = "SomDeVerdade";

    public static string? Output { get; } = Environment.GetEnvironmentVariable("KARAOKE_SAIDA");

    public static string? Input { get; } = Environment.GetEnvironmentVariable("KARAOKE_ENTRADA");

    public static string? Missing { get; } = OperatingSystem.IsWindows() && Output is not null && Input is not null
        ? null
        : "Precisa do Windows, com KARAOKE_SAIDA e KARAOKE_ENTRADA apontando para dispositivos ligados um ao outro.";
}

internal sealed class RealSoundTheoryAttribute : TheoryAttribute
{
    public RealSoundTheoryAttribute() => Skip = RealSound.Missing;
}

internal sealed class RealSoundFactAttribute : FactAttribute
{
    public RealSoundFactAttribute() => Skip = RealSound.Missing;
}
