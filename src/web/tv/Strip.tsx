import type { ComponentChildren } from 'preact';

interface Props {
  place: 'top' | 'bottom' | 'center';
  /** Palavra grande antes do texto. */
  label?: string;
  children?: ComponentChildren;
}

/** Tarja: a faixa que se cola por cima do cartaz para avisar "hoje", "esgotado"… */
export function Strip({ place, label, children }: Props) {
  return (
    <div class={`strip ${place}`} role="status">
      {label && <strong>{label}</strong>}
      {children && <span>{children}</span>}
    </div>
  );
}
