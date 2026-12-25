import { useState } from 'preact/hooks';
import type { AnalyzedLine } from '@/protocol';
import { Scrubber, Tip } from './Scrubber';

interface VerseBarsProps {
  lines: readonly AnalyzedLine[];
  chosen: number;
  onChoose: (index: number) => void;
}

/** Uma barra por linha da letra, na ordem da música. Escolher uma abre a comparação dela embaixo. */
export function VerseBars({ lines, chosen, onChoose }: VerseBarsProps) {
  const [looked, look] = useState<number | null>(null);
  const seen = looked !== null && looked !== chosen ? lines[looked] : undefined;
  return (
    <div class="plot verse-bars">
      <ol class="plot-scale" aria-hidden="true">
        <li style={{ '--at': 1 }}>100</li>
        <li style={{ '--at': 0.5 }}>50</li>
        <li style={{ '--at': 0 }}>0</li>
      </ol>
      <Scrubber
        label="Nota de cada verso"
        count={lines.length}
        value={chosen}
        nearest={(at) => Math.floor(at * lines.length)}
        describe={(i) => `Verso ${i + 1} de ${lines.length}, nota ${Math.round(lines[i]!.score)}: ${lines[i]!.text}`}
        onLook={look}
        onPick={onChoose}
      >
        <div class="bars" style={{ '--count': lines.length }}>
          {lines.map((line, i) => (
            <span key={line.line} class={i === chosen ? 'chosen' : i === looked ? 'looked' : ''}>
              <i style={{ height: `${Math.max(1.5, line.score)}%` }} />
            </span>
          ))}
        </div>
        {seen && (
          <Tip at={(looked! + 0.5) / lines.length}>
            <strong>{Math.round(seen.score)}</strong>
            <span>{seen.text}</span>
          </Tip>
        )}
      </Scrubber>
      <p class="plot-ends" aria-hidden="true">
        <span>começo</span>
        <span>fim</span>
      </p>
    </div>
  );
}
