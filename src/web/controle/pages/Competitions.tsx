import { useEffect, useState } from 'preact/hooks';
import { Plus } from 'lucide-preact';
import { api } from '@/api';
import { KINDS, MOST_PEOPLE, progressText, rulesText } from '@/competition';
import { count } from '@/format';
import type { Competition, CompetitionKind } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator } from '@/session';
import { run, Segmented, Sheet } from '@/ui/controls';
import { Avatar, inkFor, inkGradient } from '@/ui/visuals';
import { Listing } from '../listing';
import { Endless } from '../parts/Endless';
import { Choice, PeopleChips } from '../parts/Singers';
import { ScoresHeader } from './Scores';

const competitions = new Listing<Competition>('/api/competitions');

/** As competições: primeiro as que estão valendo. */
export function CompetitionsPage() {
  const version = realtime.topic('scoreboard').value?.version;
  const [isCreating, setCreating] = useState(false);
  useEffect(() => {
    void competitions.refresh();
  }, [version]);
  return (
    <>
      <ScoresHeader>
        {isOperator.value && (
          <button type="button" class="button primary" onClick={() => setCreating(true)}>
            <Plus size={20} /> Nova competição
          </button>
        )}
      </ScoresHeader>
      <Endless
        list={competitions}
        class="competitions"
        empty={
          <div class="empty">
            <h2>Nenhuma competição ainda</h2>
            <p>Nos pontos corridos, as notas de cada um se somam. No mata-mata, quem vence o duelo segue até a final.</p>
          </div>
        }
      >
        {(competition) => <CompetitionCard key={competition.id} competition={competition} />}
      </Endless>
      {isCreating && <CompetitionForm onClose={() => setCreating(false)} />}
    </>
  );
}

function CompetitionCard({ competition }: { competition: Competition }) {
  const { champions, endedAt } = competition;
  return (
    <li>
      <button type="button" class={endedAt ? 'competition-card over' : 'competition-card'} onClick={() => navigate(`/placar/competicoes/${competition.id}`)}>
        <span class="playlist-mark" style={{ background: inkGradient(inkFor(competition.name), 120) }}>
          {competition.name}
        </span>
        <span class="hint">{rulesText(competition)}</span>
        <span class="competition-now">
          {champions.slice(0, 3).map((person) => (
            <Avatar key={person.id} person={person} size={26} />
          ))}
          <strong>{progressText(competition)}</strong>
        </span>
      </button>
    </li>
  );
}

const STYLES: readonly { value: CompetitionKind; label: string; hint: string }[] = [
  { value: 'league', label: KINDS.league, hint: 'Cada um canta o mesmo número de músicas, e as notas se somam. Quem chegar depois pode entrar.' },
  { value: 'knockout', label: KINDS.knockout, hint: 'Duelos sorteados: quem vence segue até a final.' },
];

const SONGS = ['1', '2', '3', '4', '5'].map((value) => ({ value, label: value }));

function CompetitionForm({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState('');
  const [kind, setKind] = useState<CompetitionKind>('league');
  const [songsEach, setSongsEach] = useState('2');
  const [participants, setParticipants] = useState<number[]>([]);
  const [isBusy, setBusy] = useState(false);
  const isReady = name.trim() !== '' && participants.length >= 2 && participants.length <= MOST_PEOPLE;

  const create = async () => {
    setBusy(true);
    await run(async () => {
      const created = await api.post<Competition>('/api/competitions', { name, kind, songsEach: Number(songsEach), participants });
      onClose();
      navigate(`/placar/competicoes/${created.id}`);
    });
    setBusy(false);
  };

  return (
    <Sheet
      title="Nova competição"
      class="competition-form"
      onClose={onClose}
      footer={
        <button type="button" class="button primary" disabled={isBusy || !isReady} onClick={() => void create()}>
          {kind === 'knockout' ? 'Sortear a chave' : 'Começar'}
        </button>
      }
    >
      <label class="field">
        <span>Nome</span>
        <input class="input" autofocus maxLength={40} placeholder="Copa da casa" value={name} onInput={(event) => setName(event.currentTarget.value)} />
      </label>
      <Choice label="Tipo de competição" options={STYLES} value={kind} onChange={setKind} />
      {kind === 'league' && (
        <div class="field">
          <span>Músicas de cada um</span>
          <Segmented label="Músicas de cada um" value={songsEach} options={SONGS} onChange={setSongsEach} />
        </div>
      )}
      <div class="field">
        <span>Quem participa · {participants.length < 2 ? 'escolha pelo menos duas pessoas' : count(participants.length, 'pessoa', 'pessoas')}</span>
        <PeopleChips chosen={participants} onChange={setParticipants} />
        {participants.length > MOST_PEOPLE && <p class="notice bad">O limite é de {MOST_PEOPLE} pessoas.</p>}
      </div>
    </Sheet>
  );
}
