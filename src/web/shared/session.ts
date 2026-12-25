import { computed, signal } from '@preact/signals';
import { api, ApiError, unauthorized } from './api';
import type { DeviceKind, Role, Session } from './protocol';
import { realtime } from './realtime';

export const session = signal<Session | null>(null);

/** Falha ao abrir a sessão: servidor fora do ar, QR vencido. */
export const sessionError = signal<string | null>(null);

const ORDER: Record<Role, number> = { display: 0, guest: 1, operator: 2, admin: 3 };

export const role = computed<Role>(() => session.value?.device?.role ?? 'guest');
export const isOperator = computed(() => ORDER[role.value] >= ORDER.operator);
export const isAdmin = computed(() => role.value === 'admin');

export interface DeviceDescription {
  kind: DeviceKind;
  platform: string;
  name: string;
}

export function describeDevice(ua = navigator.userAgent, touchPoints = navigator.maxTouchPoints): DeviceDescription {
  // O iPad se apresenta como Mac; só a tela de toque o denuncia.
  if (/iPad/.test(ua) || (/Macintosh/.test(ua) && touchPoints > 1)) {
    return { kind: 'tablet', platform: 'iPadOS', name: 'iPad' };
  }

  if (/iPhone|iPod/.test(ua)) {
    return { kind: 'phone', platform: 'iOS', name: 'iPhone' };
  }

  if (/Android/.test(ua)) {
    return /Mobile/.test(ua)
      ? { kind: 'phone', platform: 'Android', name: 'Celular' }
      : { kind: 'tablet', platform: 'Android', name: 'Tablet' };
  }

  const platform = /Windows/.test(ua) ? 'Windows' : /Macintosh/.test(ua) ? 'macOS' : /CrOS/.test(ua) ? 'ChromeOS' : 'Navegador';
  return { kind: 'computer', platform, name: 'Computador' };
}

/**
 * A televisão usa um cookie próprio. Assim o painel e a TV do mesmo PC, abertos no mesmo
 * navegador, não disputam a identidade um do outro.
 */
export const isTv = location.pathname.startsWith('/tv');
const isPanel = location.pathname.startsWith('/painel');
const SESSION = isTv ? '/api/session?as=tv' : '/api/session';

/** Abre a sessão: usa o bilhete da URL (QR Code ou janela do PC) ou o pareamento já feito. */
export async function openSession(): Promise<void> {
  sessionError.value = null;
  const url = new URL(location.href);
  const ticket = url.searchParams.get('t');
  if (ticket) {
    // Tira o bilhete da barra de endereço: não deve ir parar em favoritos nem em capturas de tela.
    url.searchParams.delete('t');
    history.replaceState(null, '', url.pathname + url.search + url.hash);
  }

  try {
    const current = await api.get<Session>(SESSION);
    // Reler o QR num aparelho já pareado não cria outro; já as janelas do PC sempre renovam.
    if (ticket && (!current.paired || isPanel || isTv)) {
      try {
        accept(await api.post<Session>(SESSION, { ticket, ...describeDevice() }));
        return;
      } catch (error) {
        if (!current.paired) {
          session.value = current;
          sessionError.value = message(error);
          return;
        }
      }
    }

    if (current.paired) {
      accept(current);
    } else {
      session.value = current;
    }
  } catch (error) {
    sessionError.value = message(error);
  }
}

export async function pairWithPin(pin: string, name: string): Promise<void> {
  accept(await api.post<Session>(SESSION, { pin, ...describeDevice(), name }));
}

export async function renameDevice(name: string): Promise<void> {
  session.value = await api.patch<Session>('/api/session', { name });
}

export async function leave(): Promise<void> {
  await api.delete('/api/session');
  realtime.stop();
  location.href = '/';
}

export function message(error: unknown): string {
  return error instanceof ApiError ? error.message : 'Algo deu errado. Tente de novo.';
}

function accept(value: Session): void {
  unauthorized.value = false;
  sessionError.value = null;
  session.value = value;
  realtime.start();
}

realtime.on('access-changed', () => {
  // O papel mudou ou o acesso foi removido: pergunta de novo quem somos.
  void openSession();
});
