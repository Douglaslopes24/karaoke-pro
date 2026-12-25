import { effect } from '@preact/signals';
import { api } from '@/api';
import type { ServerState } from '@/protocol';
import { realtime } from '@/realtime';
import { session } from '@/session';
import { isInstalled } from './parts/Install';
import { opened } from './state';

/**
 * O QR Code traz o endereço por números, que funciona em qualquer aparelho, mas pode mudar de um
 * dia para o outro. Se este aparelho também alcança "karaoke.local", passa para ele já pareado:
 * é o endereço que continua valendo num atalho ou aplicativo instalado.
 */
export function preferLocalName(): void {
  const isNumeric = /^\d+\.\d+\.\d+\.\d+$/.test(location.hostname) && location.hostname !== '127.0.0.1';
  if (!isNumeric || isInstalled()) {
    return;
  }

  const stop = effect(() => {
    const server = realtime.topic('server').value;
    if (server && session.value?.paired) {
      queueMicrotask(() => stop());
      void tryLocalName(server);
    }
  });
}

async function tryLocalName(server: ServerState): Promise<void> {
  try {
    const abort = new AbortController();
    setTimeout(() => abort.abort(), 2500);
    const response = await fetch(`${server.localUrl}/api/info`, { signal: abort.signal, credentials: 'omit' });
    const info = (await response.json()) as { id: string };
    // Outro karaokê na mesma rede pode responder pelo nome; só serve se for este.
    if (info.id !== server.id || opened.value) {
      return;
    }

    const { url } = await api.post<{ url: string }>('/api/session/handoff');
    const target = new URL(url);
    target.pathname = location.pathname;
    location.replace(target);
  } catch {
    // Este aparelho não resolve nomes ".local": continua no endereço por números.
  }
}
