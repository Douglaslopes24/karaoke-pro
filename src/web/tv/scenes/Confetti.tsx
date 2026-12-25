import { useEffect, useRef } from 'preact/hooks';

const PIECES = 110;
const LASTS = 5200;
const INKS = ['#141013', '#f6efe2', '#f2296b', '#ffcb1f', '#3cc8f4'];

/** Papel picado dos cartazes, uma vez só. */
export function Confetti({ delay }: { delay: number }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const element = canvas.current!;
    const context = element.getContext('2d');
    if (!context || matchMedia('(prefers-reduced-motion: reduce)').matches) {
      return undefined;
    }

    const width = (element.width = element.clientWidth);
    const height = (element.height = element.clientHeight);
    const unit = width / 192;
    const pieces = Array.from({ length: PIECES }, (_, i) => ({
      x: Math.random() * width,
      y: -height * (0.05 + Math.random() * 0.7),
      fall: height * (0.34 + Math.random() * 0.26),
      sway: unit * (2 + Math.random() * 5),
      turn: Math.random() * Math.PI * 2,
      spin: 2 + Math.random() * 5,
      size: unit * (1 + Math.random() * 1.4),
      ink: INKS[i % INKS.length]!,
    }));
    const started = performance.now() + delay;
    let request = requestAnimationFrame(function step(now) {
      const seconds = (now - started) / 1000;
      context.clearRect(0, 0, width, height);
      if (seconds * 1000 < LASTS) {
        request = requestAnimationFrame(step);
      }

      if (seconds < 0) {
        return;
      }

      for (const piece of pieces) {
        const angle = piece.turn + seconds * piece.spin;
        context.save();
        context.translate(piece.x + Math.sin(angle * 0.6) * piece.sway, piece.y + piece.fall * seconds);
        context.rotate(angle * 0.5);
        // O papel gira no ar: visto de lado, fica fino.
        context.scale(1, Math.cos(angle));
        context.fillStyle = piece.ink;
        context.fillRect(-piece.size / 2, -piece.size * 0.8, piece.size, piece.size * 1.6);
        context.restore();
      }
    });
    return () => cancelAnimationFrame(request);
  }, [delay]);
  return <canvas ref={canvas} class="confetti" aria-hidden="true" />;
}
