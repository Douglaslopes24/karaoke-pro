import type { MelodyNote, NoteKind } from '@/protocol';
import { schedule, type Span, type Turn } from '../lyrics/schedule';

/** Linhas curtas dividem uma página: trocar a cada dois segundos cansa, e assim se vê o que vem depois. */
const FULL_PAGE = 9000;
/** Depois de uma pausa destas, a página é outra. */
const LONGEST_PAUSE = 3000;

/** Espaço antes da primeira nota e depois da última, para ninguém começar na borda. */
const LEAD = 420;
const TAIL = 220;

/** Semitons de folga acima e abaixo da melodia, onde aparece quem desafina. */
const ROOM = 6;
const LEAST_SPAN = 15;

export interface LaneNote {
  start: number;
  end: number;
  midi: number;
  kind: NoteKind;
  /** Vozes que devem cantar esta nota. */
  voices: number[];
  alternative: boolean;
}

/** Um pedaço da melodia que cabe na tela de uma vez. */
export interface LanePage extends Span {
  /** Tempo nas bordas da página. */
  from: number;
  to: number;
  /** A partir daqui a voz é desenhada nesta página, e não na anterior. */
  since: number;
  /** Altura no meio da página. */
  center: number;
  notes: LaneNote[];
}

export interface LaneSheet {
  turns: Turn<LanePage>[];
  /** Semitons entre o pé e o alto; igual em todas as páginas, para um intervalo ter sempre o mesmo tamanho. */
  span: number;
  /** Há notas que duas vozes cantam juntas. */
  isShared: boolean;
}

/**
 * Divide a melodia em páginas que viram junto com a letra.
 * @param voices A melodia de cada voz desta faixa, com o número que ela tem na nota.
 */
export function buildLane(voices: readonly { voice: number; notes: readonly MelodyNote[] }[]): LaneSheet {
  const pages: LaneNote[][] = [];
  let end = -Infinity;
  for (const line of linesOf(merge(voices))) {
    const page = pages.at(-1);
    const start = line[0]!.start;
    const lineEnd = Math.max(...line.map((n) => n.end));
    if (page && lineEnd - page[0]!.start <= FULL_PAGE && start - end <= LONGEST_PAUSE) {
      page.push(...line);
    } else {
      pages.push(line);
    }

    end = Math.max(end, lineEnd);
  }

  let widest = 0;
  let previousEnd = -Infinity;
  const spans = pages.map((notes): LanePage => {
    const heights = notes.map((n) => n.midi);
    const [low, high] = [Math.min(...heights), Math.max(...heights)];
    widest = Math.max(widest, high - low);
    const start = notes[0]!.start;
    const last = Math.max(...notes.map((n) => n.end));
    const page = { start, end: last, from: start - LEAD, to: last + TAIL, since: (previousEnd + start) / 2, center: (low + high) / 2, notes };
    previousEnd = last;
    return page;
  });
  return { turns: schedule(spans), span: Math.max(LEAST_SPAN, widest + ROOM), isShared: pages.some((notes) => notes.some((n) => n.voices.length > 1)) };
}

/** Página em que cai um ponto da música. */
export function pageAt(turns: readonly Turn<LanePage>[], ms: number): number {
  let page = 0;
  while (page + 1 < turns.length && turns[page + 1]!.line.since <= ms) {
    page++;
  }

  return page;
}

/** Notas que as duas vozes cantam juntas viram uma só. */
function merge(voices: readonly { voice: number; notes: readonly MelodyNote[] }[]): (LaneNote & { line: number })[] {
  const known = new Map<string, LaneNote & { line: number }>();
  for (const { voice, notes } of voices) {
    for (const { start, end, midi, kind, line, alternative } of notes) {
      const key = `${start}/${end}/${midi}`;
      const same = known.get(key);
      if (!same) {
        known.set(key, { start, end, midi, kind, line, voices: [voice], alternative });
      } else if (!same.voices.includes(voice)) {
        same.voices.push(voice);
      }
    }
  }

  return [...known.values()].sort((a, b) => a.start - b.start);
}

function linesOf(notes: readonly (LaneNote & { line: number })[]): LaneNote[][] {
  const lines = new Map<number, LaneNote[]>();
  for (const { line, ...note } of notes) {
    const own = lines.get(line);
    if (own) {
      own.push(note);
    } else {
      lines.set(line, [note]);
    }
  }

  return [...lines.values()].sort((a, b) => a[0]!.start - b[0]!.start);
}
