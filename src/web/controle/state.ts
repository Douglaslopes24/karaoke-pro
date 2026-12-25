import { signal } from '@preact/signals';
import type { QueueItem, Song } from '@/protocol';

const wideQuery = matchMedia('(min-width: 1000px)');

/** Tablet deitado: a fila e os controles completos cabem na tela junto com o cardápio. */
export const wide = signal(wideQuery.matches);
wideQuery.addEventListener('change', () => {
  wide.value = wideQuery.matches;
});

/** Música aberta na folha "Cantar". Com "item", a folha edita um pedido que já está na fila. */
export const opened = signal<{ song: Song; item?: QueueItem } | null>(null);

export function openSong(song: Song): void {
  opened.value = { song };
}

export function editItem(item: QueueItem): void {
  opened.value = { song: item.song, item };
}
