import { useEffect, useRef } from 'preact/hooks';
import type { LyricLine, LyricVoice } from '@/protocol';
import { onResize } from '@/resize';
import { onFrame } from '../frames';
import { stats } from '../stats';
import { LyricsBoard } from './board';

interface Props {
  lines: readonly LyricLine[];
  wholeLines: boolean;
  names: Partial<Record<LyricVoice, string>>;
  compact?: boolean;
  /** Tamanho escolhido no painel, em porcento. */
  size: number;
}

const FONTS = ['780 40px "Archivo Variable"', '900 40px "Big Shoulders Display Variable"'];

export function Lyrics({ lines, wholeLines, names, compact = false, size }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const label = JSON.stringify(names);

  useEffect(() => {
    let stop = () => {};
    let isGone = false;
    const text = lines.flatMap((line) => line.syllables.map((s) => s[2])).join('');
    // Medir com a fonte provisória deixaria a tinta fora do lugar.
    void Promise.allSettled(FONTS.map((font) => document.fonts.load(font, text))).then(() => {
      if (isGone || !host.current) {
        return;
      }

      const board = new LyricsBoard(host.current, { lines, wholeLines, names, compact });
      const stopMeasuring = onResize(host.current, () => board.layout());
      const stopDrawing = onFrame((ms) => {
        board.draw(ms);
        stats.line = board.focus;
      });
      stop = () => {
        stopDrawing();
        stopMeasuring();
        board.dispose();
      };
    });
    return () => {
      isGone = true;
      stop();
    };
  }, [lines, wholeLines, label, compact, size]);

  return <div ref={host} class={`lyrics ${compact ? 'compact' : ''} ${wholeLines ? 'whole' : ''}`} style={{ '--size': size / 100 }} aria-hidden="true" />;
}
