import { useEffect, useState } from 'preact/hooks';
import { api, ApiError } from './api';
import type { AnalyzedLine, AnalyzedNote, AnalyzedVoice, PerformanceAnalysis } from './protocol';

export interface LoadedAnalysis {
  analysis: PerformanceAnalysis | null;
  problem: string | null;
}

/** A comparação de uma apresentação com a melodia; nula enquanto não chega. */
export function useAnalysis(id: number | undefined, query = ''): LoadedAnalysis {
  const [loaded, setLoaded] = useState<LoadedAnalysis & { id?: number }>({ analysis: null, problem: null });
  useEffect(() => {
    if (id === undefined) {
      return undefined;
    }

    let isGone = false;
    api.get<PerformanceAnalysis>(`/api/performances/${id}/analysis${query}`).then(
      (analysis) => !isGone && setLoaded({ id, analysis, problem: null }),
      (error: unknown) => !isGone && setLoaded({ id, analysis: null, problem: error instanceof ApiError ? error.message : 'A análise não abriu.' }),
    );
    return () => {
      isGone = true;
    };
  }, [id, query]);
  return loaded.id === id ? loaded : { analysis: null, problem: null };
}

/** Com menos notas que isto, uma linha perfeita não diz muito. */
const LEAST_NOTES = 4;

/** A linha da letra mais bem cantada; entre iguais, a mais longa. */
export function bestLine(voice: AnalyzedVoice): AnalyzedLine | null {
  let best: AnalyzedLine | null = null;
  for (const line of voice.lines) {
    if (line.text && voice.notes.filter((n) => n.line === line.line).length >= LEAST_NOTES && (!best || isBetter(line, best))) {
      best = line;
    }
  }

  return best;
}

function isBetter(line: AnalyzedLine, than: AnalyzedLine): boolean {
  const difference = line.score - than.score;
  return difference > 0.05 || (difference > -0.05 && line.end - line.start > than.end - than.start);
}

/** Marca de uma nota que continua a sílaba da anterior. */
export const HELD = '~';

/** O que se canta em cada nota. Quem continua uma sílaba repete a dela. */
export function syllables(notes: readonly AnalyzedNote[]): string[] {
  let last = '';
  return notes.map(({ text }) => {
    last = text && text !== HELD ? text : last;
    return last;
  });
}

/** Folga antes e depois de uma linha, para ver a voz entrar e sair. */
const AROUND = 150;

/** O pedaço da música a mostrar para uma linha: com folga, mas sem invadir a linha vizinha. */
export function verseSpan(voice: AnalyzedVoice, line: AnalyzedLine): [from: number, to: number] {
  let [from, to] = [line.start - AROUND, line.end + AROUND];
  for (const other of voice.lines) {
    if (other.start < line.start) {
      from = Math.max(from, Math.min(other.end, line.start));
    } else if (other.start > line.start) {
      to = Math.min(to, Math.max(other.start, line.end));
    }
  }

  return [from, to];
}

/** Pontos mais afastados que isto não são o mesmo som. */
const JOINED = 130;

export interface Stroke {
  ms: number;
  note: number;
}

/** Os traços da voz entre dois pontos da música: um traço novo a cada silêncio. */
export function strokes(voice: AnalyzedVoice, from: number, to: number): Stroke[][] {
  const { trace } = voice;
  const lines: Stroke[][] = [];
  for (let i = 0; i + 2 < trace.length; i += 3) {
    const [ms, note] = [trace[i]!, trace[i + 1]!];
    if (ms < from || ms > to) {
      continue;
    }

    const last = lines.at(-1);
    if (last && ms - last.at(-1)!.ms <= JOINED) {
      last.push({ ms, note });
    } else {
      lines.push([{ ms, note }]);
    }
  }

  return lines;
}
