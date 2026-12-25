import type { ComponentChildren } from 'preact';
import { useEffect, useRef } from 'preact/hooks';
import type { Listing } from '../listing';

interface EndlessProps<T extends { id: number }> {
  list: Listing<T>;
  class: string;
  empty: ComponentChildren;
  children: (item: T) => ComponentChildren;
}

/** Lista que carrega a próxima página antes de a pessoa chegar ao fim. */
export function Endless<T extends { id: number }>({ list, class: kind, empty, children }: EndlessProps<T>) {
  const end = useRef<HTMLDivElement>(null);
  const items = list.items.value;

  useEffect(() => {
    const target = end.current;
    if (!target) {
      return;
    }

    const observer = new IntersectionObserver((entries) => entries.some((e) => e.isIntersecting) && void list.more(), {
      root: target.closest('.content'),
      rootMargin: '900px',
    });
    observer.observe(target);
    return () => observer.disconnect();
    // Reobserva a cada página: se o fim continuar visível, carrega mais uma.
  }, [list, items.length]);

  if (list.error.value && items.length === 0) {
    return (
      <div class="empty">
        <h2>Não deu para carregar</h2>
        <p>{list.error.value}</p>
        <button type="button" class="button" onClick={() => void list.more()}>
          Tentar de novo
        </button>
      </div>
    );
  }

  if (list.total.value === 0) {
    return <>{empty}</>;
  }

  return (
    <>
      <ul class={kind}>{items.map(children)}</ul>
      <div ref={end} class="list-end" />
    </>
  );
}
