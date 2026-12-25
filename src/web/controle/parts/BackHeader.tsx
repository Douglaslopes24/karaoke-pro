import { ArrowLeft } from 'lucide-preact';
import { navigate } from '@/router';

/** Título de uma tela aberta a partir de outra. */
export function BackHeader({ title, detail }: { title: string; detail?: string }) {
  return (
    <header class="back-header">
      <button type="button" class="icon-button" aria-label="Voltar" onClick={() => (history.length > 1 ? history.back() : navigate('/'))}>
        <ArrowLeft size={24} />
      </button>
      <div>
        <h1>{title}</h1>
        {detail && <p class="hint">{detail}</p>}
      </div>
    </header>
  );
}
