import { signal } from '@preact/signals';

/** Erro vindo do servidor, com mensagem pronta para mostrar. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    readonly code: string,
    message: string,
    readonly retryAfterSeconds: number | null = null,
  ) {
    super(message);
  }
}

/** Fica verdadeiro quando o servidor deixa de reconhecer este aparelho. */
export const unauthorized = signal(false);

async function request<T>(method: string, path: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch(path, {
      method,
      headers: body === undefined || body instanceof Blob ? {} : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : body instanceof Blob ? body : JSON.stringify(body),
      credentials: 'same-origin',
      cache: 'no-store',
    });
  } catch {
    throw new ApiError(0, 'sem_conexao', 'Sem conexão com o karaokê. Verifique o Wi-Fi.');
  }

  if (response.ok) {
    const text = await response.text();
    return (text ? JSON.parse(text) : undefined) as T;
  }

  let error = new ApiError(response.status, 'erro', 'Algo deu errado. Tente de novo.');
  try {
    const payload = (await response.json()) as { error: string; message: string; retryAfterSeconds?: number | null };
    error = new ApiError(response.status, payload.error, payload.message, payload.retryAfterSeconds ?? null);
  } catch {
    // Resposta sem corpo JSON: fica a mensagem genérica.
  }

  if (response.status === 401) {
    unauthorized.value = true;
  }

  throw error;
}

export const api = {
  get: <T>(path: string) => request<T>('GET', path),
  post: <T = void>(path: string, body: unknown = {}) => request<T>('POST', path, body),
  put: <T = void>(path: string, body: unknown) => request<T>('PUT', path, body),
  patch: <T = void>(path: string, body: unknown) => request<T>('PATCH', path, body),
  delete: <T = void>(path: string) => request<T>('DELETE', path),
};
