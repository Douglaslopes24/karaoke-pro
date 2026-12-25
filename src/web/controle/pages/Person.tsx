import { useEffect, useMemo, useState } from 'preact/hooks';
import { Pencil, Trophy } from 'lucide-preact';
import { ago, count, points } from '@/format';
import { useFresh } from '@/fresh';
import type { PerformanceResult, PersonMark, Profile } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { strengthText } from '@/score';
import { Avatar, inkGradient, Poster } from '@/ui/visuals';
import { ScoreLine } from '../charts/ScoreLine';
import { Listing } from '../listing';
import { BackHeader } from '../parts/BackHeader';
import { CriteriaMeters } from '../parts/Criteria';
import { Endless } from '../parts/Endless';
import { PerformanceRow } from '../parts/PerformanceRow';
import { PersonSheet } from './People';

/** Com menos notas que isto não há caminho para desenhar. */
const LEAST = 3;

/** A ficha de um cantor: os números, como ele vem indo e tudo o que já cantou. */
export function PersonPage({ id }: { id: number }) {
  const version = realtime.topic('scoreboard').value?.version;
  const listed = realtime.topic('participants').value?.find((p) => p.id === id);
  const { data: profile, problem } = useFresh<Profile>(`/api/participants/${id}/profile`, version);
  const [isEditing, setEditing] = useState(false);
  const performances = useMemo(() => new Listing<PerformanceResult>(`/api/performances?participant=${id}`), [id]);
  useEffect(() => {
    void performances.refresh();
  }, [performances, version]);

  const person = listed ?? profile?.participant;
  if (!person) {
    return (
      <>
        <BackHeader title="Cantor" />
        {problem && (
          <div class="empty">
            <h2>Não deu para abrir</h2>
            <p>{problem}</p>
          </div>
        )}
      </>
    );
  }

  return (
    <>
      <BackHeader title="Cantores">
        {listed && (
          <button type="button" class="button small" onClick={() => setEditing(true)}>
            <Pencil size={16} /> Editar
          </button>
        )}
      </BackHeader>
      <div class="profile">
        <section class="profile-poster" style={{ background: inkGradient(person.color, 118) }}>
          <header>
            <Avatar person={person} size={112} />
            <div>
              <h2>{person.name}</h2>
              <p>{profile ? historyText(profile) : ' '}</p>
              {!listed && profile && <p>Não está mais no cadastro.</p>}
            </div>
          </header>
          {profile?.ranking && <Numbers profile={profile} ranking={profile.ranking} />}
        </section>
        {profile && profile.recent.length >= LEAST && (
          <section>
            <h2>Últimas notas</h2>
            <ScoreLine marks={profile.recent} />
          </section>
        )}
        {profile?.criteria && (
          <section>
            <h2>As partes da nota</h2>
            <p class="profile-strength">{strengthText(profile.criteria)}</p>
            <CriteriaMeters criteria={profile.criteria} index={0} />
          </section>
        )}
        {profile && profile.marks.length > 0 && (
          <section>
            <h2>Melhores notas</h2>
            <ol class="marks">
              {profile.marks.map((mark) => (
                <MarkRow key={mark.song.id} mark={mark} />
              ))}
            </ol>
          </section>
        )}
        <section>
          <h2>Apresentações</h2>
          <Endless list={performances} class="song-rows" empty={<p class="hint">Nenhuma ainda. Ponha uma música na fila e escolha {person.name}.</p>}>
            {(performance) => <PerformanceRow key={performance.id} performance={performance} />}
          </Endless>
        </section>
      </div>
      {isEditing && listed && <PersonSheet person={listed} onClose={() => setEditing(false)} />}
    </>
  );
}

function historyText({ performances, songs, lastSungAt }: Profile): string {
  return performances === 0 || !lastSungAt ? 'Ainda não cantou' : [count(performances, 'apresentação', 'apresentações'), count(songs, 'música', 'músicas'), `a última ${ago(lastSungAt)}`].join(' · ');
}

function Numbers({ profile, ranking }: { profile: Profile; ranking: NonNullable<Profile['ranking']> }) {
  const numbers = [
    { label: 'maior nota', value: points(ranking.best) },
    { label: `média de ${count(ranking.scores, 'nota', 'notas')}`, value: points(ranking.average) },
    ...(ranking.duels > 0 ? [{ label: `${ranking.wins === 1 ? 'vitória' : 'vitórias'} em ${count(ranking.duels, 'duelo', 'duelos')}`, value: String(ranking.wins) }] : []),
    ...(profile.ranked > 1 ? [{ label: `entre ${profile.ranked} cantores`, value: `${ranking.position}º` }] : []),
  ];
  return (
    <dl class="profile-numbers">
      {numbers.map(({ label, value }) => (
        <div key={label}>
          <dt>{label}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  );
}

function MarkRow({ mark }: { mark: PersonMark }) {
  return (
    <li class="song-row">
      <button type="button" class="song-main" onClick={() => navigate(`/placar/${mark.performanceId}`)}>
        <span class="song-cover">
          <Poster title={mark.song.title} artist={mark.song.artist} cover={mark.song.cover} />
        </span>
        <span class="song-text">
          <strong class="ellipsis">{mark.song.title}</strong>
          <span class="ellipsis">{mark.song.artist}</span>
        </span>
        {mark.isRecord && (
          <span class="badge scored">
            <Trophy size={13} aria-hidden="true" /> recorde da casa
          </span>
        )}
        <span class="row-totals">
          <b>{points(mark.total)}</b>
        </span>
      </button>
    </li>
  );
}
