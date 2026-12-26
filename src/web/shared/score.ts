import { points } from './format';
import type { AnalyzedNote, BrokenRecord, Criteria, LiveScore, NoteKind, Participant, PerformanceResult, RecordKind, ScoreIssue, ScoreProof, ScoringSettings, SingingMode, UnscoredReason, VoiceResult } from './protocol';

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

/** O que cada parte da nota mede, em palavras de quem canta. */
export const MEANINGS: Record<keyof Criteria, string> = {
  pitch: 'o quanto a voz ficou no tom',
  accuracy: 'quantas notas foram acertadas',
  rhythm: 'entrar, trocar e terminar na hora',
  continuity: 'frases inteiras e notas firmes',
};

/** Diferença entre a melhor e a pior parte que já dá para chamar de ponto forte. */
const STANDS_OUT = 5;

/** O que as partes da nota dizem de alguém, na média de tudo o que cantou. */
export function strengthText(criteria: Criteria): string {
  const parts = CRITERIA.flatMap(([key, label]) => (criteria[key] === null ? [] : [{ label: label.toLocaleLowerCase('pt-BR'), value: criteria[key] }])).sort((a, b) => b.value - a.value);
  const [best, worst] = [parts[0]!, parts.at(-1)!];
  return best.value - worst.value < STANDS_OUT ? 'As partes andam juntas, sem um ponto fraco.' : `Ponto forte: ${best.label}. Onde dá para crescer: ${worst.label}.`;
}

export const ISSUES: Record<ScoreIssue, string> = {
  tooLittleVoice: 'A voz quase não apareceu no microfone.',
  missingSound: 'Faltou som do microfone em parte da música.',
  distorted: 'O som do microfone chegou estourado ou com microfonia.',
  songSkipped: 'Parte da música foi pulada.',
  songRepeated: 'Um trecho da música foi cantado duas vezes.',
};

export const UNSCORED: Record<UnscoredReason, string> = {
  disabled: 'A pontuação está desligada.',
  noReference: 'Esta música não tem a melodia para comparar.',
  noMicrophone: 'Nenhum microfone pronto para ouvir.',
  interrupted: 'A música parou antes do fim.',
};

/** Uma marca que caiu, no carimbo. */
export const RECORDS: Record<RecordKind, string> = {
  song: 'Recorde da casa',
  personal: 'Recorde pessoal',
  personalInSong: 'Superou a própria marca',
};

/** Qual era a marca. A da casa também diz de quem era, se não era de quem cantou. */
export function previousText({ kind, previous, holder }: BrokenRecord, singers: readonly Participant[]): string {
  return kind === 'song' && !singers.some((p) => p.id === holder.id) ? `antes, ${points(previous)} de ${holder.name}` : `antes, ${points(previous)}`;
}

/** Quem desistiu da sua vez, no duelo um de cada vez: a nota é só do outro. */
export function absentees({ singers, voices }: PerformanceResult): Participant[] {
  return voices.length === 0 ? [] : singers.filter((s) => s.voice === null).map((s) => s.participant);
}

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

/** Por que não houve número, ou por que ele merece ressalva. */
export function issuesText(voice: Pick<VoiceResult, 'issues'>): string {
  return voice.issues.map((issue) => ISSUES[issue]).join(' ');
}

/** "87,3", ou "87,3 × 57,3" quando são dois microfones; nulo se ninguém teve nota. */
export function totalsText(voices: readonly Pick<LiveScore, 'total'>[]): string | null {
  return voices.some((v) => v.total !== null) ? voices.map((v) => (v.total === null ? '–' : points(v.total))).join(' × ') : null;
}

const NAMES = ['Dó', 'Dó#', 'Ré', 'Ré#', 'Mi', 'Fá', 'Fá#', 'Sol', 'Sol#', 'Lá', 'Lá#', 'Si'] as const;

/** 67 → "Sol". A oitava fica de fora: cada um canta na sua. */
export function noteName(midi: number): string {
  return NAMES[((Math.round(midi) % 12) + 12) % 12]!;
}

// Os mesmos limites da conta: menos voz que isto é respiração, e acertar 60% da nota já é acertá-la.
const LEAST_SUNG = 0.2;
const WHOLE = 0.6;
const NOTHING = 0.15;

