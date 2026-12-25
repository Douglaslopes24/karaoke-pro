import { describe, expect, it } from 'vitest';
import { countsFor, mustRepeat, occasionText, openMatch, outcomeText, progressText, roundName, rulesText, songsLeft } from '@/competition';
import type { Lineup } from '@/lineup';
import type { Competition, Match, Participant, QueueItem } from '@/protocol';

const person = (id: number, name: string): Participant => ({ id, name, color: 0, avatar: null, createdBy: '' });
const [bia, rui, ana, leo] = [person(1, 'Bia'), person(2, 'Rui'), person(3, 'Ana'), person(4, 'Leo')];

const solo = (id: number): Lineup => ({ people: [id], mode: 'solo', duet: null });
const duel = (...people: number[]): Lineup => ({ people, mode: 'duel', duet: null });

const base = { id: 7, name: 'Copa', createdAt: '', endedAt: null, champions: [] };

function league(songsEach: number, ...scores: (readonly [Participant, ...number[]])[]): Competition {
  const standings = scores
    .map(([participant, ...totals]) => ({ participant, points: totals.reduce((a, b) => a + b, 0), scores: totals.map((total, i) => ({ performanceId: participant.id * 10 + i, title: '', total })) }))
    .sort((a, b) => b.points - a.points);
  return { ...base, kind: 'league', songsEach, rounds: [], standings: standings.map((s) => ({ ...s, position: standings.findIndex((o) => o.points === s.points) + 1 })) };
}

function match(first: Participant | null, second: Participant | null, winner: Participant | null = null, performanceId: number | null = null): Match {
  return { first, second, winnerId: winner?.id ?? null, performanceId, totals: [], isOpen: !!first && !!second && !winner };
}

const knockout = (...rounds: Match[][]): Competition => ({ ...base, kind: 'knockout', songsEach: 1, standings: [], rounds });

const queued = (...singers: Participant[]) => ({ competition: { id: 7, name: 'Copa' }, singers: singers.map((participant) => ({ participant, microphoneId: null })) }) as QueueItem;

describe('para o que uma formação vale', () => {
  it('nos pontos corridos, vale enquanto alguém dela ainda tem música para cantar', () => {
    const copa = league(2, [bia, 80, 90], [rui, 70]);
    expect(countsFor(copa, solo(1), [])).toBe(false);
    expect(countsFor(copa, solo(2), [])).toBe(true);
    expect(countsFor(copa, solo(3), [])).toBe(false);
    expect(countsFor(copa, duel(1, 2), [])).toBe(true);
    expect(countsFor(copa, { people: [2, 3, 4], mode: 'group', duet: null }, [])).toBe(false);
    expect(countsFor({ ...copa, endedAt: '2026-12-25' }, solo(2), [])).toBe(false);
  });

  it('o que já está na fila ocupa o lugar da música que falta', () => {
    const copa = league(2, [bia], [rui, 70]);
    expect(songsLeft(copa, copa.standings.find((s) => s.participant === bia)!, [queued(bia)])).toBe(1);
    expect(countsFor(copa, solo(2), [queued(rui)])).toBe(false);
    expect(countsFor(copa, solo(2), [{ ...queued(rui), competition: null }])).toBe(true);
  });

  it('no mata-mata, só vale o duelo de um confronto aberto, uma vez na fila', () => {
    const copa = knockout([match(bia, rui), match(ana, leo, ana, 5)], [match(null, ana)]);
    expect(openMatch(copa, [2, 1])).toBe(copa.rounds[0]![0]);
    expect(countsFor(copa, duel(2, 1), [])).toBe(true);
    expect(countsFor(copa, { people: [1, 2], mode: 'duet', duet: 'together' }, [])).toBe(false);
    expect(countsFor(copa, duel(1, 3), [])).toBe(false);
    expect(countsFor(copa, duel(3, 4), [])).toBe(false);
    expect(countsFor(copa, duel(1, 2), [queued(bia, rui)])).toBe(false);
  });
});

