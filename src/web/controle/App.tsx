import type { ComponentChildren } from 'preact';
import { useLayoutEffect, useRef } from 'preact/hooks';
import { Heart, House, ListMusic, MicVocal, MoreHorizontal, Music2, Rows3, Trophy, Users, WifiOff } from 'lucide-preact';
import { realtime } from '@/realtime';
import { match, navigate, path } from '@/router';
import { isOperator, session, sessionError } from '@/session';
import { Overlays } from '@/ui/controls';
import { Logo } from '@/ui/visuals';
import { ArtistPage, ArtistsPage, FavoritesPage, GenrePage, SongsPage } from './pages/Catalog';
import { CompetitionPage } from './pages/Competition';
import { CompetitionsPage } from './pages/Competitions';
import { HomePage } from './pages/Home';
import { MicrophonesPage } from './pages/Microphones';
import { MorePage } from './pages/More';
import { PairPage } from './pages/Pair';
import { PeoplePage } from './pages/People';
import { PersonPage } from './pages/Person';
import { PlaylistPage, PlaylistsPage } from './pages/Playlists';
import { ScorePage } from './pages/Score';
import { PerformancesPage, RankingPage } from './pages/Scores';
import { ScoringPage } from './pages/Scoring';
import { SoundPage } from './pages/Sound';
import { ChoosingBar } from './parts/ChoosingBar';
import { Deck } from './parts/Deck';
import { QueueList } from './parts/Queue';
import { SongSheet } from './parts/SongSheet';
import { narrow, opened, wide } from './state';

// Estes ficam sempre assinados: trocar de tela não pode piscar nem esperar a rede.
const queue = realtime.topic('queue');
realtime.topic('participants');
realtime.topic('microphones');
realtime.topic('playlists');
realtime.topic('scoreboard');

const TABS = [
  { to: '/', label: 'Início', icon: House, only: '' },
  { to: '/musicas', label: 'Músicas', icon: Music2, only: '' },
  { to: '/artistas', label: 'Artistas', icon: MicVocal, only: 'rail' },
  { to: '/favoritas', label: 'Favoritas', icon: Heart, only: 'rail' },
  { to: '/listas', label: 'Listas', icon: Rows3, only: 'rail' },
  { to: '/fila', label: 'Fila', icon: ListMusic, only: 'narrow' },
  { to: '/placar', label: 'Placar', icon: Trophy, only: '' },
  { to: '/cantores', label: 'Cantores', icon: Users, only: 'rail' },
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
      <div class="page">
        <ChoosingBar />
        <Content />
      </div>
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
  const place = [...TABS].reverse().find((tab) => (tab.to === '/' ? path.value === '/' : path.value.startsWith(tab.to)));
  const active = narrow.value && place?.only === 'rail' ? '/mais' : place?.to;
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

/** Os endereços fixos vêm antes dos que têm parâmetro. */
const PAGES: readonly (readonly [pattern: string, page: (params: Record<string, string>) => ComponentChildren])[] = [
  ['/', () => <HomePage />],
  ['/musicas', () => <SongsPage />],
  ['/artistas', () => <ArtistsPage />],
  ['/artistas/:id', ({ id }) => <ArtistPage key={id} id={Number(id)} />],
  ['/generos/:name', ({ name }) => <GenrePage key={name} name={name!} />],
  ['/favoritas', () => <FavoritesPage />],
  ['/listas', () => <PlaylistsPage />],
  ['/listas/:id', ({ id }) => <PlaylistPage key={id} id={Number(id)} />],
  ['/fila', () => (wide.value ? <HomePage /> : <QueuePage />)],
  ['/placar', () => <RankingPage />],
  ['/placar/apresentacoes', () => <PerformancesPage />],
  ['/placar/competicoes', () => <CompetitionsPage />],
  ['/placar/competicoes/:id', ({ id }) => <CompetitionPage key={id} id={Number(id)} />],
  ['/placar/:id', ({ id }) => <ScorePage key={id} id={Number(id)} />],
  ['/cantores', () => <PeoplePage />],
  ['/cantores/:id', ({ id }) => <PersonPage key={id} id={Number(id)} />],
  ['/mais', () => <MorePage />],
  ['/mais/microfones', () => (isOperator.value ? <MicrophonesPage /> : <MorePage />)],
  ['/mais/som', () => (isOperator.value ? <SoundPage /> : <MorePage />)],
  ['/mais/pontuacao', () => (isOperator.value ? <ScoringPage /> : <MorePage />)],
];

function Page() {
  for (const [pattern, page] of PAGES) {
    const params = match(pattern);
    if (params) {
      return <>{page(params)}</>;
    }
  }

  return (
    <div class="empty">
      <h2>Página não encontrada</h2>
      <button type="button" class="button" onClick={() => navigate('/')}>
        Ir para o início
      </button>
    </div>
  );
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
