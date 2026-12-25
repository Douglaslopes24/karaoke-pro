import { useState } from 'preact/hooks';
import { count } from '@/format';
import { bands, bandText, type Scale } from '@/spread';
import { Scrubber, Tip } from './Scrubber';

interface SpreadChartProps {
  title: string;
  /** A tendência em palavras. */
  summary: string | null;
  values: readonly number[];
  scale: Scale;
  tolerance: number;
}

/** Quantas notas ficaram a cada distância do ponto certo: no meio, as que acertaram. */
export function SpreadChart({ title, summary, values, scale, tolerance }: SpreadChartProps) {
  const [looked, look] = useState<number | null>(null);
  const all = bands(values, scale);
  const most = Math.max(...all.map((b) => b.count));
  const tallest = all.findIndex((b) => b.count === most);
  const seen = looked !== null ? all[looked] : undefined;
  return (
    <figure class="spread">
      <figcaption>
        <h3>{title}</h3>
        {summary && <p>{summary}</p>}
      </figcaption>
      <div class="plot">
        <Scrubber
          label={`${title}: quantas notas a cada distância`}
          count={all.length}
          value={looked}
          nearest={(at) => Math.floor(at * all.length)}
          describe={(i) => `${count(all[i]!.count, 'nota', 'notas')} ${bandText(all[i]!.middle, scale)}`}
          onLook={look}
        >
          <div class="bars" style={{ '--count': all.length }}>
            {all.map((band, i) => (
              <span key={band.middle} class={`${Math.abs(band.middle) <= tolerance ? 'inside' : 'outside'} ${i === looked ? 'looked' : ''}`}>
                {i === tallest && <b>{band.count}</b>}
                {band.count > 0 && <i style={{ height: `${(band.count / most) * 100}%` }} />}
              </span>
            ))}
          </div>
          {seen && (
            <Tip at={(looked! + 0.5) / all.length}>
              <strong>{count(seen.count, 'nota', 'notas')}</strong>
              <span>{bandText(seen.middle, scale)}</span>
            </Tip>
          )}
        </Scrubber>
        <p class="plot-ends" aria-hidden="true">
          {scale.sides.map((side) => (
            <span key={side}>{side}</span>
          ))}
        </p>
      </div>
      <p class="key">
        <span class="key-inside">
          <i /> até {tolerance} {scale.unit}
        </span>
        <span class="key-outside">
          <i /> mais que isso
        </span>
      </p>
    </figure>
  );
}
