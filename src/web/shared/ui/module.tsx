import type { ComponentChildren } from 'preact';

/** Módulo da cabine: um quadro com a etiqueta serigrafada no topo. */
export function Module({ label, class: extra, children }: { label: string; class?: string; children: ComponentChildren }) {
  return (
    <section class={`module ${extra ?? ''}`}>
      <h2 class="etch">{label}</h2>
      {children}
    </section>
  );
}
