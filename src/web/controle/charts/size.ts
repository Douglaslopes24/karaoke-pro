import { useLayoutEffect, useRef, useState } from 'preact/hooks';
import type { RefObject } from 'preact';
import { onResize } from '@/resize';

/** Largura de um elemento na tela, para desenhar em pontos de verdade: letras e traços não se esticam. */
export function useWidth<T extends Element>(): [RefObject<T | null>, number] {
  const element = useRef<T>(null);
  const [width, setWidth] = useState(0);
  useLayoutEffect(() => {
    const target = element.current!;
    const measure = () => setWidth(Math.floor(target.getBoundingClientRect().width));
    measure();
    return onResize(target, measure);
  }, []);
  return [element, width];
}
