import { useEffect, useState } from 'preact/hooks';
import { Search } from 'lucide-preact';
import { api } from '@/api';
import { count } from '@/format';
import type { Genre, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { message, session } from '@/session';
import { inkFor, inkGradient } from '@/ui/visuals';
import { Shelf } from '../parts/SongViews';
import { libraryVersion } from '../songs';

interface HomeData {
  total: number;
  popular: Song[];
  recent: Song[];
  added: Song[];
  favorites: Song[];
  genres: Genre[];
}

let remembered: HomeData | null = null;

export function HomePage() {
  const [data, setData] = useState<HomeData | null>(remembered);
  const [error, setError] = useState<string | null>(null);
  const library = realtime.topic('library').value;
  const version = libraryVersion.value;

  useEffect(() => {
    let current = true;
    api
      .get<HomeData>('/api/home')
      .then((home) => {
        remembered = home;
        if (current) {
          setData(home);
          setError(null);
        }
      })
      .catch((failure) => current && setError(message(failure)));
    return () => {
      current = false;
    };
  }, [version]);

  if (error && !data) {
    return (
      <div class="empty">
        <h2>Não deu para carregar</h2>
        <p>{error}</p>
      </div>
    );
  }

  if (data?.total === 0 && !library?.songs) {
    return <EmptyLibrary />;
  }

  return (
    <div class="home">
      <header class="hero">
        <h1>
          O que você
          <br />
          vai cantar?
        </h1>
        <button type="button" class="search-entry" onClick={() => navigate('/musicas')}>
          <Search size={22} />
          <span>Música, artista ou um pedaço da letra</span>
        </button>
        <p class="hint">{library ? `${count(library.songs, 'música', 'músicas')} em ${session.value?.serverName}` : ' '}</p>
      </header>
      {data && (
        <>
          <Shelf title="Cantadas há pouco" songs={data.recent} />
          <Shelf title="As mais pedidas" songs={data.popular} />
          <Shelf title="Favoritas da casa" songs={data.favorites} />
          <Shelf title="Chegaram agora" songs={data.added} />
          {data.genres.length > 0 && (
            <section class="shelf">
              <header>
                <h2>Por gênero</h2>
              </header>
              <ul class="genres">
                {data.genres.map((genre) => (
                  <li key={genre.name}>
                    <button type="button" class="genre" style={{ background: inkGradient(inkFor(genre.name), 120) }} onClick={() => navigate(`/generos/${encodeURIComponent(genre.name)}`)}>
                      <strong>{genre.name}</strong>
                      <span>{count(genre.songs, 'música', 'músicas')}</span>
                    </button>
                  </li>
                ))}
              </ul>
            </section>
          )}
        </>
      )}
    </div>
  );
}

export function EmptyLibrary() {
  return (
    <div class="empty">
      <h2>A biblioteca está vazia</h2>
      <p>No computador, abra o painel do Karaokê Pro, entre em Biblioteca e escolha a pasta onde estão as músicas. Elas aparecem aqui conforme são importadas.</p>
    </div>
  );
}
