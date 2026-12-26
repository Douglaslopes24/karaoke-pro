import { useEffect, useState } from 'preact/hooks';
import { signal } from '@preact/signals';
import { CircleStop, Pause, Play, RotateCcw, SkipForward } from 'lucide-preact';
import { api } from '@/api';
import { clock, count } from '@/format';
import type { QueueItem, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { match, navigate } from '@/router';
import { isOperator } from '@/session';
import { countdown, onTurn, positionAt, useServerClock } from '@/stage';
import { confirm, run, Sheet, Slider, toast } from '@/ui/controls';
import { PlacePicker } from '@/ui/mixer';
import { Avatar, Poster } from '@/ui/visuals';
import { lineupText } from '@/lineup';
import { silentMicrophone } from '@/microphones';
import { wide } from '../state';
import { StageScore, stageScore, stageTotals } from './StageScore';
import { GuideVolume, MusicVolume, VoiceVolume } from './Volume';

const stageTopic = realtime.topic('stage');
const queueTopic = realtime.topic('queue');
const soundTopic = realtime.topic('sound');
const microphonesTopic = realtime.topic('microphones');

realtime.on('song-failed', (data) => {
  const { title, message } = data as { title: string; message: string };
  toast(`${title} não tocou. ${message}`, true);
});

const sheetOpen = signal(false);

const command = (name: string, body?: unknown) => run(() => api.post(`/api/stage/${name}`, body));

/** Tira do cartaz de quem está no palco: o que toca, o tempo e os comandos. */
export function Deck() {
  const stage = stageTopic.value;
  const next = queueTopic.value?.items.find((item) => item.song.available);
  const item = stage?.item ?? next;
  const now = useServerClock(stage?.position?.moving === true || !!stage?.continuesAt);
  if (!stage || !item) {
    return null;
  }

  const silent = silentMicrophone(microphonesTopic.value);
  const problem = soundTopic.value?.problem ?? (silent && `${silent.name} sem som: ${silent.problem}`);
  return (
    <section class={wide.value ? 'deck wide' : 'deck'} aria-label="No palco">
      {problem && (
        <p class="deck-problem" role="alert">
          {problem}
        </p>
      )}
      <button type="button" class="deck-song" aria-label="Abrir os controles do palco" onClick={() => (sheetOpen.value = true)}>
        <span class="deck-cover">
          <Poster title={item.song.title} artist={item.song.artist} cover={item.song.cover} />
        </span>
        <span class="deck-text">
          <span class="deck-label">{[label(stage, now), stage.phase !== 'announcing' && stageTotals(stage)].filter(Boolean).join(' · ')}</span>
          <strong class="ellipsis">{item.song.title}</strong>
          <span class="ellipsis">{lineupText(item.singers.map((s) => s.participant), item.mode, item.duet)}</span>
        </span>
      </button>
      {isOperator.value && <Transport stage={stage} compact={!wide.value} />}
      {wide.value ? (
        <>
          {stage.position ? <Progress stage={stage} now={now} /> : stage.phase === 'results' ? <SeeResult stage={stage} /> : <QueueSummary />}
          {isOperator.value && <MusicVolume />}
        </>
      ) : (
        <span class="deck-line" style={{ transform: `scaleX(${fraction(stage, now)})` }} />
      )}
      {sheetOpen.value && <StageSheet stage={stage} item={item} now={now} />}
    </section>
  );
}

function label(stage: StageState, now: number): string {
  const singer = onTurn(stage);
  switch (stage.phase) {
    case 'idle':
      return isOperator.value ? 'A seguir' : 'A seguir, assim que alguém começar';
    case 'announcing':
      if (stage.continuesAt === null) {
        return 'Chamando ao palco';
      }

      if (countdown(stage, now) > 0) {
        return `${singer && stage.turn! > 0 ? `Vez de ${singer.name}` : 'Começa'} em ${countdown(stage, now)}`;
      }

      return stage.preparing !== null ? `Preparando o vídeo · ${stage.preparing}%` : 'Começando…';
    case 'playing':
      return singer ? `Vez de ${singer.name}` : 'No palco';
    case 'paused':
      return 'Em pausa';
    case 'results':
      return 'Resultado';
  }
}

function fraction(stage: StageState, now: number): number {
  return stage.durationMs > 0 ? positionAt(stage, now) / stage.durationMs : 0;
}

function Transport({ stage, compact }: { stage: StageState; compact: boolean }) {
  const inSong = stage.phase === 'playing' || stage.phase === 'paused';
  const counting = stage.continuesAt !== null;
  const running = stage.phase === 'playing';
  const main = running ? (
    <button type="button" class="play" aria-label="Pausar" onClick={() => void command('pause')}>
      <Pause size={26} fill="currentColor" />
    </button>
  ) : (
    <button type="button" class="play" aria-label={stage.phase === 'paused' ? 'Continuar' : stage.phase === 'results' ? 'Chamar a próxima' : 'Começar'} onClick={() => void command('play')}>
      <Play size={26} fill="currentColor" />
    </button>
  );
  if (compact) {
    return <span class="transport">{main}</span>;
  }

  return (
    <span class="transport">
      {counting ? (
        <button type="button" class="deck-button" aria-label={stage.phase === 'results' ? 'Deixar o resultado na televisão' : 'Segurar a contagem'} onClick={() => void command('pause')}>
          <Pause size={22} />
        </button>
      ) : (
        <button type="button" class="deck-button" aria-label="Recomeçar a música" disabled={!inSong} onClick={() => void command('restart')}>
          <RotateCcw size={22} />
        </button>
      )}
      {main}
      <button type="button" class="deck-button" aria-label="Pular para a próxima" disabled={stage.phase === 'idle'} onClick={() => void command('skip', { take: stage.take })}>
        <SkipForward size={22} />
      </button>
    </span>
  );
}

/** Barra do tempo. Enquanto o dedo está nela, mostra o ponto escolhido; a música só pula ao soltar. */
function Progress({ stage, now }: { stage: StageState; now: number }) {
  const [chosen, setChosen] = useState<{ ms: number; sent: boolean } | null>(null);
  useEffect(() => {
    if (!chosen?.sent) {
      return;
    }

    // Espera a música chegar lá; se não chegar, volta a mostrar a verdade.
    const timer = setTimeout(() => setChosen(null), 2500);
    return () => clearTimeout(timer);
  }, [chosen]);
  useEffect(() => {
    if (chosen?.sent) {
      setChosen(null);
    }
  }, [stage.position]);

  const ms = chosen?.ms ?? positionAt(stage, now);
  return (
    <span class="progress">
      <span class="numbers">{clock(ms)}</span>
      <Slider
        label="Ponto da música"
        value={ms}
        max={Math.max(1, stage.durationMs)}
        step={1000}
        disabled={!isOperator.value}
        text={clock(ms)}
        onInput={(value) => setChosen({ ms: value, sent: false })}
        onChange={(value) => {
          setChosen({ ms: value, sent: true });
          void command('seek', { positionMs: value });
        }}
      />
      <span class="numbers">{clock(stage.durationMs)}</span>
    </span>
  );
}

function QueueSummary() {
  const queue = queueTopic.value;
  const items = queue?.items.length ?? 0;
  return <span class="deck-summary">{items > 0 && `${count(items, 'música', 'músicas')} na fila, ${Math.max(1, Math.round(queue!.durationMs / 60000))} min`}</span>;
}

function SeeResult({ stage }: { stage: StageState }) {
  const result = stageScore(stage)?.result;
  return (
    <span class="deck-summary">
      {result && !match(`/placar/${result.id}`) && (
        <button type="button" class="button small" onClick={() => navigate(`/placar/${result.id}`)}>
          Ver o resultado
        </button>
      )}
    </span>
  );
}

/** O palco inteiro numa folha: no celular é aqui que ficam os comandos. */
function StageSheet({ stage, item, now }: { stage: StageState; item: QueueItem; now: number }) {
  const voices = microphonesTopic.value?.microphones.filter((m) => m.monitor) ?? [];
  const close = () => {
    sheetOpen.value = false;
  };
  const stop = async () => {
    if (await confirm('Parar a festa?', `${item.song.title} volta a ser a primeira da fila e nada toca até alguém começar de novo.`, 'Parar')) {
      await command('stop');
      close();
    }
  };
  return (
    <Sheet title={label(stage, now)} class="stage-sheet" onClose={close}>
      <div class="song-head">
        <Poster title={item.song.title} artist={item.song.artist} cover={item.song.cover} />
        <div>
          <h3>{item.song.title}</h3>
          <p>{item.song.artist}</p>
          <p class="stage-people">
            {item.singers.slice(0, 4).map(({ participant }) => (
              <Avatar key={participant.id} person={participant} size={28} />
            ))}
            <span>{lineupText(item.singers.map((s) => s.participant), item.mode, item.duet)}</span>
          </p>
        </div>
      </div>
      {stage.position && <Progress stage={stage} now={now} />}
      <StageScore stage={stage} item={item} onLeave={close} />
      {isOperator.value && (
        <>
          <Transport stage={stage} compact={false} />
          <div class="stage-volumes">
            <div>
              <span class="hint">Música</span>
              <MusicVolume />
            </div>
            {item.song.media === 'midi' && (
              <div>
                <span class="hint">Melodia guia</span>
                <GuideVolume />
              </div>
            )}
            {voices.map((m) => (
              <div key={m.id}>
                <span class="hint">Voz no {m.name}</span>
                <VoiceVolume microphone={m} />
              </div>
            ))}
            {voices.length > 0 && (
              <div>
                <span class="hint">Lugar das vozes</span>
                <PlacePicker />
              </div>
            )}
          </div>
          {stage.phase !== 'idle' && (
            <button type="button" class="button small quiet" onClick={() => void stop()}>
              <CircleStop size={18} /> Parar a festa
            </button>
          )}
        </>
      )}
    </Sheet>
  );
}
