import { useLayoutEffect, useRef, useState } from 'preact/hooks';
import { Check, CircleStop, Hourglass, ListPlus, MicVocal, Pencil, Play, Trash2, Users } from 'lucide-preact';
import { api } from '@/api';
import { isBye, progressText, roundName, rulesText, songsLeft, waitingFor } from '@/competition';
import { names, points } from '@/format';
import { useFresh } from '@/fresh';
import type { Lineup } from '@/lineup';
import type { Competition, Match, Participant, QueueItem, Standing } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator } from '@/session';
import { askText, confirm, run, Sheet } from '@/ui/controls';
import { Avatar, inkGradient } from '@/ui/visuals';
import { BackHeader } from '../parts/BackHeader';
import { PeopleChips } from '../parts/Singers';
import { choosing } from '../state';

const queueTopic = realtime.topic('queue');

/** Leva ao cardápio já sabendo para quem é a música. */
function chooseSong({ id, name }: Competition, lineup: Lineup): void {
  choosing.value = { competition: { id, name }, lineup };
  navigate('/musicas');
}

export function CompetitionPage({ id }: { id: number }) {
  const live = realtime.topic('scoreboard').value;
  const { data, problem } = useFresh<Competition>(`/api/competitions/${id}`, live?.version);
  const queue = queueTopic.value;
  // O que está valendo chega sozinho; o pedido à parte é para as antigas.
  const competition = live?.competitions.find((c) => c.id === id) ?? data;
  if (!competition) {
    return (
      <>
        <BackHeader title="Competição" />
        {problem && (
          <div class="empty">
            <h2>Não deu para abrir</h2>
            <p>{problem}</p>
          </div>
        )}
      </>
    );
  }

  const waiting = [queue?.onStage, ...(queue?.items ?? [])].filter((item): item is QueueItem => !!item);
  return (
    <>
      <BackHeader title={competition.name} detail={rulesText(competition)} />
      {isOperator.value && <Controls competition={competition} />}
      {competition.endedAt ? <Champions competition={competition} /> : <p class="competition-progress">{progressText(competition)}</p>}
      {competition.kind === 'league' ? <League competition={competition} waiting={waiting} /> : <Bracket competition={competition} waiting={waiting} />}
    </>
  );
}

function Controls({ competition }: { competition: Competition }) {
  const [isEnrolling, setEnrolling] = useState(false);
  const { id, name, endedAt, kind } = competition;
  const url = `/api/competitions/${id}`;
  const rename = async () => {
    const changed = await askText('Mudar o nome', 'Nome da competição', 'Salvar', name);
    if (changed) {
      await run(() => api.patch(url, { name: changed }));
    }
  };

  const end = async () => {
    if (await confirm(`Encerrar ${name}?`, kind === 'league' ? 'Vence quem está na frente agora. O que ainda está na fila continua lá, mas não conta mais.' : 'Ela termina sem vencedor. O que ainda está na fila continua lá, mas não conta mais.', 'Encerrar')) {
      await run(() => api.patch(url, { ended: true }));
    }
  };

  const remove = async () => {
    if (await confirm(`Apagar ${name}?`, 'A classificação some. As apresentações continuam no histórico, com as notas.', 'Apagar')) {
      if (await run(() => api.delete(url))) {
        navigate('/placar/competicoes', true);
      }
    }
  };

  // A final decidida é o fim: não há o que reabrir.
  const canResume = endedAt !== null && (kind === 'league' || competition.champions.length === 0);
  return (
    <div class="toolbar">
      {!endedAt && kind === 'league' && (
        <button type="button" class="button small" onClick={() => setEnrolling(true)}>
          <Users size={17} /> Quem participa
        </button>
      )}
      <button type="button" class="button small" onClick={() => void rename()}>
        <Pencil size={16} /> Mudar o nome
      </button>
      {!endedAt && (
        <button type="button" class="button small" onClick={() => void end()}>
          <CircleStop size={17} /> Encerrar
        </button>
      )}
      {canResume && (
        <button type="button" class="button small" onClick={() => void run(() => api.patch(url, { ended: false }), 'Está valendo de novo')}>
          <Play size={16} /> Voltar a valer
        </button>
      )}
      <button type="button" class="button small quiet" onClick={() => void remove()}>
        <Trash2 size={16} /> Apagar
      </button>
      {isEnrolling && <Enrollment competition={competition} onClose={() => setEnrolling(false)} />}
    </div>
  );
}

