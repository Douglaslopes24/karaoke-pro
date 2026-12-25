import { signal } from '@preact/signals';
import type { QueueItem, Song } from '@/protocol';

/** Música aberta na folha "Cantar". Com "item", a folha edita um pedido que já está na fila. */
export const opened = signal<{ song: Song; item?: QueueItem } | null>(null);

export function openSong(song: Song): void {
  opened.value = { song };
}

export function editItem(item: QueueItem): void {
  opened.value = { song: item.song, item };
}
