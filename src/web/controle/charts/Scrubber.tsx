import type { ComponentChildren } from 'preact';
import { useRef } from 'preact/hooks';

interface ScrubberProps {
  label: string;
  count: number;
  value: number | null;
  /** A marca mais próxima de um ponto, contado de 0 a 1 da esquerda para a direita. */
  nearest: (at: number) => number;
  /** O que a marca diz, para quem não vê o gráfico. */
  describe: (index: number) => string;
  /** Só olhar: o mouse passou por cima dela, ou saiu do gráfico. */
  onLook: (index: number | null) => void;
  /** Escolher de vez, com um toque, um clique ou as setas. Sem isto, escolher é olhar. */
  onPick?: (index: number) => void;
  children: ComponentChildren;
}

const STEPS: Partial<Record<string, number>> = { ArrowLeft: -1, ArrowDown: -1, ArrowRight: 1, ArrowUp: 1, Home: -Infinity, End: Infinity };

/** A área de um gráfico. Acha a marca mais próxima do dedo, do mouse ou das setas: ninguém precisa de pontaria. */
export function Scrubber({ label, count, value, nearest, describe, onLook, onPick, children }: ScrubberProps) {
  const isHeld = useRef(false);
  const pick = onPick ?? onLook;
  const inside = (index: number) => Math.min(count - 1, Math.max(0, index));
  const under = (event: PointerEvent & { currentTarget: HTMLElement }) => {
    const box = event.currentTarget.getBoundingClientRect();
    return inside(nearest((event.clientX - box.left) / box.width));
  };
  const release = () => {
    isHeld.current = false;
  };
  return (
    <div
      class="scrubber"
      role="slider"
      tabIndex={0}
      aria-label={label}
      aria-valuemin={1}
      aria-valuemax={count}
      aria-valuenow={(value ?? 0) + 1}
      aria-valuetext={describe(value ?? 0)}
      onPointerDown={(event) => {
        if (event.button === 0) {
          isHeld.current = true;
          event.currentTarget.setPointerCapture(event.pointerId);
          pick(under(event));
        }
      }}
      onPointerMove={(event) => {
        if (isHeld.current) {
          pick(under(event));
        } else if (event.pointerType === 'mouse') {
          onLook(under(event));
        }
      }}
      onPointerUp={release}
      onPointerCancel={release}
      onPointerLeave={(event) => event.pointerType === 'mouse' && onLook(null)}
      onFocus={(event) => !isHeld.current && event.currentTarget.matches(':focus-visible') && !onPick && onLook(value ?? 0)}
      onBlur={() => onLook(null)}
      onKeyDown={(event) => {
        const step = STEPS[event.key];
        if (step !== undefined) {
          event.preventDefault();
          pick(inside((value ?? 0) + step));
        }
      }}
    >
      {children}
    </div>
  );
}

/** Balão preso ao alto do gráfico, na direção da marca: assim o dedo não o cobre, e ele nunca sai pelos lados. */
export function Tip({ at, children }: { at: number; children: ComponentChildren }) {
  return (
    <div class="tip" style={{ '--at': Math.min(1, Math.max(0, at)).toFixed(4) }} aria-hidden="true">
      {children}
    </div>
  );
}
