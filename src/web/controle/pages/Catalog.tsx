import { useEffect, useRef, useState } from 'preact/hooks';
import { ArrowLeft, Search, X } from 'lucide-preact';
import { signal } from '@preact/signals';
import { api } from '@/api';
import { count } from '@/format';
import type { Artist, Page } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { message } from '@/session';
import { inkFor, inkGradient } from '@/ui/visuals';
import { Endless, LetterBar } from '../parts/SongViews';
import { libraryVersion, songList, type SongFilter } from '../songs';
import { EmptyLibrary } from './Home';

type Kind = '' | 'scored' | 'video';

/** O que a pessoa digitou e filtrou continua lá quando ela volta para a tela. */
const search = signal({ text: '', letter: '', kind: '' as Kind });

export function SongsPage() {
  const { text, letter, kind } = search.value;
  const [query, setQuery] = useState(text);
  const field = useRef<HTMLInputElement>(null);
  const library = realtime.topic('library').value;
  libraryVersion.value;

  useEffect(() => {
    const timer = setTimeout(() => setQuery(text.trim()), text ? 180 : 0);
    return () => clearTimeout(timer);
  }, [text]);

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
        <div class="segmented" role="group" aria-label="Mostrar">
          {(
            [
              ['', 'Todas'],
              ['scored', 'Valem pontos'],
              ['video', 'Com vídeo'],
            ] as const
          ).map(([value, label]) => (
            <button
              key={value}
              type="button"
              aria-pressed={kind === value}
              onClick={() => {
                search.value = { ...search.value, kind: value };
              }}
            >
              {label}
            </button>
          ))}
        </div>
        {!text && (
          <LetterBar
            value={letter}
            onChange={(value) => {
              search.value = { ...search.value, letter: value };
            }}
          />
        )}
      </header>
      <Endless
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

export function BackHeader({ title, detail }: { title: string; detail?: string }) {
  return (
    <header class="back-header">
      <button type="button" class="icon-button" aria-label="Voltar" onClick={() => (history.length > 1 ? history.back() : navigate('/'))}>
        <ArrowLeft size={24} />
      </button>
      <div>
        <h1>{title}</h1>
        {detail && <p class="hint">{detail}</p>}
      </div>
    </header>
  );
}

const artistSearch = signal({ text: '', letter: '' });

export function ArtistsPage() {
  const { text, letter } = artistSearch.value;
  const [artists, setArtists] = useState<Page<Artist> | null>(null);
  const [error, setError] = useState<string | null>(null);
  const version = libraryVersion.value;

  useEffect(() => {
    let current = true;
    const timer = setTimeout(
      async () => {
        try {
          const query = new URLSearchParams({ q: text.trim(), letter: text ? '' : letter, limit: '200' });
          let page = await api.get<Page<Artist>>(`/api/artists?${query}`);
          if (current) {
            setArtists(page);
            setError(null);
          }

          // Os nomes são leves: traz o resto em seguida, sem esperar a rolagem.
          while (current && page.items.length < page.total) {
            const more = await api.get<Page<Artist>>(`/api/artists?${query}&offset=${page.items.length}`);
            if (more.items.length === 0) {
              break;
            }

            page = { total: more.total, items: [...page.items, ...more.items] };
            if (current) {
              setArtists(page);
            }
          }
        } catch (failure) {
          if (current) {
            setError(message(failure));
          }
        }
      },
      text ? 180 : 0,
    );
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, [text, letter, version]);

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
      {error && !artists && (
        <div class="empty">
          <h2>Não deu para carregar</h2>
          <p>{error}</p>
        </div>
      )}
      {artists?.total === 0 && (
        <div class="empty">
          <h2>Nenhum artista</h2>
          <p>{text ? `Ninguém com “${text}”.` : 'Nenhum artista com essa inicial.'}</p>
        </div>
      )}
      <ul class="artists">
        {artists?.items.map((artist) => (
          <li key={artist.id}>
            <button type="button" class="artist" onClick={() => navigate(`/artistas/${artist.id}`)}>
              <span class="artist-mark" style={{ background: inkGradient(inkFor(artist.name)) }} aria-hidden="true">
                {artist.name.slice(0, 1)}
              </span>
              <strong class="ellipsis">{artist.name}</strong>
              <span class="hint numbers">{artist.songs}</span>
            </button>
          </li>
        ))}
      </ul>
    </>
  );
}

export function ArtistPage({ id }: { id: number }) {
  const [artist, setArtist] = useState<Artist | null>(null);
  useEffect(() => {
    api
      .get<Artist>(`/api/artists/${id}`)
      .then(setArtist)
      .catch(() => {});
  }, [id]);
  return (
    <>
      <BackHeader title={artist?.name ?? ' '} detail={artist ? count(artist.songs, 'música', 'músicas') : ' '} />
      <Endless list={songList({ artist: id })} view="cards" empty={<div class="empty">Nenhuma música deste artista.</div>} />
    </>
  );
}

export function GenrePage({ name }: { name: string }) {
  const list = songList({ genre: name });
  return (
    <>
      <BackHeader title={name} detail={list.total.value === null ? ' ' : count(list.total.value, 'música', 'músicas')} />
      <Endless list={list} view="cards" empty={<div class="empty">Nenhuma música deste gênero.</div>} />
    </>
  );
}

export function FavoritesPage() {
  libraryVersion.value;
  return (
    <>
      <header class="page-title">
        <h1>Favoritas</h1>
      </header>
      <Endless
        list={songList({ favorites: true })}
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
