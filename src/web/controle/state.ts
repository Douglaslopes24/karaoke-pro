import { type Signal, signal } from '@preact/signals';
import type { Lineup } from '@/lineup';
import type { CompetitionName, QueueItem, Song } from '@/protocol';

function matching(condition: string): Signal<boolean> {
  const query = matchMedia(condition);
  const is = signal(query.matches);
  // Chrome 87 e Safari 14 já aceitam ouvir a mudança por aqui.
  query.addEventListener('change', () => {
    is.value = query.matches;
  });
  return is;
}

/** Tablet deitado: a fila e os controles completos cabem na tela junto com o cardápio. */
export const wide = matching('(min-width: 1000px)');

/** Celular: só cinco lugares na barra de baixo; os outros ficam em "Mais". */
export const narrow = matching('(max-width: 699px)');

/** Música aberta na folha "Cantar". Com "item", a folha edita um pedido que já está na fila. */
export const opened = signal<{ song: Song; item?: QueueItem } | null>(null);

/** Quem está sem música numa competição; enquanto isto vale, abrir uma música já é para eles. */
export const choosing = signal<{ competition: CompetitionName; lineup: Lineup } | null>(null);

export function openSong(song: Song): void {
  opened.value = { song };
}

export function editItem(item: QueueItem): void {
  opened.value = { song: item.song, item };
}
