import { describe, expect, it } from 'vitest';
import { bestLine, strokes, verseSpan } from '@/analysis';
import type { AnalyzedNote, AnalyzedVoice, MelodyNote } from '@/protocol';
import { centsText, groupSingers, onsetText, praise, rank, sharedText, usualCents, usualOnset } from '@/score';
import { buildLane, pageAt } from '../tv/notes/pages';
import { peopleText } from '../tv/scenes/Announce';

const heard = (cents: number | null, onsetMs: number | null = null): AnalyzedNote => ({
  start: 0, end: 500, midi: 60, kind: 'normal', line: 0, text: 'lá', heard: true, sung: 1, hit: 1, cents, onsetMs,
});

describe('categorias', () => {
  it('cada faixa tem um nome, do zero ao cem', () => {
    expect([100, 95, 94.9, 85, 75, 60, 40, 39.9, 0].map(rank)).toEqual([
      'Lenda do palco', 'Lenda do palco', 'Voz de ouro', 'Voz de ouro', 'Estrela da noite', 'Mandou bem', 'No caminho', 'Valeu a coragem', 'Valeu a coragem',
    ]);
  });

  it('uma linha mal cantada não ganha carimbo', () => {
    expect([100, 92, 80, 60, 40, 39].map(praise)).toEqual(['Perfeito', 'Perfeito', 'Ótimo', 'Bom', 'Quase', null]);
  });

  it('diz de quem é uma nota que vale para mais de um', () => {
    expect(sharedText('solo', 1)).toBeNull();
    expect(sharedText('duel', 2)).toBe('Nota da dupla, num microfone só');
    expect(sharedText('group', 5)).toBe('Nota do grupo');
  });
});

describe('quem canta em qual microfone', () => {
  it('quem divide o microfone fica junto, na ordem em que foi chamado', () => {
    expect(groupSingers(4, [{ singers: [0, 2] }, { singers: [1] }])).toEqual([
      { singers: [0, 2], voice: 0 },
      { singers: [1], voice: 1 },
      { singers: [3], voice: null },
    ]);
    expect(groupSingers(2, [])).toEqual([{ singers: [0], voice: null }, { singers: [1], voice: null }]);
  });
});

describe('tendência da voz', () => {
  it('é a do meio, sem se deixar levar por uma nota perdida', () => {
    expect(usualCents([18, 20, 22, 24, 26, 90].map((c) => heard(c)))).toBe(23);
    expect(usualOnset([-40, -38, -36, -34, -32, 300].map((ms) => heard(0, ms)))).toBe(-35);
  });

  it('com poucas medidas não há tendência', () => {
    expect(usualCents([18, 20, 22, 24, 26].map((c) => heard(c)))).toBeNull();
    // Quem estava em outra nota não estava "um pouco acima".
    expect(usualCents([18, 20, 22, 24, 26, 400].map((c) => heard(c)))).toBeNull();
    expect(usualOnset(Array.from({ length: 8 }, () => heard(0)))).toBeNull();
  });

  it('só fala do que dá para notar', () => {
    expect([0, 11, 13, -13].map(centsText)).toEqual(['bem no tom', 'bem no tom', 'um pouco acima do tom', 'um pouco abaixo do tom']);
    expect([0, -24, 40, -40].map(onsetText)).toEqual(['bem na hora', 'bem na hora', 'um pouco atrasado', 'um pouco adiantado']);
  });
});

describe('melhor verso', () => {
  const voice = (lines: [start: number, end: number, score: number, text: string, notes?: number][], trace: number[] = []): AnalyzedVoice => ({
    alignmentMs: 0,
    isDelayMeasured: true,
    lines: lines.map(([start, end, score, text], line) => ({ line, start, end, score, text })),
    notes: lines.flatMap(([start, , , , notes = 6], line) => Array.from({ length: notes }, () => ({ ...heard(0), start, line }))),
    trace,
  });

  it('é o de maior nota; entre iguais, o mais longo', () => {
    expect(bestLine(voice([[0, 2000, 80, 'um'], [2000, 4000, 95, 'dois'], [4000, 9000, 95.04, 'três'], [9000, 10_000, 95.02, 'quatro']]))?.text).toBe('três');
  });

  it('não escolhe um verso de duas notas nem um sem texto', () => {
    expect(bestLine(voice([[0, 900, 100, 'Ô, ô', 2], [2000, 4000, 99, ''], [4000, 6000, 70, 'este']]))?.text).toBe('este');
    expect(bestLine(voice([]))).toBeNull();
  });

  it('mostra a voz entrar e sair sem invadir a linha vizinha', () => {
    const song = voice([[1000, 3000, 90, 'a'], [3040, 5000, 95, 'b'], [6000, 8000, 80, 'c']]);
    expect(song.lines.map((line) => verseSpan(song, line))).toEqual([[850, 3040], [3000, 5150], [5850, 8150]]);
    // Vozes que se cruzam: a linha nunca perde um pedaço dela.
    const crossed = voice([[1000, 4000, 90, 'a'], [3000, 5000, 90, 'b']]);
    expect(crossed.lines.map((line) => verseSpan(crossed, line))).toEqual([[850, 4000], [3000, 5150]]);
  });

  it('o traço se parte onde houve silêncio', () => {
    const sung = voice([[0, 1000, 90, 'a']], [0, 60, 1, 43, 60.5, 1, 86, 61, 1, 400, 64, 0, 443, 64, 0, 2000, 70, 0]);
    expect(strokes(sung, 40, 1000).map((stroke) => stroke.map((p) => p.ms))).toEqual([[43, 86], [400, 443]]);
  });
});

