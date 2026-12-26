import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { onResize } from '@/resize';

/** O navegador: avisa quem observa quando o teste mandar. */
class FakeObserver {
  static last: FakeObserver;
  readonly watched: unknown[] = [];
  isOver = false;

  constructor(readonly notify: () => void) {
    FakeObserver.last = this;
  }

  observe(element: unknown): void {
    this.watched.push(element);
  }

  disconnect(): void {
    this.isOver = true;
  }
}

beforeEach(() => vi.stubGlobal('ResizeObserver', FakeObserver));
afterEach(() => vi.unstubAllGlobals());

it('avisa a mudança de tamanho, mas não a do elemento que já saiu da tela', () => {
  const element = { isConnected: true };
  const react = vi.fn();
  const stop = onResize(element as Element, react);
  expect(FakeObserver.last.watched).toEqual([element]);

  FakeObserver.last.notify();
  expect(react).toHaveBeenCalledTimes(1);

  // Sair da tela também chega como mudança de tamanho, antes da limpeza.
  element.isConnected = false;
  FakeObserver.last.notify();
  expect(react).toHaveBeenCalledTimes(1);

  stop();
  expect(FakeObserver.last.isOver).toBe(true);
});