/** Como uma nota foi cantada. */
export function verdict(note: AnalyzedNote): string {
  if (note.kind === 'freestyle') {
    return 'Trecho livre';
  }

  if (!note.heard) {
    return 'Sem som do microfone';
  }

  if (note.sung < LEAST_SUNG) {
    return 'Não cantou';
  }

  if (note.kind === 'rap') {
    return 'Falou';
  }

  return note.hit >= WHOLE ? 'Acertou' : note.hit > NOTHING ? 'Acertou um pedaço' : 'Fora do tom';
}

/** O que muda na conta de uma nota especial. */
export const KINDS: Record<NoteKind, string | null> = {
  normal: null,
  golden: 'nota dourada, vale o dobro',
  freestyle: 'não vale pontos',
  rap: 'trecho falado: basta a voz, na hora certa',
};

/** "12 centésimos acima do tom"; nulo quando não houve altura para medir. */
export function offText(note: AnalyzedNote): string | null {
  if (note.cents === null || !note.heard) {
    return null;
  }

  const cents = Math.round(Math.abs(note.cents));
  return cents < 1 ? 'bem no tom' : `${cents} ${cents === 1 ? 'centésimo' : 'centésimos'} ${note.cents > 0 ? 'acima' : 'abaixo'} do tom`;
}

/** "entrou 40 ms depois"; nulo quando a entrada não dá para medir. */
export function entryText(note: AnalyzedNote): string | null {
  if (note.onsetMs === null) {
    return null;
  }

  const ms = Math.round(Math.abs(note.onsetMs));
  return ms < 1 ? 'entrou na hora' : `entrou ${ms} ms ${note.onsetMs > 0 ? 'depois' : 'antes'}`;
}

/** O que dizer depois de refazer a conta de uma nota guardada. */
export function proofText({ matches, engine, voices }: ScoreProof): string {
  return matches
    ? 'Conferida: a conta deu a mesma nota.'
    : engine.stored !== engine.current
      ? `A conta mudou numa atualização: hoje daria ${totalsText(voices) ?? 'sem nota'}. Vale a nota guardada.`
      : 'A conta não bateu com a nota guardada.';
}

type Tolerances = Pick<ScoringSettings, 'pitchTolerance' | 'rhythmTolerance'>;

/** Exigências prontas; quem quiser outra acerta as folgas uma a uma. */
export const LEVELS = [
  { value: 'easy', label: 'Tranquila', pitchTolerance: 45, rhythmTolerance: 120 },
  { value: 'normal', label: 'Normal', pitchTolerance: 30, rhythmTolerance: 80 },
  { value: 'hard', label: 'Exigente', pitchTolerance: 20, rhythmTolerance: 50 },
] as const;

export function levelOf({ pitchTolerance, rhythmTolerance }: Tolerances): (typeof LEVELS)[number]['value'] | null {
  return LEVELS.find((l) => l.pitchTolerance === pitchTolerance && l.rhythmTolerance === rhythmTolerance)?.value ?? null;
}

export const WEIGHTS = [
  { field: 'pitchWeight', criterion: 'pitch', label: 'Afinação' },
  { field: 'accuracyWeight', criterion: 'accuracy', label: 'Precisão' },
  { field: 'rhythmWeight', criterion: 'rhythm', label: 'Ritmo' },
  { field: 'continuityWeight', criterion: 'continuity', label: 'Continuidade' },
] as const;

type Weights = Record<(typeof WEIGHTS)[number]['field'], number>;

export const FACTORY: Weights = { pitchWeight: 40, accuracyWeight: 25, rhythmWeight: 20, continuityWeight: 15 };

/** Quanto cada parte vale na nota, em porcentagem: o que conta é a proporção entre os pesos. Somam sempre 100. */
export function sharesOf(settings: Weights): Weights {
  const total = WEIGHTS.reduce((sum, { field }) => sum + settings[field], 0);
  const weights = total > 0 ? settings : FACTORY;
  const exact = WEIGHTS.map(({ field }) => (weights[field] / (total || 100)) * 100);
  const shares = exact.map(Math.floor);
  // O que o arredondamento comeu volta para quem perdeu mais.
  const order = exact.map((value, i) => ({ i, lost: value - Math.floor(value) })).sort((a, b) => b.lost - a.lost);
  for (let missing = 100 - shares.reduce((a, b) => a + b, 0), next = 0; missing > 0; missing--, next++) {
    shares[order[next]!.i]!++;
  }

  return Object.fromEntries(WEIGHTS.map(({ field }, i) => [field, shares[i]!])) as Weights;
}