describe('como a competição vai', () => {
  it('diz as regras e quantas pessoas há', () => {
    expect(rulesText(league(2, [bia], [rui], [ana]))).toBe('Pontos corridos · 2 músicas cada um · 3 pessoas');
    expect(rulesText(knockout([match(bia, rui), match(ana, null, ana)], [match(null, ana)]))).toBe('Mata-mata · 3 pessoas');
  });

  it('nos pontos corridos, quem está na frente e o que falta', () => {
    expect(progressText(league(2, [bia], [rui]))).toBe('faltam 4 músicas');
    expect(progressText(league(2, [bia, 80, 90.5], [rui, 70]))).toBe('Bia na frente, com 170,5 · falta 1 música');
    expect(progressText(league(1, [bia, 80], [rui, 80], [ana]))).toBe('Bia e Rui na frente, com 80,0 · falta 1 música');
  });

  it('no mata-mata, a fase e o que já foi decidido nela, sem contar quem não teve adversário', () => {
    expect(progressText(knockout([match(bia, rui), match(ana, leo, ana, 5)], [match(null, ana)]))).toBe('Semifinal: 1 de 2 duelos decididos');
    expect(progressText(knockout([match(bia, rui), match(ana, null, ana)], [match(null, ana)]))).toBe('Semifinal');
    expect(progressText(knockout([match(bia, rui, bia, 4), match(ana, leo, ana, 5)], [match(bia, ana)]))).toBe('Final');
  });

  it('encerrada, diz quem venceu', () => {
    const over = { ...league(1, [bia, 80], [rui, 80]), endedAt: '2026-12-25' };
    expect(progressText({ ...over, champions: [bia] })).toBe('Bia venceu');
    expect(progressText({ ...over, champions: [bia, rui] })).toBe('Empate entre Bia e Rui');
    expect(progressText(over)).toBe('Encerrada sem vencedor');
  });

  it('dá nome às fases, do fim para o começo', () => {
    expect([0, 1, 2, 3, 4].map((round) => roundName(round, 5))).toEqual(['Primeira fase', 'Oitavas de final', 'Quartas de final', 'Semifinal', 'Final']);
    expect(roundName(0, 1)).toBe('Final');
  });
});

describe('o que uma apresentação mudou', () => {
  it('nos pontos corridos, a posição, se a nota contou', () => {
    const copa = league(2, [bia, 80, 90], [rui, 70], [ana, 70]);
    expect(outcomeText(copa, 11, 1)).toBe('1º lugar, com 170,0 pontos');
    expect(outcomeText(copa, 20, 2)).toBe('Empate em 2º lugar, com 70,0 pontos');
    expect(outcomeText(copa, 99, 1)).toBeNull();
    expect(outcomeText(copa, 20, 4)).toBeNull();
  });

  it('no mata-mata, para onde cada um vai', () => {
    const copa = knockout([match(bia, rui, bia, 4), match(ana, leo, leo, 5)], [match(bia, leo, leo, 6)]);
    expect(outcomeText(copa, 4, 1)).toBe('Vai à final');
    expect(outcomeText(copa, 4, 2)).toBe('Fica por aqui');
    expect(outcomeText(copa, 6, 4)).toBe('Venceu a competição');
    expect(outcomeText(copa, 6, 1)).toBe('Fica com o vice');
    expect(outcomeText(copa, 9, 1)).toBeNull();
  });

  it('o duelo que não decidiu nada é cantado de novo, enquanto a competição não acaba', () => {
    const copa = knockout([match(bia, rui), match(ana, leo, leo, 5)], [match(null, leo)]);
    expect(mustRepeat(copa, 4)).toBe(true);
    expect(mustRepeat(copa, 5)).toBe(false);
    expect(mustRepeat({ ...copa, endedAt: '2026-12-25' }, 4)).toBe(false);
    expect(mustRepeat(league(1, [bia, 80]), 99)).toBe(false);
  });
});

describe('para o que vale quem está no palco', () => {
  const copa = knockout([match(bia, rui), match(ana, leo, ana, 5)], [match(null, ana)]);

  it('no mata-mata, diz também a fase em que as duas pessoas se encontram', () => {
    expect(occasionText(queued(rui, bia), [copa])).toBe('Copa · semifinal');
    expect(occasionText(queued(bia, ana), [knockout([match(bia, rui, bia, 4), match(ana, leo, ana, 5)], [match(bia, ana)])])).toBe('Copa · final');
  });

  it('sem confronto, ou antes de a competição chegar, só o nome', () => {
    expect(occasionText(queued(bia), [league(2, [bia], [rui])])).toBe('Copa');
    expect(occasionText(queued(rui, bia), [])).toBe('Copa');
    expect(occasionText({ ...queued(bia), competition: null }, [copa])).toBeNull();
  });
});
