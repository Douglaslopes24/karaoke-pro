import { useEffect, useState } from 'preact/hooks';
import type { Participant, StageState } from './protocol';
import { realtime } from './realtime';

/** Ponto da música neste instante, em milissegundos. */
export function positionAt(stage: Pick<StageState, 'position' | 'durationMs'> | undefined, serverNow: number): number {
  const position = stage?.position;
  if (!position) {
    return 0;
  }

  const ms = position.ms + (position.moving ? serverNow - position.at : 0);
  return Math.max(0, stage.durationMs > 0 ? Math.min(ms, stage.durationMs) : ms);
}

/** Segundos inteiros que faltam para a contagem acabar. */
export function countdown(stage: Pick<StageState, 'continuesAt'>, serverNow: number): number {
  return stage.continuesAt === null ? 0 : Math.max(0, Math.ceil((stage.continuesAt - serverNow) / 1000));
}

/** Redesenha de tempos em tempos enquanto algo está andando. Devolve a hora do servidor. */
export function useServerClock(running: boolean, every = 200): number {
  const [, redraw] = useState(0);
  useEffect(() => {
    if (!running) {
      return;
    }

    const timer = setInterval(() => document.visibilityState === 'visible' && redraw((n) => n + 1), every);
    return () => clearInterval(timer);
  }, [running, every]);
  return realtime.serverNow();
}

/** De quem é a vez, no duelo um de cada vez. */
export function onTurn(stage: StageState): Participant | null {
  return stage.turn === null ? null : (stage.item?.singers[stage.turn]?.participant ?? null);
}
