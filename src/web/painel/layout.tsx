import type { ComponentChildren } from 'preact';

interface PageProps {
  title: string;
  intro?: ComponentChildren;
  actions?: ComponentChildren;
  children: ComponentChildren;
}

export function Page({ title, intro, actions, children }: PageProps) {
  return (
    <>
      <header class="page-header">
        <div>
          <h1>{title}</h1>
          {intro && <p>{intro}</p>}
        </div>
        {actions && <div class="actions">{actions}</div>}
      </header>
      {children}
    </>
  );
}

/** Módulo da cabine: um quadro com a etiqueta serigrafada no topo. */
export function Module({ label, class: extra, children }: { label: string; class?: string; children: ComponentChildren }) {
  return (
    <section class={`module ${extra ?? ''}`}>
      <h2 class="etch">{label}</h2>
      {children}
    </section>
  );
}
