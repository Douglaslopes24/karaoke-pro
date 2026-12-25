import { afterEach, describe, expect, it, vi } from 'vitest';
import { Listing } from '../controle/listing';

vi.mock('@/session', () => ({ message: (error: Error) => error.message }));

/** Um servidor com os números de 1 em diante, do maior para o menor. */
function serve(count: () => number) {
  const asked: string[] = [];
  vi.stubGlobal('fetch', (path: string) => {
    asked.push(path);
    const { searchParams } = new URL(path, 'http://karaoke.local');
    const [limit, offset] = [Number(searchParams.get('limit')), Number(searchParams.get('offset'))];
    const all = Array.from({ length: count() }, (_, i) => ({ id: count() - i }));
    return Promise.resolve(new Response(JSON.stringify({ total: all.length, items: all.slice(offset, offset + limit) })));
  });
  return asked;
}

const ids = (listing: Listing<{ id: number }>) => listing.items.value.map((item) => item.id);

describe('lista que cresce com a rolagem', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('pede uma página de cada vez e para quando acaba', async () => {
    const asked = serve(() => 130);
    const listing = new Listing<{ id: number }>('/api/performances?song=3');
    await Promise.all([listing.more(), listing.more()]);
    expect(ids(listing)).toHaveLength(60);
    await listing.more();
    await listing.more();
    await listing.more();
    expect(ids(listing)).toEqual(Array.from({ length: 130 }, (_, i) => 130 - i));
    expect(asked).toEqual([0, 60, 120].map((offset) => `/api/performances?song=3&limit=60&offset=${offset}`));
  });

  it('o que chega pela frente entra sem repetir nem perder o resto', async () => {
    let count = 100;
    serve(() => count);
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    await listing.more();
    count = 102;
    await listing.refresh();
    expect(ids(listing)).toEqual(Array.from({ length: 102 }, (_, i) => 102 - i));
    expect(listing.complete).toBe(true);
  });

  it('uma novidade que chega no meio de uma página não se perde', async () => {
    let count = 100;
    serve(() => count);
    const listing = new Listing<{ id: number }>('/api/performances');
    const page = listing.more();
    count = 101;
    await Promise.all([page, listing.refresh()]);
    expect(ids(listing)[0]).toBe(101);
    expect(new Set(ids(listing)).size).toBe(ids(listing).length);
  });

  it('a lista que diminuiu no servidor diminui na tela', async () => {
    let count = 5;
    serve(() => count);
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    count = 3;
    await listing.refresh();
    expect(ids(listing)).toEqual([3, 2, 1]);
  });

  it('sem conexão guarda o aviso, e a tentativa seguinte limpa', async () => {
    vi.stubGlobal('fetch', () => Promise.reject(new TypeError('rede')));
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    expect(listing.error.value).toContain('Sem conexão');
    expect(listing.total.value).toBeNull();
    serve(() => 2);
    await listing.more();
    expect(listing.error.value).toBeNull();
    expect(ids(listing)).toEqual([2, 1]);
  });
});
