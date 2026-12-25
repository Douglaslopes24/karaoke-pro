/** O que tem hora de entrar e de sair: uma linha da letra, uma página de notas. */
export interface Span {
  start: number;
  end: number;
}

/** A linha sobe um pouco antes de ser cantada, para dar tempo de ler. */
const LEAD = 250;
/** Depois de uma linha, o fôlego antes de a próxima tomar o lugar dela. */
const BREATH = 120;
const LONG_BREATH = 600;
const LONG_REST = 6000;

/** A partir desta pausa, a entrada é contada. */
export const COUNTED_REST = 4000;
/** A partir desta, também aparece quanto falta. */
const TIMED_REST = 10_000;
const BEATS = 3;
const BEAT = 1000;

export interface Turn<T extends Span = Span> {
  line: T;
  /** Quando a linha passa a ser a da vez. */
  focusAt: number;
  /** Silêncio antes da linha. */
  rest: number;
}

export function schedule<T extends Span>(lines: readonly T[]): Turn<T>[] {
  let sungUntil = 0;
  let focus = -Infinity;
  return lines.map((line, i) => {
    const rest = Math.max(0, line.start - sungUntil);
    if (i > 0) {
      focus = Math.max(focus, Math.min(line.start - LEAD, sungUntil + (rest > LONG_REST ? LONG_BREATH : BREATH)));
    }

    sungUntil = Math.max(sungUntil, line.end);
    return { line, focusAt: focus, rest };
  });
}

/** Índice da linha da vez; a primeira já está na tela antes de a música começar. */
export function turnAt(turns: readonly Turn[], ms: number): number {
  let low = 0;
  let high = turns.length - 1;
  while (low < high) {
    const middle = (low + high + 1) >> 1;
    if (turns[middle]!.focusAt <= ms) {
      low = middle;
    } else {
      high = middle - 1;
    }
  }

  return low;
}

/** O que mostrar enquanto a linha não começa: segundos que faltam numa pausa longa e a contagem de entrada. */
export function entranceAt(turn: Turn, ms: number): { seconds: number; beats: number } | null {
  const left = turn.line.start - ms;
  if (turn.rest < COUNTED_REST || left <= 0) {
    return null;
  }

  const beats = Math.min(BEATS, Math.ceil(left / BEAT));
  return { seconds: turn.rest >= TIMED_REST && left > BEATS * BEAT ? Math.ceil(left / 1000) : 0, beats };
}
