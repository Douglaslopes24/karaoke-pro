import { computed, effect, signal } from '@preact/signals';
import { api } from '@/api';
import type { SongSheet } from '@/protocol';
import { realtime } from '@/realtime';
import { session } from '@/session';
import { playableFormats } from './codecs';

/** Letra, vídeo e imagens da música do palco. */
export const sheet = signal<SongSheet | null>(null);

const RETRY = 1500;
let asked = 0;
let retry = 0;

async function reload(): Promise<void> {
  const number = ++asked;
  clearTimeout(retry);
  try {
    const next = (await api.get<SongSheet | undefined>('/api/stage/sheet?as=tv')) ?? null;
    if (number !== asked) {
      return;
    }

    const current = sheet.peek();
    if (next && current && JSON.stringify(next.lyrics) === JSON.stringify(current.lyrics)) {
      // A mesma letra continua sendo o mesmo objeto: a tela não precisa montar tudo de novo.
      next.lyrics = current.lyrics;
    }

    sheet.value = next;
  } catch {
    if (number === asked) {
      retry = window.setTimeout(() => void reload(), RETRY);
    }
  }
}

/** Conta ao servidor o que esta televisão mostra, a cada conexão: ele pode ter reiniciado. */
async function introduce(): Promise<void> {
  try {
    await api.post('/api/screen?as=tv', { plays: await playableFormats() });
  } catch {
    // Sem a apresentação o servidor usa o que a última televisão mostrava.
  }
}

export function reportVideoProblem(take: number, message: string): void {
  void api.post('/api/stage/video-problem?as=tv', { take, message }).catch(() => undefined);
}

export function startSheets(): void {
  const stage = realtime.topic('stage');
  const library = realtime.topic('library');
  const online = computed(() => realtime.status.value === 'online' && session.value?.paired === true);
  const wanted = computed(() => (stage.value?.item ? `${stage.value.take}/${stage.value.loading}/${library.value?.version}` : ''));

  effect(() => {
    if (online.value) {
      void introduce();
    }
  });
  effect(() => {
    if (!wanted.value) {
      asked++;
      sheet.value = null;
    } else if (online.value) {
      void reload();
    }
  });
  realtime.on('sheet-changed', () => void reload());
}
