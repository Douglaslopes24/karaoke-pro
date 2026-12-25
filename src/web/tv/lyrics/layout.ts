/** Um pedaço de texto cantado de uma vez, com a posição na linha ainda sem quebras. */
export interface Piece {
  start: number;
  end: number;
  from: number;
  to: number;
  /** A linha pode ser quebrada antes dele. */
  canBreak: boolean;
}

const CJK = /[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af]/;

export function canBreakBetween(before: string, after: string): boolean {
  return /[\s-]$/.test(before) || /^\s/.test(after) || (CJK.test(before.slice(-1)) && CJK.test(after.slice(0, 1)));
}

/**
 * Divide a linha em fileiras que cabem na largura: o menor número possível e, com ele, as mais
 * iguais, para não sobrar uma palavra sozinha embaixo. Devolve onde cada fileira começa.
 */
export function breakRows(pieces: readonly Piece[], width: number): number[] {
  const starts = pieces.map((_, i) => i).filter((i) => i === 0 || pieces[i]!.canBreak);
  const measure = (from: number, to: number) => pieces[(starts[to] ?? pieces.length) - 1]!.to - pieces[starts[from]!]!.from;

  // best[i]: a menor "fileira mais larga" possível para o que vem de i em diante, com cada número de fileiras.
  const memo = new Map<string, { widest: number; cuts: number[] }>();
  const solve = (from: number, rows: number): { widest: number; cuts: number[] } => {
    if (rows === 1) {
      return { widest: measure(from, starts.length), cuts: [from] };
    }

    const key = `${from}/${rows}`;
    const known = memo.get(key);
    if (known) {
      return known;
    }

    let best = { widest: Infinity, cuts: [from] };
    for (let next = from + 1; next <= starts.length - rows + 1; next++) {
      const rest = solve(next, rows - 1);
      const widest = Math.max(measure(from, next), rest.widest);
      if (widest < best.widest) {
        best = { widest, cuts: [from, ...rest.cuts] };
      }
    }

    memo.set(key, best);
    return best;
  };

  if (pieces.length === 0) {
    return [];
  }

  let answer = solve(0, 1);
  for (let rows = 2; answer.widest > width && rows <= starts.length; rows++) {
    answer = solve(0, rows);
  }

  return answer.cuts.map((cut) => starts[cut]!);
}

/** Até onde a fileira está pintada neste instante, na mesma medida de <c>from</c> e <c>to</c>. */
export function paintedAt(pieces: readonly Pick<Piece, 'start' | 'end' | 'from' | 'to'>[], ms: number): number {
  let painted = pieces[0]?.from ?? 0;
  for (const piece of pieces) {
    if (ms < piece.start) {
      break;
    }

    painted = ms >= piece.end ? piece.to : piece.from + ((piece.to - piece.from) * (ms - piece.start)) / (piece.end - piece.start);
  }

  return painted;
}
