import { useEffect, useRef } from 'preact/hooks';
import type { LyricLine, LyricVoice } from '@/protocol';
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
    let board: LyricsBoard | null = null;
    let stop = () => {};
    let isGone = false;
    const layout = () => board?.layout();
    const resized = new ResizeObserver(layout);
    const text = lines.flatMap((line) => line.syllables.map((s) => s[2])).join('');
    // Medir com a fonte provisória deixaria a tinta fora do lugar.
    void Promise.allSettled(FONTS.map((font) => document.fonts.load(font, text))).then(() => {
      if (isGone || !host.current) {
        return;
      }

      const own = new LyricsBoard(host.current, { lines, wholeLines, names, compact });
      board = own;
      resized.observe(host.current);
      stop = onFrame((ms) => {
        own.draw(ms);
        stats.line = own.focus;
      });
    });
    return () => {
      isGone = true;
      stop();
      resized.disconnect();
      board?.dispose();
    };
  }, [lines, wholeLines, label, compact, size]);

  return <div ref={host} class={`lyrics ${compact ? 'compact' : ''} ${wholeLines ? 'whole' : ''}`} style={{ '--size': size / 100 }} aria-hidden="true" />;
}
