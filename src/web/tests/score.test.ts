import { describe, expect, it } from 'vitest';
import { bestLine, strokes, syllables, verseSpan } from '@/analysis';
import type { AnalyzedNote, AnalyzedVoice, BrokenRecord, Criteria, MelodyNote, Participant, PerformanceResult } from '@/protocol';
import {
  absentees, centsText, entryText, FACTORY, groupSingers, levelOf, noteName, offText, onsetText, praise, previousText, proofText, rank, sharedText, sharesOf, strengthText,
  totalsText, usualCents, usualOnset, verdict,
} from '@/score';
import { bands, bandText, TIME, TUNE } from '@/spread';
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

const person = (id: number, name: string): Participant => ({ id, name, color: 0, avatar: null, createdBy: '' });
const [bia, rui] = [person(1, 'Bia'), person(2, 'Rui')];

describe('marcas que caíram', () => {
  const broken = (kind: BrokenRecord['kind'], holder: Participant): BrokenRecord => ({ voice: 0, kind, previous: 84.2, holder });

  it('diz qual era a marca, e de quem era quando era de outra pessoa', () => {
    expect(previousText(broken('song', rui), [bia])).toBe('antes, 84,2 de Rui');
    expect(previousText(broken('song', rui), [bia, rui])).toBe('antes, 84,2');
    expect(previousText(broken('personal', bia), [bia])).toBe('antes, 84,2');
  });
});

