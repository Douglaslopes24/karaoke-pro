import { Mic } from 'lucide-preact';
import { names } from '@/format';
import { modeText } from '@/lineup';
import { stageMicrophone } from '@/microphones';
import type { Participant, QueueItem, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { countdown, useServerClock } from '@/stage';
import { Avatar, inkFor, inkGradient, Poster, PosterText, type PosterBox } from '@/ui/visuals';

const WHO: PosterBox = { width: 1160, height: 500, largest: 420, lines: 3 };
/** Mais gente que isto não cabe no cartaz com letra grande. */
const NAMED = 4;

interface Props {
  item: QueueItem;
  stage: StageState;
  isLeaving: boolean;
}

/** O cartaz de quem sobe ao palco, do tamanho da televisão. */
export function Announce({ item, stage, isLeaving }: Props) {
  const { song } = item;
  const people = item.singers.map((s) => s.participant);
  return (
    <section class={isLeaving ? 'announce leaving' : 'announce'} style={{ background: inkGradient(inkFor(song.artist || song.title), 118) }}>
      <header>
        <span>{people.length ? 'Agora no palco' : 'A próxima é'}</span>
        <i />
        <span>{modeText(item.mode, item.duet)}</span>
      </header>
      <svg class="announce-who" viewBox={`0 0 ${WHO.width} ${WHO.height}`} preserveAspectRatio="xMinYMid" role="img" aria-label={people.length ? peopleText(people) : song.title}>
        <PosterText text={people.length ? peopleText(people) : song.title} box={WHO} align="start" />
      </svg>
      <div class="announce-song">
        {people.length > 0 && <strong>{song.title}</strong>}
        <span>{song.artist}</span>
      </div>
      <aside>
        {people.length ? (
          <Faces people={people} stage={stage} />
        ) : (
          <Poster title={song.title} artist={song.artist} cover={song.cover} />
        )}
        <Countdown stage={stage} />
      </aside>
    </section>
  );
}

/** Os rostos, cada um com o microfone que deve pegar. Com um só ligado não há o que dizer. */
function Faces({ people, stage }: { people: readonly Participant[]; stage: StageState }) {
  const state = realtime.topic('microphones').value;
  const hasChoice = (state?.microphones.length ?? 0) > 1 && state?.onStage?.take === stage.take;
  const microphones = people.map((_, i) => (hasChoice ? stageMicrophone(state, i)?.name : undefined));
  const isShared = microphones.length > 1 && microphones.every((name) => name === microphones[0]);
  return (
    <div class={`announce-faces of-${Math.min(people.length, NAMED)}`}>
      {people.slice(0, NAMED).map((person, i) => (
        <figure key={person.id} aria-label={microphones[i] ? `${person.name} com ${microphones[i]}` : person.name}>
          <Avatar person={person} />
          {!isShared && microphones[i] && <Pick name={microphones[i]} />}
        </figure>
      ))}
      {isShared && microphones[0] && <Pick name={microphones[0]} />}
    </div>
  );
}

function Pick({ name }: { name: string }) {
  return (
    <figcaption class="announce-pick">
      <Mic /> <span class="ellipsis">{name}</span>
    </figcaption>
  );
}

function Countdown({ stage }: { stage: StageState }) {
  const now = useServerClock(stage.continuesAt !== null, 100);
  if (stage.continuesAt === null && stage.phase === 'announcing') {
    return <p class="announce-status">Aperte ▶ no controle para começar</p>;
  }

  const seconds = countdown(stage, now);
  if (seconds > 0) {
    return (
      <p class="announce-status">
        começa em <b key={seconds}>{seconds}</b>
      </p>
    );
  }

  return (
    <p class="announce-status">
      {stage.preparing !== null ? (
        <>
          preparando o vídeo <b class="percent">{stage.preparing}%</b>
        </>
      ) : stage.loading ? (
        'abrindo a música…'
      ) : (
        'valendo!'
      )}
    </p>
  );
}

function peopleText(people: readonly Participant[]): string {
  const all = people.map((p) => p.name);
  return all.length <= NAMED ? names(all) : `${all.slice(0, NAMED - 1).join(', ')} e mais ${all.length - NAMED + 1}`;
}
