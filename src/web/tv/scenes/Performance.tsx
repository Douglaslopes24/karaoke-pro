import { useEffect, useMemo, useRef } from 'preact/hooks';
import { clock } from '@/format';
import type { LyricVoice, QueueItem, SongSheet, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { positionAt, useServerClock } from '@/stage';
import { Avatar, inkFor, Poster } from '@/ui/visuals';
import { Backdrop } from '../Backdrop';
import { CdgLayer } from '../cdg/CdgLayer';
import { onFrame } from '../frames';
import { Lyrics } from '../lyrics/Lyrics';
import { reportVideoProblem, sheet } from '../sheet';
import { Strip } from '../Strip';
import { VideoLayer } from '../video/VideoLayer';
import { nextText } from './Idle';

/** Quando a letra está na imagem, os avisos só aparecem no começo e no fim. */
const OPENING = 7000;
const ENDING = 20_000;

interface Props {
  item: QueueItem;
  stage: StageState;
}

/** A apresentação: letra, vídeo ou imagens do disco, sempre no tempo da música. */
export function Performance({ item, stage }: Props) {
  const { song } = item;
  const current = sheet.value?.songId === song.id ? sheet.value : null;
  const next = realtime.topic('queue').value?.items.find((i) => i.song.available);
  const ms = positionAt(stage, useServerClock(stage.position?.moving === true, 500));
  const isPaused = stage.phase === 'paused';
  const isOpening = ms < OPENING;
  const isEnding = stage.durationMs > ENDING * 2 && stage.durationMs - ms < ENDING;
  const hasPicture = !!current?.video || !!current?.cdg;
  const isQuiet = hasPicture && !current?.lyrics && !isOpening && !isPaused;

  return (
    <main class={`performance ${hasPicture ? 'pictured' : ''} ${isPaused ? 'paused' : ''} ${item.mode === 'duet' && item.duet !== 'together' ? 'duo' : ''}`}>
      {current?.cdg ? <CdgLayer url={current.cdg} /> : <Backdrop ink={inkFor(song.artist || song.title)} />}
      {current?.video && <VideoLayer url={current.video.url} gapMs={current.video.gapMs} onProblem={(message) => reportVideoProblem(stage.take, message)} />}
      {hasPicture && <div class={current?.lyrics ? 'scrim low' : isQuiet ? 'scrim gone' : 'scrim'} />}

      <div class="safe">
        <Program item={item} isQuiet={isQuiet} />
        {current?.lyrics ? <Words item={item} current={current} isLow={!!current.video} /> : current && !hasPicture && <Untold item={item} hasImage={song.lyrics === 'embedded'} problem={current.videoProblem} />}
      </div>
      <Progress durationMs={stage.durationMs} />

      {isPaused ? (
        <Strip place="center" label="Pausa">
          {clock(ms)} de {clock(stage.durationMs)}
        </Strip>
      ) : (
        isEnding &&
        next && (
          <Strip place="bottom" label="A seguir">
            {nextText(next)}
          </Strip>
        )
      )}
    </main>
  );
}

function Program({ item, isQuiet }: { item: QueueItem; isQuiet: boolean }) {
  return (
    <header class={isQuiet ? 'program quiet' : 'program'}>
      <div class="program-song">
        <strong class="ellipsis">{item.song.title}</strong>
        <span>{item.song.artist}</span>
      </div>
      <ul class="program-singers">
        {item.singers.slice(0, 6).map(({ participant }, i) => (
          <li key={participant.id} class={`voice-${voiceOf(item, i)}`}>
            <Avatar person={participant} />
            {item.singers.length < 4 && <strong>{participant.name}</strong>}
          </li>
        ))}
      </ul>
    </header>
  );
}

function Words({ item, current, isLow }: { item: QueueItem; current: SongSheet; isLow: boolean }) {
  const size = realtime.topic('screen').value?.lyricsSize ?? 100;
  const { lines, kind } = current.lyrics!;
  const wholeLines = kind === 'line';
  const [first, second] = item.singers.map((s) => s.participant.name);
  const halves = useMemo(
    () => (current.split ? (['second', 'first'] as const).map((other) => lines.filter((line) => line.voice !== other)) : null),
    [lines, current.split],
  );

  if (halves) {
    // Partes diferentes ao mesmo tempo: cada voz tem a sua faixa, uma em cima da outra.
    return (
      <div class="words halves">
        {halves.map((half, i) => (
          <div key={i} class={`half voice-${i === 0 ? 'first' : 'second'}`}>
            <span class="half-name">{item.mode === 'duet' ? ((i === 0 ? first : second) ?? `Voz ${i + 1}`) : `Voz ${i + 1}`}</span>
            <Lyrics lines={half} wholeLines={wholeLines} names={{}} compact size={size} />
          </div>
        ))}
      </div>
    );
  }

  const takesTurns = item.mode === 'duet' && item.duet !== 'together' && lines.some((line) => line.voice === 'second');
  const names: Partial<Record<LyricVoice, string>> = takesTurns ? { first: first ?? 'Voz 1', second: second ?? 'Voz 2', both: 'Juntos' } : {};
  return (
    <div class={isLow ? 'words low' : 'words'}>
      <Lyrics lines={lines} wholeLines={wholeLines} names={names} compact={isLow} size={size} />
    </div>
  );
}

/** Música sem letra para mostrar: fica o cartaz dela. */
function Untold({ item, hasImage, problem }: { item: QueueItem; hasImage: boolean; problem: string | null }) {
  const { title, artist, cover } = item.song;
  return (
    <div class="untold">
      <Poster title={title} artist={artist} cover={cover} />
      <p>{problem ?? (hasImage ? 'O vídeo está sendo preparado.' : 'Esta música não tem letra na tela.')}</p>
    </div>
  );
}

function Progress({ durationMs }: { durationMs: number }) {
  const bar = useRef<HTMLSpanElement>(null);
  useEffect(() => {
    const element = bar.current!;
    let shown = -1;
    return onFrame((ms) => {
      const done = durationMs > 0 ? Math.min(1, ms / durationMs) : 0;
      // Menos de um ponto da tela não se vê.
      if (Math.abs(done - shown) * innerWidth >= 1) {
        shown = done;
        element.style.transform = `scaleX(${done})`;
      }
    });
  }, [durationMs]);
  return (
    <div class="progress">
      <span ref={bar} />
    </div>
  );
}

function voiceOf(item: QueueItem, index: number): LyricVoice {
  if (item.mode !== 'duet') {
    return 'any';
  }

  return item.duet === 'together' ? 'both' : index === 0 ? 'first' : 'second';
}
