import { computed, signal } from '@preact/signals';
import { api } from '@/api';
import { Listing } from '@/listing';
import type { Artist, Song } from '@/protocol';
import { realtime } from '@/realtime';

const MAX_LISTS = 30;

export type SongFilter = Partial<{
  q: string;
  artist: number;
  genre: string;
  letter: string;
  media: string;
  scored: boolean;
  favorites: boolean;
  favoritesOf: number;
  sort: string;
}>;

export type ArtistFilter = Partial<{ q: string; letter: string }>;

const library = realtime.topic('library');
const songs = new Map<string, Listing<Song>>();
const artists = new Map<string, Listing<Artist>>();
const hearts = signal(0);

/** Muda quando o catálogo muda; quem mostra listas usa para reler. */
export const libraryVersion = computed(() => library.value?.version);

/** Muda também quando alguém marca ou desmarca uma música neste aparelho. */
export const favoritesVersion = computed(() => `${libraryVersion.value}/${hearts.value}`);

/** As listas ficam guardadas: voltar para a tela anterior é imediato e na mesma altura. */
export const songList = (filter: SongFilter): Listing<Song> => find(songs, '/api/songs', filter);

export const artistList = (filter: ArtistFilter): Listing<Artist> => find(artists, '/api/artists', filter);

function find<T extends { id: number }>(lists: Map<string, Listing<T>>, url: string, filter: SongFilter | ArtistFilter): Listing<T> {
  const query = new URLSearchParams(
    Object.entries(filter)
      .filter(([, value]) => value !== undefined && value !== false && value !== '')
      .map(([key, value]) => [key, String(value)]),
  ).toString();
  let list = lists.get(query);
  if (!list) {
    list = new Listing<T>(`${url}?${query}`, true);
    if (lists.size >= MAX_LISTS) {
      lists.delete(lists.keys().next().value!);
    }

    lists.set(query, list);
  }

  return list;
}

/** Outro aparelho pode ter mexido nas favoritas: quem abre a tela relê. */
export function refreshFavorites(): void {
  hearts.value++;
}

export async function setFavorite(song: Song, favorite: boolean): Promise<void> {
  patch(song.id, favorite);
  try {
    await (favorite ? api.put(`/api/songs/${song.id}/favorite`, {}) : api.delete(`/api/songs/${song.id}/favorite`));
    refreshFavorites();
  } catch (error) {
    patch(song.id, !favorite);
    throw error;
  }
}

function patch(id: number, favorite: boolean): void {
  for (const list of songs.values()) {
    if (list.items.value.some((s) => s.id === id)) {
      list.items.value = list.items.value.map((s) => (s.id === id ? { ...s, favorite } : s));
    }
  }
}
