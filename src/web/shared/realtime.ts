import { signal, type Signal } from '@preact/signals';
import type { Topics } from './protocol';

export type ConnectionStatus = 'connecting' | 'online' | 'offline';

type TopicName = keyof Topics;
type Listener = (data: unknown) => void;

const PING_EVERY = 4000;
const SILENCE_LIMIT = 13000;
const MAX_BACKOFF = 5000;

interface ClockSample {
  roundTrip: number;
  offset: number;
  at: number;
}

/**
 * Conexão com o servidor. Reconecta sozinha, assina de novo os mesmos tópicos e recebe o estado
 * completo; as telas só leem os sinais, sem saber de quedas.
 */
class Realtime {
  readonly status = signal<ConnectionStatus>('connecting');

  /** Diferença até o relógio do servidor já foi medida nesta conexão. */
  readonly clockReady = signal(false);

  private socket: WebSocket | null = null;
  private readonly topics = new Map<string, Signal<unknown>>();
  private readonly revisions = new Map<string, number>();
  private readonly listeners = new Map<string, Set<Listener>>();
  private epoch = '';
  private samples: ClockSample[] = [];
  private offset = 0;
  private roundTrip = 0;
  private attempts = 0;
  private lastHeard = 0;
  private retryTimer = 0;
  private pingTimer = 0;
  private started = false;

  start(): void {
    if (this.started) {
      return;
    }

    this.started = true;
    this.connect();
    // Ao desbloquear o tablet ou voltar o Wi-Fi, tenta na hora em vez de esperar o próximo ciclo.
    addEventListener('online', () => this.reconnectNow());
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') {
        this.reconnectNow();
      }
    });
  }

  stop(): void {
    this.started = false;
    clearTimeout(this.retryTimer);
    clearInterval(this.pingTimer);
    this.socket?.close();
    this.socket = null;
  }

  /** Estado de um tópico. Começa indefinido e passa a acompanhar o servidor. */
  topic<K extends TopicName>(name: K): Signal<Topics[K] | undefined> {
    let state = this.topics.get(name);
    if (!state) {
      state = signal<unknown>(undefined);
      this.topics.set(name, state);
      this.send({ t: 'subscribe', topics: [name] });
    }

    return state as Signal<Topics[K] | undefined>;
  }

  /** Deixa de receber um tópico (medidores, por exemplo, só enquanto a tela está aberta). */
  drop(name: TopicName): void {
    if (this.topics.delete(name)) {
      this.revisions.delete(name);
      this.send({ t: 'unsubscribe', topics: [name] });
    }
  }

  /** Aviso pontual do servidor. Devolve a função que cancela a escuta. */
  on(name: string, listener: Listener): () => void {
    const set = this.listeners.get(name) ?? new Set();
    set.add(listener);
    this.listeners.set(name, set);
    return () => set.delete(listener);
  }

  /** Hora do relógio do servidor, em milissegundos, estimada neste aparelho. */
  serverNow(): number {
    return this.toServer(performance.now());
  }

  /** A hora do servidor num instante do relógio deste aparelho (o de `performance.now()`). */
  toServer(time: number): number {
    return time + this.offset;
  }

  /** Dúvida sobre a hora do servidor, em milissegundos. */
  get clockError(): number {
    return this.roundTrip / 2;
  }

  private connect(): void {
    clearTimeout(this.retryTimer);
    const scheme = location.protocol === 'https:' ? 'wss' : 'ws';
    const socket = new WebSocket(`${scheme}://${location.host}/ws${location.pathname.startsWith('/tv') ? '?as=tv' : ''}`);
    this.socket = socket;
    this.lastHeard = performance.now();

    socket.onopen = () => {
      this.attempts = 0;
      this.samples = [];
      this.clockReady.value = false;
      if (this.topics.size > 0) {
        this.send({ t: 'subscribe', topics: [...this.topics.keys()] });
      }

      // Uma rajada curta mede bem o relógio logo de início; depois basta manter.
      for (let i = 0; i < 6; i++) {
        setTimeout(() => this.ping(), i * 120);
      }

      clearInterval(this.pingTimer);
      this.pingTimer = window.setInterval(() => this.heartbeat(), PING_EVERY);
    };
    socket.onmessage = (event) => {
      this.lastHeard = performance.now();
      this.receive(JSON.parse(event.data as string));
    };
    socket.onclose = () => this.scheduleRetry(socket);
    socket.onerror = () => socket.close();
  }

  private scheduleRetry(socket: WebSocket): void {
    if (this.socket !== socket || !this.started) {
      return;
    }

    this.socket = null;
    clearInterval(this.pingTimer);
    this.attempts++;
    // Uma falha isolada nem aparece na tela; só avisa se a segunda tentativa também cair.
    this.status.value = this.attempts > 1 ? 'offline' : 'connecting';
    const delay = Math.min(MAX_BACKOFF, 250 * 2 ** (this.attempts - 1));
    this.retryTimer = window.setTimeout(() => this.connect(), delay * (0.7 + Math.random() * 0.6));
  }

  private reconnectNow(): void {
    if (!this.started) {
      return;
    }

    if (!this.socket) {
      this.connect();
    } else {
      this.heartbeat();
    }
  }

  private heartbeat(): void {
    const socket = this.socket;
    if (socket && performance.now() - this.lastHeard > SILENCE_LIMIT) {
      // Conexão morta sem aviso: acontece quando o tablet troca de ponto de acesso.
      socket.onclose = null;
      socket.close();
      this.scheduleRetry(socket);
      return;
    }

    this.ping();
  }

  private ping(): void {
    this.send({ t: 'ping', c: performance.now() });
  }

  private send(message: unknown): void {
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify(message));
    }
  }

  private receive(message: { t: string } & Record<string, unknown>): void {
    switch (message.t) {
      case 'hello':
        if (this.epoch !== message.epoch) {
          this.epoch = message.epoch as string;
          this.revisions.clear();
        }

        this.status.value = 'online';
        break;

      case 'state': {
        const name = message.topic as string;
        const revision = message.rev as number;
        if (revision >= (this.revisions.get(name) ?? -1)) {
          this.revisions.set(name, revision);
          const state = this.topics.get(name);
          if (state) {
            state.value = message.data;
          }
        }

        break;
      }

      case 'pong':
        this.measureClock(message.c as number, message.s as number);
        break;

      case 'event':
        this.listeners.get(message.name as string)?.forEach((listener) => listener(message.data));
        break;

      case 'access-changed':
        this.listeners.get('access-changed')?.forEach((listener) => listener(undefined));
        break;
    }
  }

  /**
   * Quanto menor a ida e volta, menos dúvida sobre a hora do servidor; por isso vale a melhor
   * medida recente, e não a média, que os atrasos do Wi-Fi distorcem.
   */
  private measureClock(sentAt: number, serverTime: number): void {
    const now = performance.now();
    const roundTrip = now - sentAt;
    this.samples = this.samples.filter((s) => now - s.at < 60000).slice(-24);
    this.samples.push({ roundTrip, offset: serverTime + roundTrip / 2 - now, at: now });
    const best = this.samples.reduce((a, b) => (b.roundTrip < a.roundTrip ? b : a));
    this.offset = best.offset;
    this.roundTrip = best.roundTrip;
    if (!this.clockReady.value && this.samples.length >= 3) {
      this.clockReady.value = true;
    }
  }
}

export const realtime = new Realtime();
