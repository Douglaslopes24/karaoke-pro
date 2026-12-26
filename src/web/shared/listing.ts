import { signal } from '@preact/signals';
import { useRef } from 'preact/hooks';
import { api } from './api';
import type { Page } from './protocol';
import { message } from './session';

const PAGE = 60;
/** O máximo que o servidor entrega de uma vez. */
const LARGEST = 200;

/** Um item e a altura dele na tela. */
export interface Place {
  id: number;
  top: number;
}

/** Uma lista do servidor que cresce conforme a pessoa rola a tela. */
export class Listing<T extends { id: number }> {
  readonly items = signal<T[]>([]);
  readonly total = signal<number | null>(null);
  readonly error = signal<string | null>(null);
  /** Quem tem de continuar na mesma altura depois da última troca. */
  place: Place | null = null;
  private version: unknown = Symbol('nunca lida');
  private running: Promise<void> | null = null;

  /**
   * @param url com os filtros, já com "?" quando houver algum.
   * @param isByName em ordem de nome, em que as novidades entram no meio: a página seguinte começa depois do
   * último item, e não numa posição que já pode ser de outro.
   */
  constructor(
    private readonly url: string,
    private readonly isByName = false,
  ) {}

  get complete(): boolean {
    return this.total.value !== null && this.items.value.length >= this.total.value;
  }

  /** A próxima página. Quem pede enquanto outra ainda está vindo espera por ela. */
  async more(): Promise<void> {
    await (this.running ??
      (!this.complete &&
        this.run(async () => {
          const items = this.items.peek();
          const page = await this.read(items, PAGE);
          this.items.value = join(items, page.items);
          this.total.value = page.items.length === 0 ? items.length : page.total;
        })));
  }

  /**
   * Relê tudo o que já estava carregado e troca de uma vez: a tela não se esvazia.
   * @param version muda quando a lista muda no servidor. Se ela já foi lida nesta versão, não há o que fazer.
   * @param find quem está no alto da tela, ou nada, se a pessoa está no começo da lista. Quando ele não aparece
   * no que foi relido (entraram milhares antes dele), fica a lista antiga: ninguém perde o lugar.
   */
  async refresh(version: unknown, find: () => Place | null = () => null): Promise<void> {
    while (this.running) {
      await this.running;
    }

    if (this.version === version) {
      return;
    }

    await this.run(async () => {
      const wanted = Math.max(PAGE, this.items.peek().length);
      let items: T[] = [];
      let before: number;
      let total: number;
      do {
        const page = await this.read(items, Math.min(LARGEST, wanted - items.length));
        before = items.length;
        items = join(items, page.items);
        total = page.total;
      } while (items.length > before && items.length < Math.min(wanted, total));

      const place = find();
      if (!place || items.some((item) => item.id === place.id)) {
        this.place = place;
        this.items.value = items;
        this.version = version;
      }

      this.total.value = total;
    });
  }

  private run(load: () => Promise<void>): Promise<void> {
    this.running = load().then(
      () => {
        this.running = null;
        this.error.value = null;
      },
      (error: unknown) => {
        this.running = null;
        this.error.value = message(error);
      },
    );
    return this.running;
  }

  private read(shown: readonly T[], limit: number): Promise<Page<T>> {
    const query = new URLSearchParams({ limit: String(limit), offset: String(shown.length) });
    const last = shown[shown.length - 1];
    if (this.isByName && last) {
      query.set('after', String(last.id));
    }

    return api.get(`${this.url}${this.url.includes('?') ? '&' : '?'}${query}`);
  }
}

/** Uma novidade que entra entre duas páginas empurra as outras: a mesma pode vir nas duas. */
function join<T extends { id: number }>(items: T[], next: T[]): T[] {
  const known = new Set(items.map((item) => item.id));
  return [...items, ...next.filter((item) => !known.has(item.id))];
}

/** A lista a mostrar: enquanto uma nova não chega, a anterior continua na tela e nada pisca. */
export function useShown<T extends { id: number }>(list: Listing<T>): Listing<T> {
  const shown = useRef(list);
  if (list.total.value !== null || list.error.value !== null) {
    shown.current = list;
  }

  return shown.current;
}
