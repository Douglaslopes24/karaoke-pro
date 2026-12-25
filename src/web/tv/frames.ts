import { positionAt } from '@/stage';
import { realtime } from '@/realtime';

/** @param ms Ponto da música que estará soando quando o quadro aparecer. */
type Draw = (ms: number) => void;

const drawers = new Set<Draw>();
let request = 0;
let last = 0;

/** Tempo entre dois quadros desta tela. O que é desenhado agora só aparece no próximo. */
let refresh = 1000 / 60;

/** Ponto da música num instante do relógio do navegador, já contando o atraso da imagem. */
export function songAt(shownAt: number): number {
  const lag = realtime.topic('screen').peek()?.pictureLagMs ?? 0;
  return positionAt(realtime.topic('stage').peek(), realtime.toServer(shownAt + lag));
}

export function refreshInterval(): number {
  return refresh;
}

/**
 * Chama <c>draw</c> a cada quadro da tela. Um laço só serve letra, vídeo e barra de progresso.
 * O Preact cancela os efeitos depois da pintura: <c>draw</c> ainda pode rodar uma vez com a cena já
 * desmontada, então deve guardar os elementos que usa em vez de ler a "ref" na hora.
 */
export function onFrame(draw: Draw): () => void {
  drawers.add(draw);
  request ||= requestAnimationFrame(step);
  return () => {
    drawers.delete(draw);
  };
}

function step(time: number): void {
  const elapsed = time - last;
  last = time;
  if (elapsed > 3 && elapsed < 45) {
    refresh += (elapsed - refresh) * 0.05;
  }

  const ms = songAt(time + refresh);
  drawers.forEach((draw) => draw(ms));
  request = drawers.size > 0 ? requestAnimationFrame(step) : 0;
}
