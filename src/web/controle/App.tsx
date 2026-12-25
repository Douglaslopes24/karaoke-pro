import { useLayoutEffect, useRef } from 'preact/hooks';
import { Heart, House, ListMusic, MicVocal, MoreHorizontal, Music2, Rows3, Trophy, Users, WifiOff } from 'lucide-preact';
import { realtime } from '@/realtime';
import { match, navigate, path } from '@/router';
import { isOperator, session, sessionError } from '@/session';
import { Overlays } from '@/ui/controls';
import { Logo } from '@/ui/visuals';
import { ArtistPage, ArtistsPage, FavoritesPage, GenrePage, SongsPage } from './pages/Catalog';
import { HomePage } from './pages/Home';
import { MicrophonesPage } from './pages/Microphones';
import { MorePage } from './pages/More';
import { PairPage } from './pages/Pair';
import { PeoplePage } from './pages/People';
import { PlaylistPage, PlaylistsPage } from './pages/Playlists';
import { ScorePage } from './pages/Score';
import { ScoresPage } from './pages/Scores';
import { ScoringPage } from './pages/Scoring';
import { Deck } from './parts/Deck';
import { QueueList } from './parts/Queue';
import { SongSheet } from './parts/SongSheet';
import { opened, wide } from './state';

// Estes ficam sempre assinados: trocar de tela não pode piscar nem esperar a rede.
const queue = realtime.topic('queue');
realtime.topic('participants');
realtime.topic('microphones');
realtime.topic('playlists');

const TABS = [
  { to: '/', label: 'Início', icon: House, only: '' },
  { to: '/musicas', label: 'Músicas', icon: Music2, only: '' },
  { to: '/artistas', label: 'Artistas', icon: MicVocal, only: 'rail' },
  { to: '/favoritas', label: 'Favoritas', icon: Heart, only: 'rail' },
  { to: '/listas', label: 'Listas', icon: Rows3, only: 'rail' },
  { to: '/fila', label: 'Fila', icon: ListMusic, only: 'narrow' },
  { to: '/placar', label: 'Placar', icon: Trophy, only: 'rail' },
  { to: '/cantores', label: 'Cantores', icon: Users, only: '' },
  { to: '/mais', label: 'Mais', icon: MoreHorizontal, only: '' },
];

export function App() {
  if (!session.value?.paired) {
    return (
      <>
        {(session.value || sessionError.value) && <PairPage />}
        <Overlays />
      </>
    );
  }

  return (
    <div class="app">
      <Navigation />
      <Content />
      {wide.value && (
        <aside class="queue-panel" aria-label="Fila">
          <h2>Fila</h2>
          <div class="queue-scroll">
            <QueueList />
          </div>
        </aside>
      )}
      <Deck />
      {realtime.status.value === 'offline' && (
        <div class="offline" role="status">
          <WifiOff size={18} /> Sem conexão com o karaokê. Tentando voltar…
        </div>
      )}
      {opened.value && <SongSheet key={`${opened.value.song.id}-${opened.value.item?.id ?? 0}`} />}
      <Overlays />
    </div>
  );
}

function Navigation() {
  const waiting = queue.value?.items.length ?? 0;
  const active = [...TABS].reverse().find((tab) => (tab.to === '/' ? path.value === '/' : path.value.startsWith(tab.to)))?.to;
  return (
    <nav class="navigation" aria-label="Principal">
      <span class="navigation-logo">
        <Logo size={40} />
      </span>
      {TABS.map(({ to, label, icon: Icon, only }) => (
        <button key={to} type="button" class={only} aria-current={active === to ? 'page' : undefined} onClick={() => navigate(to)}>
          <span class="tab-icon">
            <Icon size={24} />
            {to === '/fila' && waiting > 0 && <b class="tab-count">{waiting}</b>}
          </span>
          <span>{label}</span>
        </button>
      ))}
    </nav>
  );
}

const scrolls = new Map<string, number>();

/** Cada tela lembra a altura em que estava, para a volta cair no mesmo lugar da lista. */
function Content() {
  const element = useRef<HTMLElement>(null);
  const current = path.value;
  useLayoutEffect(() => {
    element.current!.scrollTop = scrolls.get(current) ?? 0;
  }, [current]);

  return (
    <main class="content" ref={element} onScroll={(event) => scrolls.set(current, event.currentTarget.scrollTop)}>
      <Page />
    </main>
  );
}

function Page() {
  const artist = match('/artistas/:id');
  const genre = match('/generos/:name');
  const playlist = match('/listas/:id');
  const performance = match('/placar/:id');
  if (artist) {
    return <ArtistPage key={artist.id} id={Number(artist.id)} />;
  }

  if (genre) {
    return <GenrePage key={genre.name} name={genre.name!} />;
  }

  if (playlist) {
    return <PlaylistPage key={playlist.id} id={Number(playlist.id)} />;
  }

  if (performance) {
    return <ScorePage key={performance.id} id={Number(performance.id)} />;
  }

  switch (path.value) {
    case '/':
      return <HomePage />;
    case '/musicas':
      return <SongsPage />;
    case '/artistas':
      return <ArtistsPage />;
    case '/favoritas':
      return <FavoritesPage />;
    case '/listas':
      return <PlaylistsPage />;
    case '/placar':
      return <ScoresPage />;
    case '/cantores':
      return <PeoplePage />;
    case '/mais':
      return <MorePage />;
    case '/mais/microfones':
      return isOperator.value ? <MicrophonesPage /> : <MorePage />;
    case '/mais/pontuacao':
      return isOperator.value ? <ScoringPage /> : <MorePage />;
    case '/fila':
      return wide.value ? <HomePage /> : <QueuePage />;
    default:
      return (
        <div class="empty">
          <h2>Página não encontrada</h2>
          <button type="button" class="button" onClick={() => navigate('/')}>
            Ir para o início
          </button>
        </div>
      );
  }
}

function QueuePage() {
  return (
    <div class="queue-page">
      <header class="page-title">
        <h1>Fila</h1>
      </header>
      <QueueList />
    </div>
  );
}
