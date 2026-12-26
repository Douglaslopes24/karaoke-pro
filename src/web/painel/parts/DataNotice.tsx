import { signal } from '@preact/signals';
import { useEffect } from 'preact/hooks';
import { api } from '@/api';
import { ago } from '@/format';
import { realtime } from '@/realtime';

/** O que o servidor conta sobre o arquivo de dados. */
export interface DataState {
  copiedAt: string | null;
  isDamaged: boolean;
  /** Preenchido se, ao abrir desta vez, uma cópia entrou no lugar do arquivo danificado. */
  restoration: { copiedAt: string | null; damagedFile: string } | null;
}

const data = signal<DataState | null>(null);
const isRead = signal(false);

/** Aparece em qualquer página: quem abre o painel precisa saber que os dados mudaram. */
export function DataNotice() {
  const isOnline = realtime.status.value === 'online';
  useEffect(() => {
    if (isOnline) {
      void api.get<DataState>('/api/system').then(
        (state) => (data.value = state),
        () => {},
      );
    }
  }, [isOnline]);

  const text = data.value && dataText(data.value);
  if (!text || isRead.value) {
    return null;
  }

  return (
    <div class="notice bad page-notice data-notice" role="alert">
      <p>
        <strong>{text.title}</strong> {text.detail}
      </p>
      <button type="button" class="button small" onClick={() => (isRead.value = true)}>
        Entendi
      </button>
    </div>
  );
}

export function dataText({ copiedAt, isDamaged, restoration }: DataState, now = new Date()): { title: string; detail: string } | null {
  if (isDamaged) {
    return {
      title: 'O arquivo de dados está danificado.',
      detail: copiedAt
        ? `Encerre e abra o Karaokê Pro: ele volta sozinho à última cópia boa, feita ${ago(copiedAt, now)}.`
        : 'Encerre e abra o Karaokê Pro. Ainda não há nenhuma cópia, então ele recomeça sem o histórico.',
    };
  }

  if (!restoration) {
    return null;
  }

  return {
    title: 'O arquivo de dados estava danificado.',
    detail: `${
      restoration.copiedAt
        ? `O karaokê voltou à cópia feita ${ago(restoration.copiedAt, now)}: o que foi cantado e cadastrado depois dela se perdeu.`
        : 'Não havia nenhuma cópia, e o karaokê recomeçou sem participantes, histórico e ajustes. As músicas continuam na pasta.'
    } O arquivo danificado está guardado em ${restoration.damagedFile}.`,
  };
}
