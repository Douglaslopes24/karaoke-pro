import { signal } from '@preact/signals';
import { api } from '@/api';
import type { Page } from '@/protocol';
import { message } from '@/session';

const PAGE = 60;

/** Uma lista do servidor que cresce conforme a pessoa rola a tela. */
export class Listing<T extends { id: number }> {
  readonly items = signal<T[]>([]);
  readonly total = signal<number | null>(null);
  readonly error = signal<string | null>(null);
  private running: Promise<void> | null = null;

  /** @param url com os filtros, já com "?" quando houver algum. */
  constructor(private readonly url: string) {}

  get complete(): boolean {
    return this.total.value !== null && this.items.value.length >= this.total.value;
  }

  /** A próxima página. Quem pede enquanto outra ainda está vindo espera por ela. */
  async more(): Promise<void> {
    await (this.running ??
      (!this.complete &&
        this.load(this.items.value.length, (page) => {
          this.items.value = [...this.items.value, ...page.items];
          this.total.value = page.items.length === 0 ? this.items.value.length : page.total;
        })));
  }

  /** Relê o começo de uma lista que cresce pela frente. O que já tinha sido carregado continua na tela. */
  async refresh(): Promise<void> {
    await this.running;
    await this.load(0, (page) => {
      const older = this.items.value.filter((item) => !page.items.some((fresh) => fresh.id === item.id));
      this.items.value = page.items.length < PAGE ? page.items : [...page.items, ...older];
      this.total.value = page.total;
    });
  }

  /** Esquece tudo: algo mudou no meio da lista. */
  clear(): void {
    this.items.value = [];
    this.total.value = null;
  }

  private load(offset: number, show: (page: Page<T>) => void): Promise<void> {
    this.running = this.fetch(offset, show).finally(() => {
      this.running = null;
    });
    return this.running;
  }

  private async fetch(offset: number, show: (page: Page<T>) => void): Promise<void> {
    try {
      const page = await api.get<Page<T>>(`${this.url}${this.url.includes('?') ? '&' : '?'}limit=${PAGE}&offset=${offset}`);
      this.error.value = null;
      show(page);
    } catch (error) {
      this.error.value = message(error);
    }
  }
}
