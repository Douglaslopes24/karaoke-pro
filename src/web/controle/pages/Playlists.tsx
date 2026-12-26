import { useEffect, useState } from 'preact/hooks';
import { ArrowDown, ArrowUp, ListPlus, Pencil, Plus, Shuffle, Trash2, X } from 'lucide-preact';
import { api } from '@/api';
import { clock, count } from '@/format';
import type { Playlist, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator, message } from '@/session';
import { askText, confirm, run } from '@/ui/controls';
import { inkFor, inkGradient, Poster } from '@/ui/visuals';
import { openSong } from '../state';
import { BackHeader } from '../parts/BackHeader';

export function PlaylistsPage() {
  const playlists = realtime.topic('playlists').value;
  const create = async () => {
    const name = await askText('Nova lista', 'Nome da lista', 'Criar lista');
    if (name) {
      await run(async () => {
        const created = await api.post<{ id: number }>('/api/playlists', { name, songIds: [] });
        navigate(`/listas/${created.id}`);
      });
    }
  };

  return (
    <>
      <header class="page-title">
        <h1>Listas</h1>
        {isOperator.value && (
          <button type="button" class="button primary" onClick={() => void create()}>
            <Plus size={20} /> Nova lista
          </button>
        )}
      </header>
      {playlists?.length === 0 && (
        <div class="empty">
          <h2>Nenhuma lista ainda</h2>
          <p>
            {isOperator.value
              ? 'Monte uma lista para cada festa, ou salve a fila de hoje para repetir depois.'
              : 'As listas montadas por quem cuida da festa aparecem aqui.'}
          </p>
        </div>
      )}
      <ul class="playlists">
        {playlists?.map((list) => (
          <li key={list.id}>
            <button type="button" class="playlist-card" onClick={() => navigate(`/listas/${list.id}`)}>
              <span class="playlist-mark" style={{ background: inkGradient(inkFor(list.name), 120) }}>
                {list.name}
              </span>
              <span class="hint">
                {count(list.songs, 'música', 'músicas')}
                {list.songs > 0 && ` · ${Math.round(list.durationMs / 60000)} min`}
              </span>
            </button>
          </li>
        ))}
      </ul>
    </>
  );
}

export function PlaylistPage({ id }: { id: number }) {
  // O tópico avisa quando a lista muda em outro aparelho.
  const summary = realtime.topic('playlists').value?.find((p) => p.id === id);
  const [data, setData] = useState<{ playlist: Playlist; songs: Song[] } | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    let current = true;
    api
      .get<{ playlist: Playlist; songs: Song[] }>(`/api/playlists/${id}`)
      .then((value) => current && setData(value))
      .catch((failure) => current && setError(message(failure)));
    return () => {
      current = false;
    };
  }, [id, summary]);

  if (error) {
    return (
      <>
        <BackHeader title="Lista" />
        <div class="empty">
          <p>{error}</p>
        </div>
      </>
    );
  }

  if (!data) {
    return <BackHeader title={summary?.name ?? ' '} />;
  }

  const { playlist, songs } = data;
  const save = (next: Song[]) => {
    setData({ playlist, songs: next });
    void run(() => api.put(`/api/playlists/${id}/songs`, { songIds: next.map((s) => s.id) }));
  };

  const move = (index: number, by: number) => {
    const next = [...songs];
    const [song] = next.splice(index, 1);
    next.splice(index + by, 0, song!);
    save(next);
  };

  const enqueue = (shuffle: boolean) => run(() => api.post(`/api/playlists/${id}/queue`, { shuffle }), `${count(songs.length, 'música entrou', 'músicas entraram')} na fila`);
  const rename = async () => {
    const name = await askText('Mudar o nome', 'Nome da lista', 'Salvar', playlist.name);
    if (name) {
      await run(() => api.put(`/api/playlists/${id}`, { name }));
    }
  };

  const remove = async () => {
    if (await confirm(`Apagar ${playlist.name}?`, 'A lista some de todos os aparelhos. As músicas continuam na biblioteca.', 'Apagar lista')) {
      if (await run(() => api.delete(`/api/playlists/${id}`))) {
        navigate('/listas', true);
      }
    }
  };

  return (
    <>
      <BackHeader title={playlist.name} detail={`${count(songs.length, 'música', 'músicas')} · ${clock(songs.reduce((sum, s) => sum + s.durationMs, 0))}`} />
      {isOperator.value && (
        <div class="toolbar">
          <button type="button" class="button primary" disabled={songs.length === 0} onClick={() => void enqueue(false)}>
            <ListPlus size={20} /> Pôr tudo na fila
          </button>
          <button type="button" class="button" disabled={songs.length < 2} onClick={() => void enqueue(true)}>
            <Shuffle size={18} /> Embaralhar
          </button>
          <button type="button" class="button quiet" onClick={() => void rename()}>
            <Pencil size={18} /> Mudar o nome
          </button>
          <button type="button" class="button quiet" onClick={() => void remove()}>
            <Trash2 size={18} /> Apagar
          </button>
        </div>
      )}
      {songs.length === 0 && (
        <div class="empty">
          <h2>Lista vazia</h2>
          <p>Abra uma música e use “Pôr em uma lista”.</p>
        </div>
      )}
      <ol class="song-rows">
        {songs.map((song, index) => (
          <li key={song.id} class="song-row">
            <button type="button" class="song-main" onClick={() => openSong(song)}>
              <span class="song-cover">
                <Poster title={song.title} artist={song.artist} cover={song.cover} />
              </span>
              <span class="song-text">
                <strong class="ellipsis">{song.title}</strong>
                <span class="ellipsis">{song.artist}</span>
              </span>
              <span class="song-time numbers">{clock(song.durationMs)}</span>
            </button>
            {isOperator.value && (
              <>
                <button type="button" class="icon-button" aria-label={`Subir ${song.title}`} disabled={index === 0} onClick={() => move(index, -1)}>
                  <ArrowUp size={20} />
                </button>
                <button type="button" class="icon-button" aria-label={`Descer ${song.title}`} disabled={index === songs.length - 1} onClick={() => move(index, 1)}>
                  <ArrowDown size={20} />
                </button>
                <button type="button" class="icon-button" aria-label={`Tirar ${song.title} da lista`} onClick={() => save(songs.filter((s) => s.id !== song.id))}>
                  <X size={20} />
                </button>
              </>
            )}
          </li>
        ))}
      </ol>
    </>
  );
}
