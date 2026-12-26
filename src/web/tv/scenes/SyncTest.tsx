import { useEffect, useRef } from 'preact/hooks';
import { onFrame } from '../frames';

/** As caixas estalam em cada segundo inteiro do relógio do servidor. */
const EVERY_MS = 1000;
/** Quanto a batida demora para se apagar, em partes de um segundo. */
const FLASH = 0.22;
/** O pedaço de cada volta em que a bola está amassada no chão. */
const SQUASHED = 0.05;

/** Uma bola que bate no chão junto com o estalo das caixas. Se os dois se desencontram, imagem e som estão desacertados. */
export function SyncTest() {
  const ball = useRef<HTMLSpanElement>(null);
  const floor = useRef<HTMLSpanElement>(null);
  const wave = useRef<HTMLSpanElement>(null);
  useEffect(() => {
    const [b, f, w] = [ball.current!, floor.current!, wave.current!];
    return onFrame((_, at) => {
      const turn = (((at % EVERY_MS) + EVERY_MS) % EVERY_MS) / EVERY_MS;
      const height = 4 * turn * (1 - turn);
      const flat = Math.max(0, 1 - Math.min(turn, 1 - turn) / SQUASHED) * 0.34;
      const flash = Math.max(0, 1 - turn / FLASH);
      b.style.transform = `translate3d(0, ${-46 * height}rem, 0) scale(${1 + flat * 0.6}, ${1 - flat})`;
      f.style.opacity = String(flash);
      w.style.opacity = String(flash * flash);
      w.style.transform = `scale(${0.4 + (1 - flash) * 1.6})`;
    });
  }, []);

  return (
    <main class="sync-test">
      <h1>A bola bate junto com o estalo?</h1>
      <p>Se não bate, acerte no painel do computador, em Televisão.</p>
      <div class="sync-court">
        <span class="sync-wave" ref={wave} />
        <span class="sync-ball" ref={ball} />
        <span class="sync-floor">
          <span ref={floor} />
        </span>
      </div>
    </main>
  );
}
