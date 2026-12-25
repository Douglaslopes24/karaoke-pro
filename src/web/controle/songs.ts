import { signal } from '@preact/signals';
import { api } from '@/api';
import type { Song } from '@/protocol';
import { realtime } from '@/realtime';
import { Listing } from './listing';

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

const lists = new Map<string, Listing<Song>>();

/** Muda quando o catálogo muda; quem mostra listas usa para reler. */
export const libraryVersion = signal(0);

realtime.topic('library').subscribe((library) => {
  if (library && library.version !== libraryVersion.value) {
    lists.clear();
    libraryVersion.value = library.version;
  }
});

/** As listas ficam guardadas: voltar para a tela anterior é imediato e na mesma altura. */
export function songList(filter: SongFilter): Listing<Song> {
  const query = new URLSearchParams(
    Object.entries(filter)
      .filter(([, value]) => value !== undefined && value !== false && value !== '')
      .map(([key, value]) => [key, String(value)]),
  ).toString();
  let list = lists.get(query);
  if (!list) {
    list = new Listing<Song>(`/api/songs?${query}`);
    if (lists.size >= MAX_LISTS) {
      lists.delete(lists.keys().next().value!);
    }

    lists.set(query, list);
    void list.more();
  }

  return list;
}

export async function setFavorite(song: Song, favorite: boolean): Promise<void> {
  patch(song.id, favorite);
  try {
    await (favorite ? api.put(`/api/songs/${song.id}/favorite`, {}) : api.delete(`/api/songs/${song.id}/favorite`));
    for (const query of lists.keys()) {
      if (query.includes('favorites=true')) {
        lists.delete(query);
      }
    }
  } catch (error) {
    patch(song.id, !favorite);
    throw error;
  }
}

function patch(id: number, favorite: boolean): void {
  for (const list of lists.values()) {
    if (list.items.value.some((s) => s.id === id)) {
      list.items.value = list.items.value.map((s) => (s.id === id ? { ...s, favorite } : s));
    }
  }
}
