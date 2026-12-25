using System.Numerics;
using KaraokePro.Core.People;

namespace KaraokePro.Core.Competitions;

/// <summary>O que já se sabe de um confronto.</summary>
/// <param name="Totals">A nota de cada um no duelo que decidiu.</param>
public sealed record Decision(long WinnerId, long? PerformanceId, IReadOnlyDictionary<long, double?> Totals);

/// <summary>A chave do mata-mata: quem enfrenta quem, a partir do sorteio e do que já foi decidido.</summary>
public static class Bracket
{
    /// <param name="drawn">
    /// Na ordem do sorteio, dois ou mais. Quando não há gente para todos os confrontos, os primeiros folgam na
    /// primeira fase, e as folgas caem em lados diferentes da chave.
    /// </param>
    /// <returns>As fases, da primeira à final.</returns>
    public static IReadOnlyList<IReadOnlyList<Match>> Build(IReadOnlyList<Participant> drawn, IReadOnlyDictionary<(int Round, int Slot), Decision> decided)
    {
        var size = (int)BitOperations.RoundUpToPowerOf2((uint)drawn.Count);
        var players = Order(size).Select(seat => drawn.ElementAtOrDefault(seat)).ToList();
        var rounds = new List<IReadOnlyList<Match>>();
        while (players.Count > 1)
        {
            var round = rounds.Count;
            var matches = players.Chunk(2).Select((pair, slot) => Play(pair[0], pair[1], round == 0, decided.GetValueOrDefault((round, slot)))).ToList();
            rounds.Add(matches);
            players = [.. matches.Select(m => m.Winner)];
        }

        return rounds;
    }

    private static Match Play(Participant? first, Participant? second, bool isFirstRound, Decision? decision)
    {
        if (isFirstRound && second is null)
        {
            return new Match(first, null, first!.Id, null, []);
        }

        // Uma decisão que sobrou de antes de um confronto anterior ser desfeito não vale mais.
        return decision is not null && first is not null && second is not null && (decision.WinnerId == first.Id || decision.WinnerId == second.Id)
            ? new Match(first, second, decision.WinnerId, decision.PerformanceId, decision.Totals.Count == 0 ? [] : [decision.Totals.GetValueOrDefault(first.Id), decision.Totals.GetValueOrDefault(second.Id)])
            : new Match(first, second, null, null, []);
    }

    /// <summary>A ordem de cima para baixo em que o primeiro e o segundo só se encontram na final: 0, 3, 1, 2 para quatro.</summary>
    private static List<int> Order(int size)
    {
        var order = new List<int> { 0 };
        while (order.Count < size)
        {
            var last = (order.Count * 2) - 1;
            order = [.. order.SelectMany(seat => new[] { seat, last - seat })];
        }

        return order;
    }
}
