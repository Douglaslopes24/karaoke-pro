import { useEffect, useRef, useState } from 'preact/hooks';

/** Quanto tempo o valor da mão vale mais que o do servidor depois do último toque. */
const HOLD = 1200;

/**
 * Valor que a pessoa arrasta, como um volume. Aparece na hora, vai ao servidor um pedido de cada
 * vez, e o último sempre chega.
 */
export function useLive<T extends number | number[]>(value: T, send: (value: T) => Promise<unknown>, every = 90): readonly [T, (value: T) => void] {
  const [local, setLocal] = useState<T | null>(null);
  const state = useRef({ next: null as T | null, busy: false, hold: 0 });
  useEffect(() => () => clearTimeout(state.current.hold), []);

  const flush = async (): Promise<void> => {
    const current = state.current;
    if (current.busy || current.next === null) {
      return;
    }

    const next = current.next;
    current.next = null;
    current.busy = true;
    await Promise.all([send(next), new Promise((resolve) => setTimeout(resolve, every))]);
    current.busy = false;
    void flush();
  };

  const change = (next: T) => {
    setLocal(next);
    state.current.next = next;
    clearTimeout(state.current.hold);
    state.current.hold = window.setTimeout(() => setLocal(null), HOLD);
    void flush();
  };

  return [local ?? value, change];
}
