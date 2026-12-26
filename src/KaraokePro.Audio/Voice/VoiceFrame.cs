namespace KaraokePro.Audio.Voice;

[Flags]
public enum VoiceFlags : byte
{
    None = 0,

    /// <summary>Alguém está cantando ou falando neste microfone.</summary>
    Voice = 1,

    /// <summary>A entrada estourou, ou a microfonia soava junto: não se ouve só a voz.</summary>
    Clipped = 2,

    /// <summary>Antes deste quadro faltou áudio.</summary>
    AfterBreak = 4,

    /// <summary>O que o microfone ouve é a música das caixas.</summary>
    Music = 8,
}

/// <summary>O que se sabe da voz num instante. São só medidas: não há como reconstruir o som a partir delas.</summary>
/// <param name="TimeMs">O instante medido, no relógio do sistema, pelo microfone.</param>
/// <param name="LevelDb">Força da voz, em decibéis abaixo do máximo.</param>
/// <param name="Note">Altura em semitons (MIDI); zero se não há nota.</param>
/// <param name="Clarity">Certeza sobre a nota, de 0 a 1.</param>
public readonly record struct VoiceFrame(double TimeMs, float LevelDb, float Note, float Clarity, VoiceFlags Flags)
{
    /// <summary>Tempo entre um quadro e o seguinte.</summary>
    public const double StepMs = EchoCanceller.Block * 1000.0 / VoiceAnalyzer.SampleRate;

    public bool IsVoice => (Flags & VoiceFlags.Voice) != 0;

    public bool HasNote => Note > 0;
}
