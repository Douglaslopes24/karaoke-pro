import { useEffect, useRef } from 'preact/hooks';
import { inksOf } from '@/ui/visuals';

/** Distância entre os pontos da retícula, em pontos de uma tela de 1920. */
const CELL = 17;
const ANGLE = Math.PI / 7.5;

/**
 * Luz de palco impressa em retícula, como numa revista: pontos de tinta que crescem perto do chão.
 * É desenhada uma vez por música; depois só a transparência respira, sem custo.
 */
export function Backdrop({ ink }: { ink: number }) {
  const left = useRef<HTMLCanvasElement>(null);
  const right = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const [first, second] = [left.current!, right.current!];
    // Observar já desenha a primeira vez.
    const resized = new ResizeObserver(() => {
      paint(first, ink, 0.02);
      paint(second, ink, 0.98);
    });
    resized.observe(first);
    return () => resized.disconnect();
  }, [ink]);

  return (
    <div class="backdrop" aria-hidden="true">
      <canvas ref={left} />
      <canvas ref={right} class="second" />
    </div>
  );
}

/** @param center Onde fica o refletor, da esquerda (0) à direita (1). */
function paint(canvas: HTMLCanvasElement, ink: number, center: number): void {
  const width = (canvas.width = canvas.clientWidth);
  const height = (canvas.height = canvas.clientHeight);
  const context = canvas.getContext('2d');
  if (!context || width === 0) {
    return;
  }

  const gradient = context.createLinearGradient(0, 0, width, 0);
  const inks = inksOf(ink);
  inks.forEach((color, i) => gradient.addColorStop(i / (inks.length - 1), color));
  context.fillStyle = gradient;
  context.beginPath();
  const cell = (CELL * width) / 1920;
  const reach = Math.hypot(width, height) / 2;
  const cos = Math.cos(ANGLE);
  const sin = Math.sin(ANGLE);
  for (let v = -reach; v < reach; v += cell) {
    for (let u = -reach; u < reach; u += cell) {
      const x = width / 2 + u * cos - v * sin;
      const y = height / 2 + u * sin + v * cos;
      if (x < -cell || x > width + cell || y < height * 0.3 || y > height + cell) {
        continue;
      }

      const across = (x / width - center) / 0.56;
      const up = (1 - y / height) / 0.5;
      // Atrás da letra, no meio, a luz quase some.
      const aside = 1 - 0.86 * Math.exp(-(((x / width - 0.5) / 0.27) ** 2));
      const light = (1 - Math.hypot(across, up)) * aside;
      if (light > 0.02) {
        const radius = cell * 0.66 * Math.sqrt(light) * Math.min(1, light * 2.2);
        context.moveTo(x + radius, y);
        context.arc(x, y, radius, 0, Math.PI * 2);
      }
    }
  }

  context.fill();
}
