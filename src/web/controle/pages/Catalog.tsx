import { useEffect, useRef } from 'preact/hooks';
import { Search, X } from 'lucide-preact';
import { signal } from '@preact/signals';
import { count } from '@/format';
import { useFresh, useSettled } from '@/fresh';
import type { Artist } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { Segmented } from '@/ui/controls';
import { inkFor, inkGradient } from '@/ui/visuals';
import { BackHeader } from '../parts/BackHeader';
import { Endless } from '../parts/Endless';
import { LetterBar, Songs } from '../parts/SongViews';
import { artistList, favoritesVersion, libraryVersion, refreshFavorites, songList, type SongFilter } from '../songs';
import { choosing } from '../state';
import { EmptyLibrary } from './Home';

type Kind = '' | 'scored' | 'video';

const KINDS: readonly { value: Kind; label: string }[] = [
  { value: '', label: 'Todas' },
  { value: 'scored', label: 'Valem pontos' },
  { value: 'video', label: 'Com vídeo' },
];

/** O que a pessoa digitou e filtrou continua lá quando ela volta para a tela. */
const search = signal({ text: '', letter: '', kind: '' as Kind });

export function SongsPage() {
  const { text, letter } = search.value;
  // Para uma competição, só servem as que valem pontos.
  const kind = choosing.value ? 'scored' : search.value.kind;
  const query = useSettled(text);
  const field = useRef<HTMLInputElement>(null);
  const library = realtime.topic('library').value;

  if (library?.songs === 0) {
    return <EmptyLibrary />;
  }

  const filter: SongFilter = { q: query, letter: query ? '' : letter, scored: kind === 'scored', media: kind === 'video' ? 'video' : '' };
  return (
    <>
      <header class="catalog-header">
        <label class="search-field">
          <Search size={22} aria-hidden="true" />
          <input
            ref={field}
            type="search"
            enterkeyhint="search"
            autocomplete="off"
            autocorrect="off"
            placeholder="Música, artista ou um pedaço da letra"
            aria-label="Buscar música"
            value={text}
            onInput={(event) => {
              search.value = { ...search.value, text: event.currentTarget.value };
            }}
            onKeyDown={(event) => event.key === 'Enter' && event.currentTarget.blur()}
          />
          {text && (
            <button
              type="button"
              class="icon-button"
              aria-label="Limpar a busca"
              onClick={() => {
                search.value = { ...search.value, text: '' };
                field.current?.focus();
              }}
            >
              <X size={20} />
            </button>
          )}
        </label>
        {!choosing.value && (
          <Segmented
            label="Mostrar"
            value={kind}
            options={KINDS}
            onChange={(value) => {
              search.value = { ...search.value, kind: value };
            }}
          />
        )}
        {!text && (
          <LetterBar
            value={letter}
            onChange={(value) => {
              search.value = { ...search.value, letter: value };
            }}
          />
        )}
      </header>
      <Songs
        list={songList(filter)}
        view="rows"
        empty={
          <div class="empty">
            <h2>Nada encontrado</h2>
            <p>{query ? `Nenhuma música com “${query}”. Tente menos palavras ou só o nome do artista.` : 'Nenhuma música com esse filtro.'}</p>
          </div>
        }
      />
    </>
  );
}

const artistSearch = signal({ text: '', letter: '' });

export function ArtistsPage() {
  const { text, letter } = artistSearch.value;
  const query = useSettled(text);
  return (
    <>
      <header class="catalog-header">
        <label class="search-field">
          <Search size={22} aria-hidden="true" />
          <input
            type="search"
            autocomplete="off"
            placeholder="Nome do artista"
            aria-label="Buscar artista"
            value={text}
            onInput={(event) => {
              artistSearch.value = { ...artistSearch.value, text: event.currentTarget.value };
            }}
          />
        </label>
        {!text && (
          <LetterBar
            value={letter}
            onChange={(value) => {
              artistSearch.value = { ...artistSearch.value, letter: value };
            }}
          />
        )}
      </header>
      <Endless
        list={artistList({ q: query, letter: query ? '' : letter })}
        version={libraryVersion.value}
        class="artists"
        empty={
          <div class="empty">
            <h2>Nenhum artista</h2>
            <p>{query ? `Ninguém com “${query}”.` : 'Nenhum artista com essa inicial.'}</p>
          </div>
        }
      >
        {(artist) => (
          <li key={artist.id}>
            <button type="button" class="artist" onClick={() => navigate(`/artistas/${artist.id}`)}>
              <span class="artist-mark" style={{ background: inkGradient(inkFor(artist.name)) }} aria-hidden="true">
                {artist.name.slice(0, 1)}
              </span>
              <strong class="ellipsis">{artist.name}</strong>
              <span class="hint numbers">{artist.songs}</span>
            </button>
          </li>
        )}
      </Endless>
    </>
  );
}

export function ArtistPage({ id }: { id: number }) {
  const { data: artist } = useFresh<Artist>(`/api/artists/${id}`, libraryVersion.value);
  return (
    <>
      <BackHeader title={artist?.name ?? ' '} detail={artist ? count(artist.songs, 'música', 'músicas') : ' '} />
      <Songs list={songList({ artist: id })} view="cards" empty={<div class="empty">Nenhuma música deste artista.</div>} />
    </>
  );
}

export function GenrePage({ name }: { name: string }) {
  const list = songList({ genre: name });
  return (
    <>
      <BackHeader title={name} detail={list.total.value === null ? ' ' : count(list.total.value, 'música', 'músicas')} />
      <Songs list={list} view="cards" empty={<div class="empty">Nenhuma música deste gênero.</div>} />
    </>
  );
}

export function FavoritesPage() {
  useEffect(refreshFavorites, []);
  return (
    <>
      <header class="page-title">
        <h1>Favoritas</h1>
      </header>
      <Songs
        list={songList({ favorites: true })}
        version={favoritesVersion.value}
        view="cards"
        empty={
          <div class="empty">
            <h2>Nenhuma favorita ainda</h2>
            <p>Toque no coração de uma música para ela aparecer aqui, em todos os aparelhos.</p>
          </div>
        }
      />
    </>
  );
}
