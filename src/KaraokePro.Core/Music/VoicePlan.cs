using KaraokePro.Core.Queue;

namespace KaraokePro.Core.Music;

/// <summary>De quem é cada linha da letra numa apresentação: a mesma regra pinta a televisão e distribui a pontuação.</summary>
public static class VoicePlan
{
    /// <summary>Linhas que cada pessoa canta antes de passar a vez.</summary>
    private const int LinesPerTurn = 2;

    /// <summary>Uma pausa deste tamanho encerra a estrofe, e a vez passa junto.</summary>
    private const double StanzaGapMs = 2500;

    /// <summary>Sobreposição menor que isto é só uma voz entrando em cima da respiração da outra.</summary>
    private const double SimultaneousMs = 400;

    public static Lyrics Assign(Lyrics lyrics, SingingMode mode, DuetKind? duet)
    {
        var isWritten = lyrics.Lines.Any(l => l.Voice == LyricVoice.First) && lyrics.Lines.Any(l => l.Voice == LyricVoice.Second);
        if (mode == SingingMode.Duet)
        {
            return duet switch
            {
                DuetKind.Parts => lyrics,
                DuetKind.Alternating => isWritten ? lyrics : TakeTurns(lyrics),
                // Partes diferentes cantadas ao mesmo tempo não cabem numa linha só.
                _ => HasSimultaneousVoices(lyrics) ? lyrics : Paint(lyrics, LyricVoice.Both),
            };
        }

        return HasSimultaneousVoices(lyrics) ? lyrics : Paint(lyrics, LyricVoice.Any);
    }

    /// <summary>As duas vozes cantam coisas diferentes ao mesmo tempo em algum ponto.</summary>
    public static bool HasSimultaneousVoices(Lyrics lyrics)
    {
        var second = lyrics.Lines.Where(l => l.Voice == LyricVoice.Second).ToList();
        return lyrics.Lines.Where(l => l.Voice == LyricVoice.First)
            .Any(a => second.Any(b => Math.Min(a.EndMs, b.EndMs) - Math.Max(a.StartMs, b.StartMs) > SimultaneousMs));
    }

    private static Lyrics TakeTurns(Lyrics lyrics)
    {
        var lines = new List<LyricLine>();
        var voice = LyricVoice.First;
        var sung = 0;
        foreach (var line in lyrics.Lines)
        {
            if (lines.Count > 0 && (sung == LinesPerTurn || line.StartMs - lines[^1].EndMs >= StanzaGapMs))
            {
                voice = voice == LyricVoice.First ? LyricVoice.Second : LyricVoice.First;
                sung = 0;
            }

            lines.Add(line with { Voice = voice });
            sung++;
        }

        return lyrics with { Lines = lines };
    }

    private static Lyrics Paint(Lyrics lyrics, LyricVoice voice) => lyrics with { Lines = [.. lyrics.Lines.Select(l => l with { Voice = voice })] };
}