/** Quem entra e quem sai dos pontos corridos: vale na hora. */
function Enrollment({ competition, onClose }: { competition: Competition; onClose: () => void }) {
  const enrolled = competition.standings.map((s) => s.participant.id);
  const url = `/api/competitions/${competition.id}/entries`;
  const change = (people: number[]) => {
    const added = people.find((id) => !enrolled.includes(id));
    const removed = enrolled.find((id) => !people.includes(id));
    void run(() => (added !== undefined ? api.post(url, { participantId: added }) : api.delete(`${url}/${removed}`)));
  };
  return (
    <Sheet title="Quem participa" onClose={onClose}>
      <PeopleChips chosen={enrolled} onChange={change} />
      <p class="hint">Quem sai leva as notas junto; se voltar, elas voltam a contar.</p>
    </Sheet>
  );
}

/** O fim da competição, em cartaz. */
function Champions({ competition }: { competition: Competition }) {
  const { champions } = competition;
  const [first] = champions;
  if (!first) {
    return <p class="competition-progress">{progressText(competition)}</p>;
  }

  return (
    <section class="champions" style={{ background: inkGradient(first.color, 118) }}>
      <span class="champions-faces">
        {champions.slice(0, 4).map((person) => (
          <Avatar key={person.id} person={person} size={champions.length > 1 ? 72 : 104} />
        ))}
      </span>
      <div>
        <h2>{names(champions.map((c) => c.name))}</h2>
        <p class="rank">
          <strong>{champions.length > 1 ? 'Empate' : 'Venceu'}</strong>
        </p>
      </div>
    </section>
  );
}

interface PartProps {
  competition: Competition;
  /** Tudo o que está na fila ou no palco. */
  waiting: readonly QueueItem[];
}

function League({ competition, waiting }: PartProps) {
  return (
    <ol class="league">
      {competition.standings.map((standing) => (
        <LeagueRow key={standing.participant.id} standing={standing} competition={competition} waiting={waiting} />
      ))}
    </ol>
  );
}

function LeagueRow({ standing, competition, waiting }: PartProps & { standing: Standing }) {
  const { participant, scores } = standing;
  const left = competition.endedAt ? 0 : songsLeft(competition, standing, waiting);
  const isSinging = waitingFor(competition, [participant.id], waiting).some(isOnStage);
  const missing = competition.songsEach - scores.length;
  const queued = competition.endedAt ? 0 : missing - left;
  return (
    <li class={scores.length === 0 ? 'league-row fresh' : 'league-row'}>
      <span class="place">{standing.position}º</span>
      <button type="button" class="league-person" onClick={() => navigate(`/cantores/${participant.id}`)}>
        <Avatar person={participant} size={44} />
        <strong class="ellipsis">{participant.name}</strong>
      </button>
      <ul class="league-songs" aria-label={`Músicas de ${participant.name}`}>
        {scores.map((score) => (
          <li key={score.performanceId}>
            <button type="button" class="league-score" aria-label={`${score.title}: ${points(score.total)}`} title={score.title} onClick={() => navigate(`/placar/${score.performanceId}`)}>
              {points(score.total)}
            </button>
          </li>
        ))}
        {Array.from({ length: missing }, (_, i) => (
          <li key={`falta-${i}`}>
            {i < queued ? (
              <span class="league-slot" title={i === 0 && isSinging ? 'No palco agora' : 'Está na fila'}>
                {i === 0 && isSinging ? <MicVocal size={17} aria-hidden="true" /> : <Hourglass size={16} aria-hidden="true" />}
                <span class="visually-hidden">{i === 0 && isSinging ? 'no palco agora' : 'na fila'}</span>
              </span>
            ) : i === queued && left > 0 ? (
              <button type="button" class="league-slot choose" aria-label={`Escolher música para ${participant.name}`} title="Escolher música" onClick={() => chooseSong(competition, { people: [participant.id], mode: 'solo', duet: null })}>
                <ListPlus size={18} aria-hidden="true" />
              </button>
            ) : (
              <span class="league-slot" />
            )}
          </li>
        ))}
      </ul>
      <b>{scores.length === 0 ? '–' : points(standing.points)}</b>
    </li>
  );
}

function Bracket({ competition, waiting }: PartProps) {
  const [opened, open] = useState<{ round: number; slot: number } | null>(null);
  const { rounds } = competition;
  const match = opened && rounds[opened.round]?.[opened.slot];
  const chart = useRef<HTMLDivElement>(null);
  // Onde a chave não cabe inteira, ela abre na fase que está sendo jogada.
  const current = Math.max(0, rounds.findIndex((matches) => matches.some((m) => m.winnerId === null)));
  useLayoutEffect(() => {
    const column = chart.current!.children[current] as HTMLElement;
    chart.current!.scrollLeft = column.offsetLeft - (chart.current!.children[0] as HTMLElement).offsetLeft;
  }, [current]);
  return (
    <>
      <div ref={chart} class="bracket" tabIndex={0} role="group" aria-label="Chave da competição">
        {rounds.map((matches, round) => (
          <section key={round}>
            <h2>{roundName(round, rounds.length)}</h2>
            <ol>
              {matches.map((m, slot) => (
                <li key={slot} class={isBye(m) ? 'bye' : ''}>
                  <MatchCard match={m} competition={competition} waiting={waiting} onOpen={() => open({ round, slot })} />
                </li>
              ))}
            </ol>
          </section>
        ))}
      </div>
      {match && match.first && match.second && (
        <MatchSheet competition={competition} round={opened.round} slot={opened.slot} match={match} waiting={waiting} onClose={() => open(null)} />
      )}
    </>
  );
}

