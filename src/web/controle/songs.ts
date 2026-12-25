import { signal } from '@preact/signals';
import { api } from '@/api';
import type { Page, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { message } from '@/session';

const PAGE = 60;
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

/** Uma lista de músicas que cresce conforme a pessoa rola a tela. */
export class SongList {
  readonly items = signal<Song[]>([]);
  readonly total = signal<number | null>(null);
  readonly error = signal<string | null>(null);
  private loading = false;

  constructor(private readonly query: string) {}

  get complete(): boolean {
    return this.total.value !== null && this.items.value.length >= this.total.value;
  }

  async more(): Promise<void> {
    if (this.loading || this.complete) {
      return;
    }

    this.loading = true;
    try {
      const page = await api.get<Page<Song>>(`/api/songs?${this.query}&limit=${PAGE}&offset=${this.items.value.length}`);
      this.error.value = null;
      this.items.value = [...this.items.value, ...page.items];
      this.total.value = page.items.length === 0 ? this.items.value.length : page.total;
    } catch (error) {
      this.error.value = message(error);
    } finally {
      this.loading = false;
    }
  }
}

const lists = new Map<string, SongList>();

/** Muda quando o catálogo muda; quem mostra listas usa para reler. */
export const libraryVersion = signal(0);

realtime.topic('library').subscribe((library) => {
  if (library && library.version !== libraryVersion.value) {
    lists.clear();
    libraryVersion.value = library.version;
  }
});

/** As listas ficam guardadas: voltar para a tela anterior é imediato e na mesma altura. */
export function songList(filter: SongFilter): SongList {
  const query = new URLSearchParams(
    Object.entries(filter)
      .filter(([, value]) => value !== undefined && value !== false && value !== '')
      .map(([key, value]) => [key, String(value)]),
  ).toString();
  let list = lists.get(query);
  if (!list) {
    list = new SongList(query);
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
