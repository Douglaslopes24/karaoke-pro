import type { ComponentChildren } from 'preact';
import { useEffect, useState } from 'preact/hooks';
import { isBye, progressText, roundName } from '@/competition';
import { count, names, points } from '@/format';
import { useFresh } from '@/fresh';
import type { Competition, Match, Participant, Ranking } from '@/protocol';
import { realtime } from '@/realtime';
import { Avatar } from '@/ui/visuals';

/** O placar da festa de agora, pela maior nota de cada um. */
export const NIGHT = '/api/ranking?period=night&by=best&as=tv';

/** Tempo de cada cartaz na parede. */
const EACH = 14_000;
/** Por quanto tempo o fim de uma competição ainda é novidade. */
const NEWS = 10 * 60_000;
/** O que cabe num cartaz com letra que se lê do sofá. */
const MOST_ROWS = 6;
const MOST_MATCHES = 4;

interface Board {
  title: string;
  detail: string | null;
  content: ComponentChildren;
}

/** Os cartazes ao lado do convite: o placar da noite e as competições, um colado por cima do outro. */
export function Boards() {
  const scoreboard = realtime.topic('scoreboard').value;
  const { data: night } = useFresh<Ranking>(NIGHT, scoreboard?.version);
  const [turn, setTurn] = useState(0);
  const competitions = (scoreboard?.competitions ?? []).filter((c) => isCurrent(c, night));
  // Quem acabou de vencer uma competição é a primeira notícia.
  const news = competitions.filter((c) => c.endedAt !== null && realtime.serverNow() - Date.parse(c.endedAt) < NEWS);
  const boards = [
    ...news.map(competitionBoard),
    ...(night && night.singers.length > 0 ? [nightBoard(night)] : []),
    ...competitions.filter((c) => !news.includes(c)).map(competitionBoard),
  ];
  const hasMany = boards.length > 1;
  useEffect(() => {
    const timer = hasMany ? setInterval(() => setTurn((n) => n + 1), EACH) : undefined;
    return () => clearInterval(timer);
  }, [hasMany]);
  if (boards.length === 0) {
    return null;
  }

  // O de antes continua na parede enquanto o novo é colado.
  const shown = hasMany && turn > 0 ? [turn - 1, turn] : [turn];
  return (
    <div class="boards">
      {shown.map((n) => {
        const { title, detail, content } = boards[n % boards.length]!;
        return (
          <section key={n} class={n === turn ? 'board' : 'board under'} aria-hidden={n !== turn}>
            <header>
              <h2>{title}</h2>
              {detail && <p>{detail}</p>}
            </header>
            {content}
          </section>
        );
      })}
    </div>
  );
}

/** A que acabou fica na parede até o fim desta festa. */
function isCurrent({ endedAt }: Competition, night: Ranking | null): boolean {
  return endedAt === null || (night?.since != null && Date.parse(endedAt) >= Date.parse(night.since));
}

function nightBoard({ singers }: Ranking): Board {
  return {
    title: 'Placar da noite',
    detail: null,
    content: (
      <ol class="board-rows">
        {singers.slice(0, MOST_ROWS).map(({ position, participant, best }) => (
          <Row key={participant.id} position={position} person={participant} value={points(best)} />
        ))}
      </ol>
    ),
  };
}

function competitionBoard(competition: Competition): Board {
  const { name: title } = competition;
  if (competition.endedAt !== null) {
    return { title, detail: null, content: <Champions people={competition.champions} text={progressText(competition)} /> };
  }

  if (competition.kind === 'league') {
    const { standings, songsEach } = competition;
    return {
      title,
      detail: `${count(songsEach, 'música', 'músicas')} cada um`,
      content: (
        <ol class="board-rows">
          {standings.slice(0, MOST_ROWS).map(({ position, participant, points: total, scores }) => (
            <Row key={participant.id} position={position} person={participant} note={songsEach > 1 ? `${scores.length} de ${songsEach}` : null} value={scores.length > 0 ? points(total) : '–'} />
          ))}
        </ol>
      ),
    };
  }

  const { rounds } = competition;
  const round = rounds.findIndex((matches) => matches.some((m) => m.winnerId === null));
  // Primeiro os que faltam: são os próximos a subir no palco.
  const matches = rounds[round]!.filter((m) => !isBye(m)).sort((a, b) => Number(a.winnerId !== null) - Number(b.winnerId !== null));
  return {
    title,
    detail: roundName(round, rounds.length),
    content: (
      <ol class={`board-matches ${matches.length > 2 ? 'paired' : matches.length === 1 ? 'single' : ''}`}>
        {matches.slice(0, MOST_MATCHES).map((match, i) => (
          <li key={i}>
            <Side person={match.first} index={0} match={match} />
            <Side person={match.second} index={1} match={match} />
          </li>
        ))}
      </ol>
    ),
  };
}

function Row({ position, person, note = null, value }: { position: number; person: Participant; note?: string | null; value: string }) {
  return (
    <li>
      <i>{position}º</i>
      <Avatar person={person} />
      <strong class="ellipsis">{person.name}</strong>
      {note && <small>{note}</small>}
      <b>{value}</b>
    </li>
  );
}

function Side({ person, index, match }: { person: Participant | null; index: number; match: Match }) {
  const total = match.totals[index];
  return (
    <span class={match.winnerId === null || match.winnerId === person?.id ? '' : 'beaten'}>
      {person ? <Avatar person={person} /> : <i class="nobody" />}
      <strong class="ellipsis">{person?.name ?? 'a definir'}</strong>
      {total != null && <b>{points(total)}</b>}
    </span>
  );
}

function Champions({ people, text }: { people: readonly Participant[]; text: string }) {
  return (
    <div class="board-champions">
      <div>
        {people.slice(0, 3).map((person) => (
          <Avatar key={person.id} person={person} />
        ))}
      </div>
      {people.length === 1 ? (
        <p>
          <strong>{people[0]!.name}</strong>
          venceu
        </p>
      ) : (
        <p>
          <strong>{people.length > 1 ? names(people.map((p) => p.name)) : text}</strong>
          {people.length > 1 && 'empate no primeiro lugar'}
        </p>
      )}
    </div>
  );
}