const isOnStage = (item: QueueItem) => realtime.topic('queue').value?.onStage?.id === item.id;

const duelOf = (match: Match): Lineup => ({ people: [match.first!.id, match.second!.id], mode: 'duel', duet: null });

function MatchCard({ match, competition, waiting, onOpen }: PartProps & { match: Match; onOpen: () => void }) {
  const isPlaying = match.isOpen && competition.endedAt === null;
  const [queued] = isPlaying ? waitingFor(competition, duelOf(match).people, waiting) : [];
  const sides = (
    <>
      <Side person={match.first} total={match.totals[0]} match={match} />
      {!isBye(match) && <Side person={match.second} total={match.totals[1]} match={match} />}
    </>
  );
  return (
    <div class={isPlaying ? 'match open' : 'match'}>
      {match.first && match.second ? (
        <button type="button" class="match-sides" onClick={onOpen}>
          {sides}
        </button>
      ) : (
        <div class="match-sides">{sides}</div>
      )}
      {isBye(match) && <p class="hint">sem adversário, segue direto</p>}
      {isPlaying &&
        (queued ? (
          <p class="hint match-queued">
            {isOnStage(queued) ? <MicVocal size={15} /> : <Hourglass size={14} />} {isOnStage(queued) ? 'no palco agora' : 'na fila'}
          </p>
        ) : (
          <button type="button" class="button small primary" onClick={() => chooseSong(competition, duelOf(match))}>
            Escolher música
          </button>
        ))}
    </div>
  );
}

function Side({ person, total, match }: { person: Participant | null; total: number | null | undefined; match: Match }) {
  const isWinner = person !== null && match.winnerId === person.id;
  return (
    <span class={match.winnerId === null ? 'match-side' : isWinner ? 'match-side won-it' : 'match-side beaten'}>
      {person ? <Avatar person={person} size={30} /> : <span class="nobody" />}
      <span class="ellipsis">{person?.name ?? 'a definir'}</span>
      {isWinner && !isBye(match) && <Check size={17} strokeWidth={3} aria-label="venceu" />}
      {total != null && <b>{points(total)}</b>}
    </span>
  );
}

interface MatchSheetProps extends PartProps {
  round: number;
  slot: number;
  match: Match;
  onClose: () => void;
}

/** Um confronto: abrir o duelo que decidiu, escolher a música ou decidir fora do palco. */
function MatchSheet({ competition, round, slot, match, waiting, onClose }: MatchSheetProps) {
  const people = [match.first!, match.second!];
  const decide = async (winnerId: number | null) => {
    if (await run(() => api.put(`/api/competitions/${competition.id}/matches/${round}/${slot}`, { winnerId }))) {
      onClose();
    }
  };
  const [queued] = waitingFor(competition, duelOf(match).people, waiting);
  return (
    <Sheet title={names(people.map((p) => p.name))} class="match-sheet" onClose={onClose}>
      {match.performanceId !== null && (
        <button type="button" class="button" onClick={() => navigate(`/placar/${match.performanceId}`)}>
          Ver o duelo
        </button>
      )}
      {match.isOpen && competition.endedAt === null && (
        <>
          {queued ? (
            <p>{isOnStage(queued) ? 'O duelo está no palco.' : 'O duelo está na fila.'}</p>
          ) : (
            <button type="button" class="button primary" onClick={() => chooseSong(competition, duelOf(match))}>
              Escolher música
            </button>
          )}
          <p class="hint">Se der empate, ou se a nota vier com ressalva, é só cantar de novo.</p>
        </>
      )}
      {isOperator.value && (
        <section class="block">
          <h3>{match.winnerId === null ? 'Decidir sem cantar' : 'Corrigir'}</h3>
          <div class="toolbar">
            {people
              .filter((p) => p.id !== match.winnerId)
              .map((p) => (
                <button key={p.id} type="button" class="button small" onClick={() => void decide(p.id)}>
                  {p.name} segue
                </button>
              ))}
            {match.winnerId !== null && (
              <button type="button" class="button small quiet" onClick={() => void decide(null)}>
                Desfazer o resultado
              </button>
            )}
          </div>
        </section>
      )}
    </Sheet>
  );
}
