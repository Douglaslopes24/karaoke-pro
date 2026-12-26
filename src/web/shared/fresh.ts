import { useEffect, useRef, useState } from 'preact/hooks';
import { api } from './api';
import { message } from './session';

const remembered = new Map<string, unknown>();

/** O que a pessoa está digitando, quando ela para por um instante. */
export function useSettled(text: string): string {
  const [settled, settle] = useState(text.trim());
  useEffect(() => {
    const timer = setTimeout(() => settle(text.trim()), text ? 180 : 0);
    return () => clearTimeout(timer);
  }, [text]);
  return settled;
}

/**
 * O que um endereço do servidor responde, relido quando a versão muda. A volta a uma tela já mostra o que se
 * sabia, e trocar de endereço mantém o anterior até o novo chegar: nada pisca.
 */
export function useFresh<T>(url: string, version: unknown = 0): { data: T | null; problem: string | null } {
  const [, redraw] = useState(0);
  const [problem, setProblem] = useState<string | null>(null);
  const shown = useRef<T | null>(null);
  shown.current = (remembered.get(url) as T | undefined) ?? shown.current;
  useEffect(() => {
    let isGone = false;
    api.get<T>(url).then(
      (data) => {
        remembered.set(url, data);
        if (!isGone) {
          setProblem(null);
          redraw((n) => n + 1);
        }
      },
      (error: unknown) => !isGone && setProblem(message(error)),
    );
    return () => {
      isGone = true;
    };
  }, [url, version]);
  return { data: shown.current, problem };
}
