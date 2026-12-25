import { Mic, MicOff } from 'lucide-preact';
import { occasionText } from '@/competition';
import { names, points } from '@/format';
import { modeText } from '@/lineup';
import { stageMicrophone } from '@/microphones';
import type { Participant, QueueItem, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { UNSCORED } from '@/score';
import { countdown, useServerClock } from '@/stage';
import { Avatar, inkFor, inkGradient, Poster, PosterText, type PosterBox } from '@/ui/visuals';

const WHO = { width: 1160, height: 500, largest: 420, lines: 3, words: 14 } satisfies PosterBox;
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
  const everyone = item.singers.map((s) => s.participant);
  // No duelo um de cada vez, o segundo cartaz é só de quem ainda não cantou.
  const first = stage.turn ?? 0;
  const people = everyone.slice(first);
  const occasion = occasionText(item, realtime.topic('scoreboard').value?.competitions ?? []);
  return (
    <section class={isLeaving ? 'announce leaving' : 'announce'} style={{ background: inkGradient(inkFor(song.artist || song.title), 118) }}>
      <header>
        <span>{first > 0 ? 'Agora é a vez de' : people.length ? 'Agora no palco' : 'A próxima é'}</span>
        <i />
        <span class="ellipsis">{occasion ?? modeText(item.mode, item.duet)}</span>
      </header>
      <svg class="announce-who" viewBox={`0 0 ${WHO.width} ${WHO.height}`} preserveAspectRatio="xMinYMid" role="img" aria-label={people.length ? peopleText(people) : song.title}>
        <PosterText text={people.length ? peopleText(people) : song.title} box={WHO} align="start" />
      </svg>
      <div class="announce-song">
        <div>
          {people.length > 0 && <strong>{song.title}</strong>}
          <span>{song.artist}</span>
          {stage.turn === 0 && <p class="announce-order">{people[0]!.name} canta primeiro</p>}
          <Unscored take={stage.take} />
        </div>
        <Mark stage={stage} rival={first > 0 ? everyone[0]! : null} />
      </div>
      <aside>
        {people.length ? (
          <Faces people={people} first={first} stage={stage} />
        ) : (
          <Poster title={song.title} artist={song.artist} cover={song.cover} />
        )}
        <Countdown stage={stage} />
      </aside>
    </section>
  );
}

/** Quem vai cantar sabe antes que esta não dá nota, e por quê. */
function Unscored({ take }: { take: number }) {
  const score = realtime.topic('score').value;
  const reason = score?.take === take ? score.unscored : null;
  // Desligada de propósito, não há o que explicar.
  return reason && reason !== 'disabled' ? (
    <p class="announce-unscored">
      <MicOff /> Sem nota. {UNSCORED[reason]}
    </p>
  ) : null;
}

/** O número a bater: a nota de quem já cantou neste duelo ou a marca da casa. */
function Mark({ stage, rival }: { stage: StageState; rival: Participant | null }) {
  const score = realtime.topic('score').value;
  if (score?.take !== stage.take || score.unscored) {
    return null;
  }

  const total = rival ? score.voices[0]?.total : score.record?.total;
  return total == null ? null : (
    <p class="announce-mark">
      <span>{rival ? 'Nota a bater' : 'Recorde da casa'}</span>
      <b>{points(total)}</b>
      <span class="ellipsis">de {(rival ?? score.record!.participant).name}</span>
    </p>
  );
}

/** Os rostos, cada um com o microfone que deve pegar. Com um só ligado não há o que dizer. */
function Faces({ people, first, stage }: { people: readonly Participant[]; first: number; stage: StageState }) {
  const state = realtime.topic('microphones').value;
  const hasChoice = (state?.microphones.length ?? 0) > 1 && state?.onStage?.take === stage.take;
  const microphones = people.map((_, i) => (hasChoice ? stageMicrophone(state, first + i)?.name : undefined));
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

/** Os nomes que cabem no cartaz; os outros viram um número. */
export function peopleText(people: readonly Pick<Participant, 'name'>[]): string {
  const all = people.map((p) => p.name);
  let named = all.length <= NAMED ? all.length : NAMED - 1;
  const text = () => (named === all.length ? names(all) : `${all.slice(0, named).join(', ')} e mais ${all.length - named}`);
  while (named > 1 && text().split(/\s+/).length > WHO.words) {
    named--;
  }

  return text();
}
