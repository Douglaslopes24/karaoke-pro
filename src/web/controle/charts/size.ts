import { useLayoutEffect, useRef, useState } from 'preact/hooks';
import type { RefObject } from 'preact';

/** Largura de um elemento na tela, para desenhar em pontos de verdade: letras e traços não se esticam. */
export function useWidth<T extends Element>(): [RefObject<T | null>, number] {
  const element = useRef<T>(null);
  const [width, setWidth] = useState(0);
  useLayoutEffect(() => {
    const target = element.current!;
    setWidth(Math.floor(target.getBoundingClientRect().width));
    const observer = new ResizeObserver(() => setWidth(Math.floor(target.getBoundingClientRect().width)));
    observer.observe(target);
    return () => observer.disconnect();
  }, []);
  return [element, width];
}
