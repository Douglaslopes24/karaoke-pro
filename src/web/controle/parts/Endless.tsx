import type { ComponentChildren } from 'preact';
import { useEffect, useLayoutEffect, useRef } from 'preact/hooks';
import { type Listing, type Place, useShown } from '@/listing';
import { realtime } from '@/realtime';

interface EndlessProps<T extends { id: number }> {
  list: Listing<T>;
  /** Muda quando a lista muda no servidor. */
  version: unknown;
  class: string;
  empty: ComponentChildren;
  /** Desenha um item. Só é chamada de novo quando o item muda. */
  children: (item: T) => ComponentChildren;
}

/** Lista que carrega a próxima página antes de a pessoa chegar ao fim e que muda sem tirar ninguém do lugar. */
export function Endless<T extends { id: number }>({ list, version, class: kind, empty, children }: EndlessProps<T>) {
  const start = useRef<HTMLDivElement>(null);
  const rows = useRef<HTMLUListElement>(null);
  const end = useRef<HTMLDivElement>(null);
  const shown = useShown(list);
  const before = useRef(shown);
  const drawn = useRef(new WeakMap<T, ComponentChildren>());
  const items = shown.items.value;
  const isOnline = realtime.status.value === 'online';
  const refresh = () => void list.refresh(version, () => (before.current === list ? findPlace(start.current!, rows.current, list.items.peek()) : null));

  // Numa lista de milhares, desenhar tudo de novo a cada página faria a rolagem engasgar.
  const draw = (item: T) => {
    const row = drawn.current.get(item) ?? children(item);
    drawn.current.set(item, row);
    return row;
  };

  useLayoutEffect(() => {
    const content = start.current!.closest('.content')!;
    const { place } = shown;
    shown.place = null;
    if (before.current !== shown) {
      // Outra busca começa do começo.
      before.current = shown;
      content.scrollTop = 0;
    } else if (place) {
      const row = rows.current!.children[items.findIndex((item) => item.id === place.id)]!;
      content.scrollTop += row.getBoundingClientRect().top - place.top;
    }
  }, [items]);

  useEffect(() => {
    refresh();
    // Quem estava no meio de uma lista que mudou demais recebe a nova quando volta ao começo.
    return onSight(start.current!, '0px', refresh);
  }, [list, version, isOnline]);

  // Observa de novo a cada página: se o fim continuar à vista, carrega mais uma.
  useEffect(() => onSight(end.current!, '900px', () => void list.more()), [list, items.length, list.total.value, isOnline]);

  return (
    <>
      <div ref={start} class="list-edge" />
      {shown.error.value && items.length === 0 ? (
        <div class="empty">
          <h2>Não deu para carregar</h2>
          <p>{shown.error.value}</p>
          <button type="button" class="button" onClick={refresh}>
            Tentar de novo
          </button>
        </div>
      ) : shown.total.value === 0 ? (
        empty
      ) : (
        <ul ref={rows} class={kind}>
          {items.map(draw)}
        </ul>
      )}
      <div ref={end} class="list-edge" />
    </>
  );
}

/** O primeiro item inteiro à vista; nada, se a pessoa está no começo da lista. */
function findPlace(start: HTMLElement, rows: HTMLUListElement | null, items: readonly { id: number }[]): Place | null {
  if (!rows) {
    return null;
  }

  // O cabeçalho da busca fica parado e cobre os itens que passam por baixo dele.
  const edge = Math.max(start.closest('.content')!.getBoundingClientRect().top, start.previousElementSibling?.getBoundingClientRect().bottom ?? 0);
  const index = Array.from(rows.children).findIndex((row) => row.getBoundingClientRect().top >= edge);
  return index > 0 ? { id: items[index]!.id, top: rows.children[index]!.getBoundingClientRect().top } : null;
}

/** Chama sempre que o elemento aparece na tela, ou chega a esta distância dela. */
function onSight(target: HTMLElement, distance: string, call: () => void): () => void {
  const observer = new IntersectionObserver((entries) => entries.some((entry) => entry.isIntersecting) && call(), {
    root: target.closest('.content'),
    rootMargin: distance,
  });
  observer.observe(target);
  return () => observer.disconnect();
}