describe('faixa de notas', () => {
  const note = (start: number, end: number, line: number, midi = 60): MelodyNote => ({ start, end, midi, kind: 'normal', line, alternative: false });
  const pages = (...notes: MelodyNote[]) => buildLane([{ voice: 0, notes }]).turns.map((t) => [t.line.start, t.line.end]);

  it('junta linhas curtas e muda de página depois de uma pausa', () => {
    expect(pages(note(1000, 2000, 0), note(2100, 3000, 0), note(3500, 5000, 1), note(12_000, 14_000, 2))).toEqual([[1000, 5000], [12_000, 14_000]]);
    // Juntas passariam de nove segundos.
    expect(pages(note(0, 5000, 0), note(5200, 9500, 1))).toEqual([[0, 5000], [5200, 9500]]);
    expect(pages()).toEqual([]);
  });

  it('a mesma nota nas duas vozes é uma nota só, das duas', () => {
    const lane = buildLane([{ voice: 0, notes: [note(0, 500, 0), note(600, 900, 0, 64)] }, { voice: 1, notes: [note(0, 500, 0), note(600, 900, 0, 60)] }]);
    expect(lane.isShared).toBe(true);
    expect(lane.turns[0]!.line.notes.map((n) => [n.midi, n.voices])).toEqual([[60, [0, 1]], [64, [0]], [60, [1]]]);
    expect(buildLane([{ voice: 0, notes: [note(0, 500, 0)] }, { voice: 1, notes: [note(600, 900, 1)] }]).isShared).toBe(false);
  });

  it('um intervalo tem o mesmo tamanho em todas as páginas, com folga para quem desafina', () => {
    expect(buildLane([{ voice: 0, notes: [note(0, 500, 0, 60), note(500, 900, 0, 62)] }]).span).toBe(15);
    expect(buildLane([{ voice: 0, notes: [note(0, 500, 0, 50), note(500, 900, 0, 74), note(9000, 9500, 1, 60)] }]).span).toBe(30);
  });

  it('a voz passa a ser desenhada na página seguinte no meio da pausa', () => {
    const { turns } = buildLane([{ voice: 0, notes: [note(1000, 2000, 0), note(12_000, 14_000, 1)] }]);
    expect([0, 1500, 6900, 7100, 13_000].map((ms) => pageAt(turns, ms))).toEqual([0, 0, 0, 1, 1]);
  });
});

describe('nomes no cartaz de chamada', () => {
  const people = (...all: string[]) => all.map((name) => ({ name }));

  it('mostra todos enquanto couberem', () => {
    expect(peopleText(people('Marina', 'Rui'))).toBe('Marina e Rui');
    expect(peopleText(people('Ana', 'Bia', 'Caio', 'Duda'))).toBe('Ana, Bia, Caio e Duda');
  });

  it('o que não cabe vira um número, e nunca some', () => {
    expect(peopleText(people('Ana', 'Bia', 'Caio', 'Duda', 'Edu'))).toBe('Ana, Bia, Caio e mais 2');
    expect(peopleText(people('Maria Antonieta de Albuquerque', 'José Bonifácio de Andrada', 'Tia Conceição do Salgueiro', 'Zé', 'Edu'))).toBe('Maria Antonieta de Albuquerque, José Bonifácio de Andrada e mais 3');
    expect(peopleText(people('Um Nome Que Ninguém Teria Coragem De Dar A Um Filho Seu Jamais'))).toBe('Um Nome Que Ninguém Teria Coragem De Dar A Um Filho Seu Jamais');
  });
});
