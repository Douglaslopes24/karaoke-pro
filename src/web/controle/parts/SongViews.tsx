import type { ComponentChildren } from 'preact';
import { useEffect, useRef } from 'preact/hooks';
import { Heart, Mic, Users, Video } from 'lucide-preact';
import { clock } from '@/format';
import type { Song } from '@/protocol';
import { run } from '@/ui/controls';
import { Poster } from '@/ui/visuals';
import { setFavorite, type SongList } from '../songs';
import { openSong } from '../state';

/** Vale pontos, tem dueto escrito, tem vídeo: o que muda a escolha de quem vai cantar. */
export function Badges({ song }: { song: Song }) {
  return (
    <span class="badges">
      {song.parts > 0 && (
        <span class="badge scored" title="Vale pontos">
          <Mic size={13} aria-hidden="true" /> pontos
        </span>
      )}
      {song.parts > 1 && (
        <span class="badge" title="Tem duas vozes escritas">
          <Users size={13} aria-hidden="true" /> dueto
        </span>
      )}
      {song.media === 'video' && (
        <span class="badge" title="Tem vídeo">
          <Video size={13} aria-hidden="true" /> vídeo
        </span>
      )}
    </span>
  );
}

export function FavoriteButton({ song }: { song: Song }) {
  return (
    <button
      type="button"
      class={song.favorite ? 'icon-button on' : 'icon-button'}
      aria-label={song.favorite ? `Tirar ${song.title} das favoritas` : `Pôr ${song.title} nas favoritas`}
      aria-pressed={song.favorite}
      onClick={(event) => {
        event.stopPropagation();
        void run(() => setFavorite(song, !song.favorite));
      }}
    >
      <Heart size={22} fill={song.favorite ? 'currentColor' : 'none'} />
    </button>
  );
}

export function SongRow({ song }: { song: Song }) {
  return (
    <li class="song-row">
      <button type="button" class="song-main" onClick={() => openSong(song)}>
        <span class="song-cover">
          <Poster title={song.title} artist={song.artist} cover={song.cover} />
        </span>
        <span class="song-text">
          <strong class="ellipsis">{song.title}</strong>
          <span class="ellipsis">{song.artist}</span>
          {song.snippet && <em class="ellipsis">“{song.snippet}”</em>}
        </span>
        <Badges song={song} />
        <span class="song-time numbers">{clock(song.durationMs)}</span>
      </button>
      <FavoriteButton song={song} />
    </li>
  );
}

export function SongCard({ song }: { song: Song }) {
  return (
    <li>
      <button type="button" class="song-card" onClick={() => openSong(song)}>
        <Poster title={song.title} artist={song.artist} cover={song.cover} />
        <strong class="ellipsis">{song.title}</strong>
        <span class="ellipsis">{song.artist}</span>
      </button>
    </li>
  );
}

interface ShelfProps {
  title: string;
  songs: Song[];
  more?: ComponentChildren;
}

export function Shelf({ title, songs, more }: ShelfProps) {
  if (songs.length === 0) {
    return null;
  }

  return (
    <section class="shelf">
      <header>
        <h2>{title}</h2>
        {more}
      </header>
      <ul>
        {songs.map((song) => (
          <SongCard key={song.id} song={song} />
        ))}
      </ul>
    </section>
  );
}

interface EndlessProps {
  list: SongList;
  view: 'rows' | 'cards';
  empty: ComponentChildren;
}

/** Lista que carrega a próxima página antes de a pessoa chegar ao fim. */
export function Endless({ list, view, empty }: EndlessProps) {
  const end = useRef<HTMLDivElement>(null);
  const items = list.items.value;

  useEffect(() => {
    const target = end.current;
    if (!target) {
      return;
    }

    const observer = new IntersectionObserver((entries) => entries.some((e) => e.isIntersecting) && void list.more(), {
      root: target.closest('.content'),
      rootMargin: '900px',
    });
    observer.observe(target);
    return () => observer.disconnect();
    // Reobserva a cada página: se o fim continuar visível, carrega mais uma.
  }, [list, items.length]);

  if (list.error.value && items.length === 0) {
    return (
      <div class="empty">
        <h2>Não deu para carregar</h2>
        <p>{list.error.value}</p>
        <button type="button" class="button" onClick={() => void list.more()}>
          Tentar de novo
        </button>
      </div>
    );
  }

  if (list.total.value === 0) {
    return <>{empty}</>;
  }

  return (
    <>
      <ul class={view === 'rows' ? 'song-rows' : 'song-cards'}>
        {items.map((song) => (view === 'rows' ? <SongRow key={song.id} song={song} /> : <SongCard key={song.id} song={song} />))}
      </ul>
      <div ref={end} class="list-end" />
    </>
  );
}

const LETTERS = ['#', ...'ABCDEFGHIJKLMNOPQRSTUVWXYZ'];

export function LetterBar({ value, onChange }: { value: string; onChange: (letter: string) => void }) {
  return (
    <div class="letters" role="group" aria-label="Inicial">
      <button type="button" aria-pressed={value === ''} onClick={() => onChange('')}>
        Todas
      </button>
      {LETTERS.map((letter) => (
        <button key={letter} type="button" aria-pressed={value === letter} aria-label={letter === '#' ? 'Números' : letter} onClick={() => onChange(value === letter ? '' : letter)}>
          {letter}
        </button>
      ))}
    </div>
  );
}
