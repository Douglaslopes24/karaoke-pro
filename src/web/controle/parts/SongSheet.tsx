import { useEffect, useState } from 'preact/hooks';
import { ListPlus, Mic, MicOff } from 'lucide-preact';
import { api } from '@/api';
import { clock } from '@/format';
import type { SongDetails } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator } from '@/session';
import { askText, run, Sheet, toast } from '@/ui/controls';
import { Poster } from '@/ui/visuals';
import { arrange, type Lineup } from '@/lineup';
import { opened } from '../state';
import { MicrophonePicker, SingerPicker } from './Singers';
import { FavoriteButton } from './SongViews';

const REMEMBER = 'karaoke.ultimos-cantores';

/** Folha da música: o que ela é, quem vai cantar e quando. */
export function SongSheet() {
  const current = opened.value!;
  const { song, item } = current;
  const participants = realtime.topic('participants').value;
  const [details, setDetails] = useState<SongDetails | null>(null);
  const [lineup, setLineup] = useState<Lineup>(() =>
    item ? { people: item.singers.map((s) => s.participant.id), mode: item.mode, duet: item.duet } : arrange(remembered(), { people: [], mode: 'solo', duet: null }, song.parts),
  );
  const [microphones, setMicrophones] = useState<Record<number, string | null>>(() => Object.fromEntries(item?.singers.map((s) => [s.participant.id, s.microphoneId]) ?? []));
  const [busy, setBusy] = useState(false);
  const close = () => {
    opened.value = null;
  };

  useEffect(() => {
    api
      .get<SongDetails>(`/api/songs/${song.id}`)
      .then(setDetails)
      .catch(() => {});
  }, [song.id]);

  // Quem foi removido do cadastro não pode continuar escolhido.
  const people = participants ? lineup.people.filter((id) => participants.some((p) => p.id === id)) : lineup.people;
  const chosen = people.length === lineup.people.length ? lineup : arrange(people, lineup, song.parts);

  const send = async (next: boolean) => {
    setBusy(true);
    const body = { songId: song.id, mode: chosen.mode, duet: chosen.duet, singers: chosen.people.map((participantId) => ({ participantId, microphoneId: microphones[participantId] ?? null })), next };
    const done = await run(() => (item ? api.put(`/api/queue/${item.id}`, body) : api.post('/api/queue', body)), item ? 'Fila atualizada' : next ? 'É a próxima!' : 'Entrou na fila');
    setBusy(false);
    if (done) {
      localStorage.setItem(REMEMBER, JSON.stringify(chosen.people));
      close();
    }
  };

  const fresh = details?.song ?? song;
  const isScored = song.parts > 0 && details?.scoring !== false;
  return (
    <Sheet
      title={item ? 'Mudar na fila' : 'Cantar'}
      class="song-sheet"
      onClose={close}
      footer={
        item ? (
          <button type="button" class="button primary" disabled={busy} onClick={() => void send(false)}>
            Salvar
          </button>
        ) : (
          <>
            {isOperator.value && (
              <button type="button" class="button" disabled={busy} onClick={() => void send(true)}>
                Cantar a seguir
              </button>
            )}
            <button type="button" class="button primary" disabled={busy} onClick={() => void send(false)}>
              Pôr na fila
            </button>
          </>
        )
      }
    >
      <div class="song-head">
        <Poster title={song.title} artist={song.artist} cover={song.cover} />
        <div>
          <h3>{song.title}</h3>
          <button
            type="button"
            class="link"
            onClick={() => {
              close();
              navigate(`/artistas/${song.artistId}`);
            }}
          >
            {song.artist}
          </button>
          <p class="hint">{[clock(song.durationMs), song.genre, song.year, song.album].filter(Boolean).join(' · ')}</p>
          <p class={isScored ? 'scoring yes' : 'scoring'}>
            {isScored ? <Mic size={17} /> : <MicOff size={17} />}
            <span>
              {isScored
                ? song.parts > 1
                  ? 'Vale pontos, com duas vozes escritas.'
                  : 'Vale pontos.'
                : `Não vale pontos: ${song.parts > 0 ? 'a pontuação está desligada nesta festa.' : (details?.reference?.problem ?? 'esta música não tem a melodia de referência.')}`}
            </span>
          </p>
          <div class="song-actions">
            <FavoriteButton song={fresh} />
            {isOperator.value && <AddToPlaylist songId={song.id} />}
          </div>
        </div>
      </div>
      <SingerPicker lineup={chosen} parts={song.parts} onChange={setLineup} />
      <MicrophonePicker lineup={chosen} chosen={microphones} onChange={(change) => setMicrophones({ ...microphones, ...change })} />
    </Sheet>
  );
}

function AddToPlaylist({ songId }: { songId: number }) {
  const playlists = realtime.topic('playlists').value ?? [];
  const add = async (value: string) => {
    if (value === 'nova') {
      const name = await askText('Nova lista', 'Nome da lista', 'Criar lista');
      if (name) {
        await run(() => api.post('/api/playlists', { name, songIds: [songId] }), `Lista ${name} criada`);
      }
    } else if (value) {
      const list = playlists.find((p) => p.id === Number(value));
      await run(async () => {
        await api.post(`/api/playlists/${value}/songs/${songId}`);
        toast(`Está em ${list?.name}`);
      });
    }
  };
  return (
    <label class="button small quiet add-to-list">
      <ListPlus size={20} /> Pôr em uma lista
      <select
        aria-label="Pôr em uma lista"
        value=""
        onChange={(event) => {
          void add(event.currentTarget.value);
          event.currentTarget.value = '';
        }}
      >
        <option value="" disabled hidden />
        {playlists.map((p) => (
          <option key={p.id} value={p.id}>
            {p.name}
          </option>
        ))}
        <option value="nova">Nova lista…</option>
      </select>
    </label>
  );
}

function remembered(): number[] {
  try {
    const saved: unknown = JSON.parse(localStorage.getItem(REMEMBER) ?? '[]');
    return Array.isArray(saved) ? saved.filter((id): id is number => typeof id === 'number') : [];
  } catch {
    return [];
  }
}