describe('como alguém canta', () => {
  const criteria = (pitch: number, accuracy: number, rhythm: number | null, continuity: number): Criteria => ({ pitch, accuracy, rhythm, continuity });

  it('aponta o melhor e o pior quando a distância diz alguma coisa', () => {
    expect(strengthText(criteria(80, 92, 85, 71))).toBe('Ponto forte: precisão. Onde dá para crescer: continuidade.');
    expect(strengthText(criteria(80, 84.9, 82, 81))).toBe('As partes andam juntas, sem um ponto fraco.');
    expect(strengthText(criteria(60, 75, null, 90))).toBe('Ponto forte: continuidade. Onde dá para crescer: afinação.');
  });

  it('só chama de desistente quem não teve a vez dele numa apresentação com nota', () => {
    const result = (voices: number, ...singers: (readonly [Participant, number | null])[]) =>
      ({ voices: Array(voices).fill({}), singers: singers.map(([participant, voice]) => ({ participant, voice })) }) as unknown as PerformanceResult;
    expect(absentees(result(1, [bia, 0], [rui, null]))).toEqual([rui]);
    expect(absentees(result(2, [bia, 0], [rui, 1]))).toEqual([]);
    expect(absentees(result(0, [bia, null], [rui, null]))).toEqual([]);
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

describe('nota por nota', () => {
  const note = (change: Partial<AnalyzedNote>): AnalyzedNote => ({ ...heard(0), ...change });

  it('diz como cada nota foi cantada', () => {
    expect(verdict(note({ hit: 1 }))).toBe('Acertou');
    expect(verdict(note({ hit: 0.6 }))).toBe('Acertou');
    expect(verdict(note({ hit: 0.59 }))).toBe('Acertou um pedaço');
    expect(verdict(note({ hit: 0.15 }))).toBe('Fora do tom');
    expect(verdict(note({ sung: 0.1, hit: 0 }))).toBe('Não cantou');
  });

  it('não culpa quem canta pelo que o microfone não ouviu', () => {
    expect(verdict(note({ heard: false, sung: 0, hit: 0 }))).toBe('Sem som do microfone');
    expect(offText(note({ heard: false, cents: 0 }))).toBeNull();
  });

  it('trecho livre e trecho falado não têm afinação', () => {
    expect(verdict(note({ kind: 'freestyle', sung: 0, hit: 0 }))).toBe('Trecho livre');
    expect(verdict(note({ kind: 'rap', hit: 0 }))).toBe('Falou');
    expect(verdict(note({ kind: 'rap', sung: 0, hit: 0 }))).toBe('Não cantou');
  });

  it('dá as medidas em palavras', () => {
    expect([0.4, 1, 12.4, -80].map((cents) => offText(note({ cents })))).toEqual(['bem no tom', '1 centésimo acima do tom', '12 centésimos acima do tom', '80 centésimos abaixo do tom']);
    expect([null, 0.2, 40, -25.6].map((onsetMs) => entryText(note({ onsetMs })))).toEqual([null, 'entrou na hora', 'entrou 40 ms depois', 'entrou 26 ms antes']);
    expect([60, 61, 71, 48, 69.4, -1].map(noteName)).toEqual(['Dó', 'Dó#', 'Si', 'Dó', 'Lá', 'Si']);
  });

  it('a sílaba comprida vale para todas as notas dela', () => {
    expect(syllables(['Lá', '~', '', 'vai'].map((text) => note({ text })))).toEqual(['Lá', 'Lá', 'Lá', 'vai']);
    expect(syllables([note({ text: '~' })])).toEqual(['']);
  });
});

describe('medidas em faixas', () => {
  it('conta cada medida na faixa mais próxima e junta os extremos', () => {
    const counted = bands([0, 9, -9.9, 11, 31, -400, 5000], TUNE);
    expect(counted).toHaveLength(11);
    expect(counted.filter((b) => b.count > 0)).toEqual([{ middle: -100, count: 1 }, { middle: 0, count: 3 }, { middle: 20, count: 1 }, { middle: 40, count: 1 }, { middle: 100, count: 1 }]);
    expect(bands([], TIME).every((b) => b.count === 0)).toBe(true);
  });

  it('o nome da faixa diz o que cabe nela', () => {
    expect([0, 20, -40, 100, -100].map((middle) => bandText(middle, TUNE))).toEqual([
      'no tom', 'de 10 a 30 centésimos acima', 'de 30 a 50 centésimos abaixo', 'mais de 90 centésimos acima', 'mais de 90 centésimos abaixo',
    ]);
    expect([0, 50, -250].map((middle) => bandText(middle, TIME))).toEqual(['na hora', 'de 25 a 75 ms depois', 'mais de 225 ms antes']);
  });
});

describe('totais e conferência', () => {
  it('põe as notas numa linha, sem inventar a que falta', () => {
    expect(totalsText([{ total: 87.34 }])).toBe('87,3');
    expect(totalsText([{ total: 100 }, { total: 57.3 }])).toBe('100,0 × 57,3');
    expect(totalsText([{ total: null }, { total: 57.3 }])).toBe('– × 57,3');
    expect(totalsText([{ total: null }])).toBeNull();
    expect(totalsText([])).toBeNull();
  });

  it('diz o que a conferência encontrou', () => {
    const proof = (matches: boolean, stored: number, total: number | null) => proofText({ matches, engine: { stored, current: 2 }, voices: [{ total, criteria: { pitch: 90, accuracy: 90, rhythm: null, continuity: 90 } }] });
    expect(proof(true, 2, 90)).toBe('Conferida: a conta deu a mesma nota.');
    expect(proof(false, 1, 91.2)).toBe('A conta mudou numa atualização: hoje daria 91,2. Vale a nota guardada.');
    expect(proof(false, 1, null)).toContain('hoje daria sem nota');
    expect(proof(false, 2, 90)).toBe('A conta não bateu com a nota guardada.');
  });
});

describe('ajustes da pontuação', () => {
  it('a parte de cada um soma sempre cem', () => {
    expect(sharesOf(FACTORY)).toEqual(FACTORY);
    expect(Object.values(sharesOf({ pitchWeight: 1, accuracyWeight: 1, rhythmWeight: 1, continuityWeight: 0 }))).toEqual([34, 33, 33, 0]);
    expect(Object.values(sharesOf({ pitchWeight: 100, accuracyWeight: 0, rhythmWeight: 0, continuityWeight: 0 }))).toEqual([100, 0, 0, 0]);
    for (const [a, b, c, d] of [[5, 95, 35, 70], [55, 5, 5, 5], [15, 15, 15, 40]] as const) {
      const shares = Object.values(sharesOf({ pitchWeight: a, accuracyWeight: b, rhythmWeight: c, continuityWeight: d }));
      expect(shares.reduce((x, y) => x + y)).toBe(100);
    }
  });

  it('com tudo em zero valem os pesos de fábrica, como no servidor', () => {
    expect(sharesOf({ pitchWeight: 0, accuracyWeight: 0, rhythmWeight: 0, continuityWeight: 0 })).toEqual(FACTORY);
  });

  it('reconhece a exigência pelas folgas', () => {
    expect(levelOf({ pitchTolerance: 30, rhythmTolerance: 80 })).toBe('normal');
    expect(levelOf({ pitchTolerance: 45, rhythmTolerance: 120 })).toBe('easy');
    expect(levelOf({ pitchTolerance: 45, rhythmTolerance: 80 })).toBeNull();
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
