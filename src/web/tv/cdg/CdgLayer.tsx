import { useEffect, useRef, useState } from 'preact/hooks';
import { onFrame } from '../frames';
import { CdgPlayer, HEIGHT, WIDTH } from './player';

/** Ampliações: a primeira arredonda os cantos das letras; a segunda só aumenta, para a tela não borrar. */
const SOFT = 2;
const SHARP = 2;

/** As imagens de um disco de karaokê (CD+G), com a moldura estendida até as bordas da televisão. */
export function CdgLayer({ url }: { url: string }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  const [border, setBorder] = useState('#000');
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const abort = new AbortController();
    const screen = canvas.current!.getContext('2d', { alpha: false })!;
    let stop = () => {};
    void (async () => {
      try {
        const response = await fetch(url, { signal: abort.signal });
        if (!response.ok) {
          throw new Error(String(response.status));
        }

        const player = new CdgPlayer(new Uint8Array(await response.arrayBuffer()));
        if (abort.signal.aborted) {
          return;
        }

        const small = document.createElement('canvas');
        small.width = WIDTH * SOFT;
        small.height = HEIGHT * SOFT;
        const drawing = small.getContext('2d', { alpha: false })!;
        const image = drawing.createImageData(small.width, small.height);
        const pixels = new Uint32Array(image.data.buffer);
        stop = onFrame((ms) => {
          if (!player.seek(ms)) {
            return;
          }

          player.drawDoubled(pixels);
          drawing.putImageData(image, 0, 0);
          screen.imageSmoothingEnabled = false;
          screen.drawImage(small, 0, 0, screen.canvas.width, screen.canvas.height);
          setBorder(player.borderColor);
        });
      } catch {
        if (!abort.signal.aborted) {
          setFailed(true);
        }
      }
    })();
    return () => {
      abort.abort();
      stop();
    };
  }, [url]);

  return (
    <div class="cdg" style={{ background: border }}>
      <canvas ref={canvas} width={WIDTH * SOFT * SHARP} height={HEIGHT * SOFT * SHARP} />
      {failed && <p class="layer-problem">As imagens desta música não abriram.</p>}
    </div>
  );
}
