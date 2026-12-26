import { effect } from '@preact/signals';
import { useEffect, useRef, useState } from 'preact/hooks';
import type { StageMelody } from '@/protocol';
import { realtime } from '@/realtime';
import { onResize } from '@/resize';
import { praise } from '@/score';
import { onFrame } from '../frames';
import { type LaneInk, NotesBoard } from './board';
import { buildLane } from './pages';

export interface LaneVoice {
  /** Número da voz na nota. */
  voice: number;
  ink: LaneInk;
}

interface Props {
  melody: StageMelody;
  voices: readonly LaneVoice[];
}

/** A faixa de notas: o que é para cantar e, por cima, o que cada voz está cantando. */
export function NotesLane({ melody, voices }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const label = JSON.stringify(voices);

  useEffect(() => {
    const element = host.current!;
    const board = new NotesBoard(element, buildLane(voices.map(({ voice }) => ({ voice, notes: melody.voices[voice] ?? [] }))), voices);
    const stopMeasuring = onResize(element, () => board.layout());
    const stopDrawing = onFrame((ms) => board.draw(ms));
    const heard = realtime.topic('voice');
    const stopHearing = effect(() => {
      const state = heard.value;
      if (state?.take === melody.take) {
        board.hear(state.voices);
      }
    });
    return () => {
      stopDrawing();
      stopHearing();
      stopMeasuring();
      board.dispose();
    };
  }, [melody, label]);

  return (
    <div class="lane" aria-hidden="true">
      <div ref={host} class="lane-notes" />
      <div class="lane-praises">
        {voices.map(({ voice, ink }) => (
          <Praise key={voice} take={melody.take} voice={voice} ink={ink} />
        ))}
      </div>
    </div>
  );
}

/** O carimbo no fim de cada linha da letra. */
function Praise({ take, voice, ink }: LaneVoice & { take: number }) {
  const score = realtime.topic('score').value;
  const line = score?.take === take ? score.voices[voice]?.line : undefined;
  const key = line ? `${take}/${line.line}` : '';
  // A linha que já tinha acabado quando a tela abriu não ganha carimbo.
  const seen = useRef(key);
  const [stamp, setStamp] = useState<{ key: string; word: string } | null>(null);
  useEffect(() => {
    if (line && key !== seen.current) {
      seen.current = key;
      const word = praise(line.score);
      setStamp(word ? { key, word } : null);
    }
  }, [key]);

  return stamp && <b key={stamp.key} class={`praise ink-${ink} ${stamp.word === 'Perfeito' ? 'perfect' : ''}`}>{stamp.word}</b>;
}
