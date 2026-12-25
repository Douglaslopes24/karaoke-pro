using KaraokePro.Core.Queue;

namespace KaraokePro.Core.Microphones;

/// <summary>Decide com qual microfone cada um canta.</summary>
public static class MicrophonePlan
{
    /// <summary>
    /// Vale primeiro o que foi pedido, depois o microfone da própria pessoa, depois a ordem. Quem sobra
    /// divide um microfone com os outros: nunca se finge que são vozes separadas.
    /// </summary>
    /// <param name="ready">Os microfones que podem ser usados agora, na ordem em que foram cadastrados.</param>
    /// <returns>Um por cantor, na mesma ordem; nulo se não há microfone nenhum. Sem ninguém escalado, um só: o de quem quiser cantar.</returns>
    public static IReadOnlyList<string?> Assign(SingingMode mode, IReadOnlyList<Singer> singers, IReadOnlyList<MicrophoneProfile> ready)
    {
        if (singers.Count == 0)
        {
            return [(ready.FirstOrDefault(m => m.ParticipantId is null) ?? ready.FirstOrDefault())?.Id];
        }

        var chosen = new string?[singers.Count];
        if (ready.Count == 0)
        {
            return chosen;
        }

        if (mode == SingingMode.Group)
        {
            // O grupo inteiro canta num microfone só.
            var asked = singers.Select(s => ready.FirstOrDefault(m => m.Id == s.MicrophoneId)).FirstOrDefault(m => m is not null);
            Array.Fill(chosen, (asked ?? ready[0]).Id);
            return chosen;
        }

        var free = ready.ToList();
        Give((singer, m) => m.Id == singer.MicrophoneId);
        Give((singer, m) => m.ParticipantId == singer.Participant.Id);
        Give((_, m) => m.ParticipantId is null);
        Give((_, _) => true);
        for (var i = 0; i < chosen.Length; i++)
        {
            // Pedir o microfone que outra pessoa já usa é dividir de propósito.
            chosen[i] ??= ready.FirstOrDefault(m => m.Id == singers[i].MicrophoneId)?.Id ?? chosen.FirstOrDefault(c => c is not null);
        }

        return chosen;

        void Give(Func<Singer, MicrophoneProfile, bool> suits)
        {
            for (var i = 0; i < chosen.Length; i++)
            {
                if (chosen[i] is null && !Shares(i) && free.FirstOrDefault(m => suits(singers[i], m)) is { } microphone)
                {
                    chosen[i] = microphone.Id;
                    free.Remove(microphone);
                }
            }
        }

        // Quem pediu um microfone que já é de outro cantor não toma um terceiro.
        bool Shares(int i) => singers[i].MicrophoneId is { } asked && chosen.Contains(asked);
    }

    /// <summary>No duelo um de cada vez só quem está na vez tem microfone: o mesmo que teria cantando sozinho.</summary>
    /// <param name="turn">A posição de quem canta agora.</param>
    public static IReadOnlyList<string?> AssignTurn(int turn, IReadOnlyList<Singer> singers, IReadOnlyList<MicrophoneProfile> ready)
        => [.. singers.Select((singer, i) => i == turn ? Assign(SingingMode.Solo, [singer], ready)[0] : null)];
}
