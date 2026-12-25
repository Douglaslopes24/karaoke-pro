import { computed, effect, signal } from '@preact/signals';
import { api } from '@/api';
import type { StageMelody } from '@/protocol';
import { realtime } from '@/realtime';

/** O que cada microfone deve cantar na música do palco. */
export const melody = signal<StageMelody | null>(null);

const RETRY = 1500;
let asked = 0;
let retry = 0;

async function reload(): Promise<void> {
  const number = ++asked;
  clearTimeout(retry);
  try {
    const next = (await api.get<StageMelody | undefined>('/api/stage/melody?as=tv')) ?? null;
    if (number === asked) {
      melody.value = next;
    }
  } catch {
    if (number === asked) {
      retry = window.setTimeout(() => void reload(), RETRY);
    }
  }
}

export function startMelodies(): void {
  const score = realtime.topic('score');
  // Um microfone ligado no meio da música muda quem canta o quê.
  const wanted = computed(() => {
    const state = score.value;
    return state && state.showNotes && !state.unscored && !state.result && state.voices.length > 0 ? `${state.take}/${state.voices.map((v) => v.singers).join('/')}` : '';
  });
  effect(() => {
    if (!wanted.value) {
      asked++;
      clearTimeout(retry);
      melody.value = null;
    } else if (realtime.status.value === 'online') {
      void reload();
    }
  });
}
