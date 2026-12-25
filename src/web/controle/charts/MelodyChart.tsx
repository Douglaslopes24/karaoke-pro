import { useState } from 'preact/hooks';
import { HELD, strokes, syllables, verseSpan } from '@/analysis';
import type { AnalyzedLine, AnalyzedNote, AnalyzedVoice } from '@/protocol';
import { entryText, KINDS, noteName, offText, verdict } from '@/score';
import { Scrubber, Tip } from './Scrubber';
import { useWidth } from './size';

const HEIGHT = 216;
const TOP = 12;
/** Fila das sílabas, embaixo. */
const WORDS = 30;
/** Semitons de folga acima e abaixo da melodia, para ver a voz sair dela. */
const ROOM = 2.5;
/** Menos que isto entre dois nomes de nota, e um cobriria o outro. */
const NAME_HEIGHT = 15;
/** Largura média de uma letra das sílabas. */
const LETTER = 7.4;
/** Meio losango: a marca de uma nota dourada. */
const GEM = 3.5;

/** Uma linha da letra: a melodia escrita e, por cima dela, a voz como foi ouvida. */
export function MelodyChart({ voice, line }: { voice: AnalyzedVoice; line: AnalyzedLine }) {
  const [plot, width] = useWidth<HTMLDivElement>();
  const [looked, look] = useState<number | null>(null);
  const notes = voice.notes.filter((n) => n.line === line.line);
  const words = syllables(notes);
  const [from, to] = verseSpan(voice, line);
  const [low, high] = [Math.min(...notes.map((n) => n.midi)) - ROOM, Math.max(...notes.map((n) => n.midi)) + ROOM];
  const row = (HEIGHT - TOP - WORDS) / (high - low);
  const x = (ms: number) => ((ms - from) / (to - from)) * width;
  const y = (midi: number) => TOP + (high - Math.min(high, Math.max(low, midi))) * row;
  const thickness = Math.min(13, Math.max(7, row * 0.85));
  const note = looked !== null ? notes[looked] : undefined;
  const middle = note ? (Math.max(from, note.start) + Math.min(to, note.end)) / 2 : 0;
  return (
    <div class="plot melody">
      <ol class="plot-scale" aria-hidden="true">
        {heights(notes, row).map((midi) => (
          <li key={midi} style={{ top: `${y(midi)}px` }}>
            {noteName(midi)}
          </li>
        ))}
      </ol>
      <Scrubber
        label={`A voz sobre a melodia em “${line.text}”`}
        count={notes.length}
        value={looked}
        nearest={(at) => closest(notes, from + at * (to - from))}
        describe={(i) => [verdict(notes[i]!), `“${words[i]}”`, `nota ${noteName(notes[i]!.midi)}`, offText(notes[i]!), entryText(notes[i]!), KINDS[notes[i]!.kind]].filter(Boolean).join(', ')}
        onLook={look}
      >
        <div ref={plot} style={{ height: `${HEIGHT}px` }}>
          {width > 0 && (
            <svg width={width} height={HEIGHT} aria-hidden="true">
              {[...new Set(notes.map((n) => n.midi))].map((midi) => (
                <line key={midi} class="plot-line" x1={0} x2={width} y1={y(midi)} y2={y(midi)} />
              ))}
              {note && <line class="plot-hair" x1={x(middle)} x2={x(middle)} y1={0} y2={HEIGHT - WORDS + 4} />}
              {notes.map((n, i) => (
                <g key={`${n.start}/${n.midi}`} class={`note ${n.kind} ${i === looked ? 'looked' : ''}`}>
                  <rect x={x(n.start)} y={y(n.midi) - thickness / 2} width={Math.max(5, x(n.end) - x(n.start) - 2)} height={thickness} rx={4} />
                  {n.kind === 'golden' && <path d={`M${x((n.start + n.end) / 2) - 1} ${y(n.midi) - GEM}l${GEM} ${GEM}l${-GEM} ${GEM}l${-GEM} ${-GEM}z`} />}
                </g>
              ))}
              {strokes(voice, from, to).map((stroke) => (
                <polyline key={stroke[0]!.ms} class="voice-line" points={stroke.map((p) => `${x(p.ms).toFixed(1)},${y(p.note).toFixed(1)}`).join(' ')} />
              ))}
              {fitting(notes, words, x).map((i) => (
                <text key={i} class={i === looked ? 'looked' : ''} x={x((notes[i]!.start + notes[i]!.end) / 2)} y={HEIGHT - 8} text-anchor="middle">
                  {words[i]}
                </text>
              ))}
            </svg>
          )}
        </div>
        {note && (
          <Tip at={width > 0 ? x(middle) / width : 0}>
            <strong>{verdict(note)}</strong>
            <span>
              “{words[looked!]}”, nota {noteName(note.midi)}
            </span>
            {[offText(note), entryText(note), KINDS[note.kind]].map((text) => text && <span key={text}>{text}</span>)}
          </Tip>
        )}
      </Scrubber>
    </div>
  );
}

/** As alturas que ganham nome na margem: as da melodia, sem uma em cima da outra. */
function heights(notes: readonly AnalyzedNote[], row: number): number[] {
  const named: number[] = [];
  for (const midi of [...new Set(notes.map((n) => n.midi))].sort((a, b) => b - a)) {
    if (named.length === 0 || (named.at(-1)! - midi) * row >= NAME_HEIGHT) {
      named.push(midi);
    }
  }

  return named;
}

function closest(notes: readonly AnalyzedNote[], ms: number): number {
  const distance = (n: AnalyzedNote) => (ms < n.start ? n.start - ms : ms > n.end ? ms - n.end : 0);
  return notes.reduce((best, note, i) => (distance(note) < distance(notes[best]!) ? i : best), 0);
}

/** As sílabas que cabem embaixo das notas sem encostar uma na outra. As outras ficam no balão. */
function fitting(notes: readonly AnalyzedNote[], words: readonly string[], x: (ms: number) => number): number[] {
  const shown: number[] = [];
  let edge = -Infinity;
  notes.forEach((note, i) => {
    const half = (words[i]!.length * LETTER) / 2;
    const center = x((note.start + note.end) / 2);
    if (note.text !== HELD && center - half > edge) {
      shown.push(i);
      edge = center + half + 4;
    }
  });
  return shown;
}
