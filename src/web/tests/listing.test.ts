import { afterEach, describe, expect, it, vi } from 'vitest';
import { Listing } from '@/listing';

vi.mock('@/session', () => ({ message: (error: Error) => error.message }));

/** Um servidor com estes números, nesta ordem. */
function serve(all: () => number[]) {
  const asked: string[] = [];
  vi.stubGlobal('fetch', (path: string) => {
    asked.push(path);
    const { searchParams } = new URL(path, 'http://karaoke.local');
    const last = searchParams.get('after');
    const from = last ? all().indexOf(Number(last)) + 1 : Number(searchParams.get('offset'));
    const items = all().slice(from, from + Number(searchParams.get('limit')));
    return Promise.resolve(new Response(JSON.stringify({ total: all().length, items: items.map((id) => ({ id })) })));
  });
  return asked;
}

/** De 1 em diante, do maior para o menor: como um histórico, em que o novo vem na frente. */
const newestFirst = (count: number) => Array.from({ length: count }, (_, i) => count - i);
const upTo = (last: number, step = 1) => Array.from({ length: last / step }, (_, i) => (i + 1) * step);
const ids = (listing: Listing<{ id: number }>) => listing.items.value.map((item) => item.id);

describe('lista que cresce com a rolagem', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('pede uma página de cada vez e para quando acaba', async () => {
    const asked = serve(() => newestFirst(130));
    const listing = new Listing<{ id: number }>('/api/performances?song=3');
    await Promise.all([listing.more(), listing.more()]);
    expect(ids(listing)).toHaveLength(60);
    await listing.more();
    await listing.more();
    await listing.more();
    expect(ids(listing)).toEqual(newestFirst(130));
    expect(asked).toEqual([0, 60, 120].map((offset) => `/api/performances?song=3&limit=60&offset=${offset}`));
  });

  it('o que chega pela frente entra sem repetir nem perder o resto', async () => {
    let count = 100;
    serve(() => newestFirst(count));
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    await listing.more();
    count = 102;
    await listing.refresh(1);
    await listing.more();
    expect(ids(listing)).toEqual(newestFirst(102));
    expect(listing.complete).toBe(true);
  });

  it('uma novidade que chega no meio de uma página não se perde nem repete ninguém', async () => {
    let count = 100;
    serve(() => newestFirst(count));
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    count = 101;
    await listing.more();
    expect(new Set(ids(listing)).size).toBe(ids(listing).length);
    const page = listing.more();
    count = 102;
    await Promise.all([page, listing.refresh(1)]);
    await listing.more();
    expect(ids(listing)).toEqual(newestFirst(102));
  });

  it('relê tudo o que já estava na tela e só troca quando chegou inteiro', async () => {
    let all = upTo(600, 2);
    const asked = serve(() => all);
    const listing = new Listing<{ id: number }>('/api/songs', true);
    await listing.refresh(1);
    for (let i = 0; i < 4; i++) {
      await listing.more();
    }

    const before = ids(listing);
    all = upTo(600);
    asked.length = 0;
    const seen = new Set<number>();
    const stop = listing.items.subscribe((items) => void seen.add(items.length));
    await listing.refresh(2);
    stop();
    expect(before).toEqual(upTo(600, 2));
    expect(ids(listing)).toEqual(upTo(300));
    expect([...seen]).toEqual([300]);
    expect(asked).toEqual(['/api/songs?limit=200&offset=0', '/api/songs?limit=100&offset=200&after=200']);
  });

  it('na mesma versão não pede de novo, e uma mudança durante a leitura é lida depois', async () => {
    let all = [1, 2];
    const asked = serve(() => all);
    const listing = new Listing<{ id: number }>('/api/songs', true);
    await Promise.all([listing.refresh(1), listing.refresh(1)]);
    expect(asked).toHaveLength(1);
    const first = listing.refresh(2);
    all = [1, 2, 3];
    await Promise.all([first, listing.refresh(3)]);
    expect(ids(listing)).toEqual([1, 2, 3]);
  });

  it('quem está no meio não perde o lugar: fica a lista antiga, que segue dali', async () => {
    let all = upTo(9000, 100);
    serve(() => all);
    const listing = new Listing<{ id: number }>('/api/songs', true);
    await listing.refresh(1);
    const place = { id: 5000, top: 40 };
    all = upTo(9000);
    await listing.refresh(2, () => place);
    expect(ids(listing)).toEqual(upTo(6000, 100));
    expect(listing.place).toBeNull();
    await listing.more();
    expect(ids(listing).slice(59, 62)).toEqual([6000, 6001, 6002]);
    // De volta ao começo, não há mais lugar a perder.
    await listing.refresh(2);
    expect(ids(listing).slice(0, 3)).toEqual([1, 2, 3]);
  });

  it('a lista que já tinha acabado continua quando entram outras depois dela', async () => {
    let all = [100, 5000, 5001];
    serve(() => all);
    const listing = new Listing<{ id: number }>('/api/songs', true);
    await listing.refresh(1);
    expect(listing.complete).toBe(true);
    all = upTo(9000);
    await listing.refresh(2, () => ({ id: 5000, top: 40 }));
    expect(listing.total.value).toBe(9000);
    await listing.more();
    expect(ids(listing).slice(0, 5)).toEqual([100, 5000, 5001, 5002, 5003]);
  });

  it('se quem está no alto da tela continua na lista, ela muda em volta dele', async () => {
    let all = upTo(400, 4);
    serve(() => all);
    const listing = new Listing<{ id: number }>('/api/songs', true);
    await listing.refresh(1);
    all = upTo(400, 2);
    const place = { id: 100, top: 40 };
    await listing.refresh(2, () => place);
    expect(ids(listing)).toEqual(upTo(120, 2));
    expect(listing.place).toBe(place);
  });

  it('a lista que diminuiu no servidor diminui na tela', async () => {
    let count = 5;
    serve(() => newestFirst(count));
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.more();
    count = 3;
    await listing.refresh(1);
    expect(ids(listing)).toEqual([3, 2, 1]);
  });

  it('sem conexão guarda o aviso, e a tentativa seguinte limpa', async () => {
    vi.stubGlobal('fetch', () => Promise.reject(new TypeError('rede')));
    const listing = new Listing<{ id: number }>('/api/performances');
    await listing.refresh(1);
    expect(listing.error.value).toContain('Sem conexão');
    expect(listing.total.value).toBeNull();
    serve(() => [2, 1]);
    await listing.refresh(1);
    expect(listing.error.value).toBeNull();
    expect(ids(listing)).toEqual([2, 1]);
  });
});
