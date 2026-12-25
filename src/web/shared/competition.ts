import { count, names, points } from './format';
import type { Lineup } from './lineup';
import type { Competition, CompetitionKind, Match, Participant, PerformanceResult, QueueItem, Standing } from './protocol';

export const KINDS: Record<CompetitionKind, string> = { league: 'Pontos corridos', knockout: 'Mata-mata' };

/** Os limites que o servidor aceita. */
export const MOST_PEOPLE = 32;
export const MOST_SONGS = 10;

/** Contado do fim: a última fase é a final. */
const ROUNDS = [
  { name: 'Final', to: 'à final' },
  { name: 'Semifinal', to: 'à semifinal' },
  { name: 'Quartas de final', to: 'às quartas de final' },
  { name: 'Oitavas de final', to: 'às oitavas de final' },
];

export function roundName(round: number, rounds: number): string {
  return ROUNDS[rounds - 1 - round]?.name ?? 'Primeira fase';
}

/** Quem ficou sem adversário segue sem cantar. */
export function isBye(match: Match): boolean {
  return match.winnerId !== null && (!match.first || !match.second);
}

/** O confronto aberto entre duas pessoas. */
export function openMatch(competition: Competition, people: readonly number[]): Match | undefined {
  return people.length === 2 ? competition.rounds.flat().find((m) => m.isOpen && people.every((id) => id === m.first?.id || id === m.second?.id)) : undefined;
}

/** Os pedidos da fila que valem para a competição e têm alguém deste grupo. */
export function waitingFor(competition: Competition, people: readonly number[], queue: readonly QueueItem[]): QueueItem[] {
  return queue.filter((item) => item.competition?.id === competition.id && item.singers.some((s) => people.includes(s.participant.id)));
}

/** Quantas músicas alguém ainda pode pôr na fila, fora as que já estão nela. */
export function songsLeft(competition: Competition, { participant, scores }: Standing, queue: readonly QueueItem[]): number {
  return Math.max(0, competition.songsEach - scores.length - waitingFor(competition, [participant.id], queue).length);
}

/** Se esta formação pode contar para a competição, pelas mesmas regras do servidor. */
export function countsFor(competition: Competition, { people, mode }: Lineup, queue: readonly QueueItem[]): boolean {
  if (competition.endedAt !== null) {
    return false;
  }

  return competition.kind === 'knockout'
    ? mode === 'duel' && !!openMatch(competition, people) && waitingFor(competition, people, queue).length === 0
    : mode !== 'group' && competition.standings.some((s) => people.includes(s.participant.id) && songsLeft(competition, s, queue) > 0);
}

/** "Pontos corridos · 2 músicas cada um · 5 pessoas" */
export function rulesText({ kind, songsEach, rounds, standings }: Competition): string {
  const people = kind === 'league' ? standings.length : (rounds[0] ?? []).flatMap((m) => [m.first, m.second]).filter(Boolean).length;
  return [KINDS[kind], kind === 'league' && `${count(songsEach, 'música', 'músicas')} cada um`, count(people, 'pessoa', 'pessoas')].filter(Boolean).join(' · ');
}

/** Como a competição vai, ou como acabou. */
export function progressText(competition: Competition): string {
  const { champions, standings, rounds, songsEach } = competition;
  if (competition.endedAt !== null) {
    return champions.length === 0 ? 'Encerrada sem vencedor' : champions.length === 1 ? `${champions[0]!.name} venceu` : `Empate entre ${names(champions.map((c) => c.name))}`;
  }

  if (competition.kind === 'knockout') {
    const round = rounds.findIndex((matches) => matches.some((m) => m.winnerId === null));
    const matches = (rounds[round] ?? []).filter((m) => !isBye(m));
    const done = matches.filter((m) => m.winnerId !== null).length;
    return matches.length > 1 ? `${roundName(round, rounds.length)}: ${done} de ${matches.length} duelos decididos` : roundName(round, rounds.length);
  }

  const leaders = standings.filter((s) => s.position === 1 && s.points > 0);
  const missing = standings.reduce((sum, s) => sum + songsEach - s.scores.length, 0);
  const ahead = leaders.length > 0 && `${names(leaders.map((s) => s.participant.name))} na frente, com ${points(leaders[0]!.points)}`;
  return [ahead, `${missing === 1 ? 'falta' : 'faltam'} ${count(missing, 'música', 'músicas')}`].filter(Boolean).join(' · ');
}

/** "Copa da Casa · semifinal": para o que vale quem está no palco. */
export function occasionText({ competition, singers }: Occasion, competitions: readonly Competition[]): string | null {
  if (!competition) {
    return null;
  }

  // No mata-mata, duas pessoas só se encontram uma vez.
  const people = singers.map((s) => s.participant.id);
  const rounds = competitions.find((c) => c.id === competition.id)?.rounds ?? [];
  const round = rounds.findIndex((matches) => matches.some((m) => m.first && m.second && people.includes(m.first.id) && people.includes(m.second.id)));
  return round < 0 ? competition.name : `${competition.name} · ${roundName(round, rounds.length).toLocaleLowerCase('pt-BR')}`;
}

type Occasion = Pick<QueueItem | PerformanceResult, 'competition'> & { singers: readonly { participant: Participant }[] };

/** No mata-mata, empate ou nota com ressalva não eliminam ninguém. */
export function mustRepeat(competition: Competition, performanceId: number): boolean {
  return competition.kind === 'knockout' && competition.endedAt === null && !competition.rounds.flat().some((m) => m.performanceId === performanceId);
}

/** O que uma apresentação mudou na competição, para quem acabou de cantar; nulo se não mudou nada. */
export function outcomeText(competition: Competition, performanceId: number, person: number): string | null {
  if (competition.kind === 'league') {
    const standing = competition.standings.find((s) => s.participant.id === person);
    if (!standing?.scores.some((s) => s.performanceId === performanceId)) {
      return null;
    }

    const isShared = competition.standings.some((s) => s !== standing && s.position === standing.position);
    return `${isShared ? 'Empate em ' : ''}${standing.position}º lugar, com ${points(standing.points)} pontos`;
  }

  const { rounds } = competition;
  const round = rounds.findIndex((matches) => matches.some((m) => m.performanceId === performanceId));
  const match = rounds[round]?.find((m) => m.performanceId === performanceId);
  if (!match) {
    return null;
  }

  const next = ROUNDS[rounds.length - 2 - round]?.to ?? 'à próxima fase';
  const isFinal = round === rounds.length - 1;
  return match.winnerId === person ? (isFinal ? 'Venceu a competição' : `Vai ${next}`) : isFinal ? 'Fica com o vice' : 'Fica por aqui';
}
