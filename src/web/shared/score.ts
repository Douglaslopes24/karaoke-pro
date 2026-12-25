import type { AnalyzedNote, Criteria, LiveScore, PerformanceResult, ScoreIssue, SingingMode, UnscoredReason } from './protocol';

const RANKS: readonly (readonly [least: number, name: string])[] = [
  [95, 'Lenda do palco'],
  [85, 'Voz de ouro'],
  [75, 'Estrela da noite'],
  [60, 'Mandou bem'],
  [40, 'No caminho'],
  [0, 'Valeu a coragem'],
];

/** Categoria de uma nota final. */
export function rank(total: number): string {
  return RANKS.find(([least]) => total >= least)![1];
}

const PRAISES: readonly (readonly [least: number, word: string])[] = [
  [92, 'Perfeito'],
  [78, 'Ótimo'],
  [60, 'Bom'],
  [40, 'Quase'],
];

/** O que dizer de uma linha da letra que acabou de ser cantada; abaixo de um tanto, nada. */
export function praise(score: number): string | null {
  return PRAISES.find(([least]) => score >= least)?.[1] ?? null;
}

export const CRITERIA: readonly (readonly [keyof Criteria, string])[] = [
  ['pitch', 'Afinação'],
  ['accuracy', 'Precisão'],
  ['rhythm', 'Ritmo'],
  ['continuity', 'Continuidade'],
];

export const ISSUES: Record<ScoreIssue, string> = {
  tooLittleVoice: 'A voz quase não apareceu no microfone.',
  missingSound: 'Faltou som do microfone em parte da música.',
  distorted: 'O som do microfone chegou estourado.',
  songSkipped: 'Parte da música foi pulada.',
  songRepeated: 'Um trecho da música foi cantado duas vezes.',
};

export const UNSCORED: Record<UnscoredReason, string> = {
  disabled: 'A pontuação está desligada.',
  noReference: 'Esta música não tem a melodia para comparar.',
  noMicrophone: 'Nenhum microfone pronto para ouvir.',
  interrupted: 'A música parou antes do fim.',
};

/** De quem é uma nota que vale para mais de uma pessoa. */
export function sharedText(mode: SingingMode, people: number): string | null {
  return people < 2 ? null : mode === 'group' ? 'Nota do grupo' : 'Nota da dupla, num microfone só';
}

export interface SingerGroup {
  /** Posições na lista de cantores. */
  singers: number[];
  /** Qual das notas é a deles; nulo para quem não está sendo avaliado. */
  voice: number | null;
}

/** Junta quem divide o microfone, na ordem dos cantores. */
export function groupSingers(count: number, voices: readonly Pick<LiveScore, 'singers'>[]): SingerGroup[] {
  const groups: SingerGroup[] = [];
  for (let singer = 0; singer < count; singer++) {
    const voice = voices.findIndex((v) => v.singers.includes(singer));
    const group = voice < 0 ? undefined : groups.find((g) => g.voice === voice);
    if (group) {
      group.singers.push(singer);
    } else {
      groups.push({ singers: [singer], voice: voice < 0 ? null : voice });
    }
  }

  return groups;
}

/** Quem cantou em cada uma das notas. */
export function singersOf(result: PerformanceResult, voice: number) {
  return result.singers.filter((s) => s.voice === voice).map((s) => s.participant);
}

/** Quanto a voz ficou acima ou abaixo do tom, no geral, em centésimos de semitom. Só conta quem estava na nota. */
export function usualCents(notes: readonly AnalyzedNote[]): number | null {
  return middle(notes.flatMap((n) => (n.cents !== null && Math.abs(n.cents) <= 100 ? [n.cents] : [])));
}

/** Quanto as entradas ficaram atrasadas ou adiantadas, no geral, em milissegundos. */
export function usualOnset(notes: readonly AnalyzedNote[]): number | null {
  return middle(notes.flatMap((n) => (n.onsetMs !== null ? [n.onsetMs] : [])));
}

/** Com menos medidas que isto, uma tendência seria palpite. */
const LEAST = 6;

function middle(values: readonly number[]): number | null {
  if (values.length < LEAST) {
    return null;
  }

  const sorted = [...values].sort((a, b) => a - b);
  const half = sorted.length >> 1;
  return sorted.length % 2 === 1 ? sorted[half]! : (sorted[half - 1]! + sorted[half]!) / 2;
}

/** Diferença que ninguém nota. */
const UNNOTICED_CENTS = 12;
const UNNOTICED_MS = 25;

export function centsText(cents: number): string {
  return Math.abs(cents) < UNNOTICED_CENTS ? 'bem no tom' : `um pouco ${cents > 0 ? 'acima' : 'abaixo'} do tom`;
}

export function onsetText(ms: number): string {
  return Math.abs(ms) < UNNOTICED_MS ? 'bem na hora' : `um pouco ${ms > 0 ? 'atrasado' : 'adiantado'}`;
}
