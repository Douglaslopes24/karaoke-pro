import { useState } from 'preact/hooks';
import { ago, points } from '@/format';
import type { PersonMark } from '@/protocol';
import { Scrubber, Tip } from './Scrubber';
import { useWidth } from './size';

const HEIGHT = 168;
const TOP = 26;
const BOTTOM = 10;
/** Raio de um ponto, e a folga da borda para ele caber inteiro. */
const DOT = 4.5;
const EDGE = 10;
/** Mais perto que isto, os pontos encostariam: ficam só a linha e os que dizem algo. */
const ROOM_FOR_DOTS = 14;
/** Largura de um "100,0" em cima do ponto. */
const LABEL = 44;
/** A escala anda de vinte em vinte e sempre chega a cem. */
const STEP = 20;

/** As últimas notas de alguém, na ordem em que foram cantadas. */
export function ScoreLine({ marks }: { marks: readonly PersonMark[] }) {
  const [plot, width] = useWidth<HTMLDivElement>();
  const [looked, look] = useState<number | null>(null);
  const low = Math.max(0, Math.min(100 - 2 * STEP, Math.floor(Math.min(...marks.map((m) => m.total)) / STEP) * STEP));
  const between = marks.length > 1 ? (width - 2 * EDGE) / (marks.length - 1) : 0;
  const x = (index: number) => EDGE + index * between;
  const y = (total: number) => TOP + ((100 - total) / (100 - low)) * (HEIGHT - TOP - BOTTOM);
  const best = marks.reduce((top, m, i) => (m.total > marks[top]!.total ? i : top), 0);
  const last = marks.length - 1;
  // O número fica em cima do ponto, sem sair do gráfico.
  const labelAt = (index: number) => Math.min(width - LABEL / 2, Math.max(LABEL / 2, x(index)));
  // A maior e a última levam o número; se ficarem uma em cima da outra, só a maior.
  const named = Math.abs(labelAt(best) - labelAt(last)) > LABEL ? [best, last] : [best];
  const mark = looked !== null ? marks[looked] : undefined;
  return (
    <div class="plot score-line voice-1">
      <ol class="plot-scale" aria-hidden="true">
        {[low, (low + 100) / 2, 100].map((value) => (
          <li key={value} style={{ top: `${y(value)}px` }}>
            {value}
          </li>
        ))}
      </ol>
      <Scrubber
        label="Últimas notas, da mais antiga para a mais nova"
        count={marks.length}
        value={looked}
        nearest={(at) => Math.round((at * width - EDGE) / between)}
        describe={(i) => `${points(marks[i]!.total)} em ${marks[i]!.song.title}, ${ago(marks[i]!.sungAt)}`}
        onLook={look}
      >
        <div ref={plot} style={{ height: `${HEIGHT}px` }}>
          {width > 0 && (
            <svg width={width} height={HEIGHT} aria-hidden="true">
              {[low, (low + 100) / 2, 100].map((value) => (
                <line key={value} class="plot-line" x1={0} x2={width} y1={y(value)} y2={y(value)} />
              ))}
              {mark && <line class="plot-hair" x1={x(looked!)} x2={x(looked!)} y1={TOP - 10} y2={HEIGHT} />}
              <polyline class="score-trend" points={marks.map((m, i) => `${x(i).toFixed(1)},${y(m.total).toFixed(1)}`).join(' ')} />
              {marks.map((m, i) => (between >= ROOM_FOR_DOTS || named.includes(i) || i === looked) && <circle key={m.performanceId} class="score-dot" cx={x(i)} cy={y(m.total)} r={i === looked ? DOT + 1.5 : DOT} />)}
              {looked === null &&
                named.map((i) => (
                  <text key={i} x={labelAt(i)} y={y(marks[i]!.total) - 11} text-anchor="middle">
                    {points(marks[i]!.total)}
                  </text>
                ))}
            </svg>
          )}
        </div>
        {mark && (
          <Tip at={width > 0 ? x(looked!) / width : 0}>
            <strong>{points(mark.total)}</strong>
            <span>{mark.song.title}</span>
            <span>{[ago(mark.sungAt), mark.isRecord && 'recorde da casa'].filter(Boolean).join(' · ')}</span>
          </Tip>
        )}
      </Scrubber>
      <p class="plot-ends" aria-hidden="true">
        <span>mais antiga</span>
        <span>mais nova</span>
      </p>
    </div>
  );
}
