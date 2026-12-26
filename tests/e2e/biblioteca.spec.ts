import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import type { Page } from '@playwright/test';
import { fillLibrary, Reading, writeSong } from './biblioteca.ts';
import { expect, type Karaoke, type Remote, test } from './karaoke.ts';

const folders: string[] = [];
test.afterAll(() => Promise.all(folders.map((folder) => rm(folder, { recursive: true, force: true }))));

/** Acrescenta uma pasta com tantas músicas, e mais uma com este nome, e espera o karaokê ler. */
async function addFolder(karaoke: Karaoke, songs: number, title?: string): Promise<void> {
  const folder = await mkdtemp(join(tmpdir(), 'karaokepro-pasta-'));
  folders.push(folder);
  await fillLibrary(folder, songs);
  if (title) {
    await writeSong(folder, 'Banda Nova', title);
  }

  const reading = new Reading(await karaoke.owner());
  await reading.add(folder);
  reading.close();
}

const titles = (page: Page) => page.locator('.song-rows li strong').allTextContents();

async function stored(remote: Remote, query: string): Promise<string[]> {
  return (await remote.call<{ items: { title: string }[] }>('GET', `/api/songs?${query}`)).items.map((song) => song.title);
}

/** O que se vê logo abaixo do cabeçalho da lista, e a que altura. */
const topRow = (page: Page) =>
  page.locator('.content').evaluate((content) => {
    const edge = content.querySelector('.catalog-header')!.getBoundingClientRect().bottom;
    const row = [...content.querySelectorAll('.song-rows li')].find((item) => item.getBoundingClientRect().top >= edge)!;
    return { title: row.querySelector('strong')!.textContent, height: Math.round(row.getBoundingClientRect().top) };
  });

/** A mesma música na mesma altura. Um ponto é o arredondamento da rolagem. */
async function expectToStay(page: Page, before: { title: string | null; height: number }): Promise<void> {
  const now = await topRow(page);
  expect(now.title).toBe(before.title);
  expect(Math.abs(now.height - before.height)).toBeLessThanOrEqual(1);
}

/** A claridade média da capa de uma música, de 0 a 255, tirada da imagem da tela. */
async function coverLight(page: Page, title: string): Promise<number> {
  const cover = page.locator('.song-rows li').filter({ hasText: title }).locator('.poster');
  const picture = (await cover.screenshot()).toString('base64');
  return page.evaluate(async (data) => {
    const image = await createImageBitmap(new Blob([Uint8Array.from(atob(data), (c) => c.charCodeAt(0))]));
    const canvas = new OffscreenCanvas(image.width, image.height).getContext('2d')!;
    canvas.drawImage(image, 0, 0);
    const { data: pixels } = canvas.getImageData(0, 0, image.width, image.height);
    return pixels.reduce((sum, value, i) => sum + (i % 4 === 3 ? 0 : value), 0) / (pixels.length * 0.75);
  }, picture);
}

const scrollTo = (page: Page, top: number) => page.locator('.content').evaluate((content, height) => content.scrollTo(0, height), top);

/** Como o karaokê põe os títulos em ordem: sem acento e sem diferença de maiúsculas. */
const sortKey = (title: string) => title.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();

test('músicas chegam aos montes e quem está escolhendo não perde o lugar', async ({ devices, karaoke, remote }) => {
  await addFolder(karaoke, 150);
  const tablet = await devices.tablet();
  await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
  await expect.poll(() => titles(tablet)).toHaveLength(60);
  await scrollTo(tablet, 3200);
  await expect.poll(() => titles(tablet)).toHaveLength(120);
  await scrollTo(tablet, 5000);
  const before = await topRow(tablet);
  expect(await coverLight(tablet, before.title!)).toBeGreaterThan(80);

  // Poucas novas, uma delas logo acima da que a pessoa está olhando: a lista muda em volta dela.
  await addFolder(karaoke, 30, before.title!.slice(0, -1).trim());
  await expect.poll(() => titles(tablet)).toEqual(await stored(remote, 'limit=120'));
  await expectToStay(tablet, before);

  // Milhares: na lista nova esta altura já é outra coisa. Fica tudo como estava, e a rolagem segue dali.
  await addFolder(karaoke, 3000);
  await tablet.waitForTimeout(500);
  await expectToStay(tablet, before);
  await scrollTo(tablet, 7500);
  await expect.poll(async () => (await titles(tablet)).length).toBeGreaterThan(130);
  const keys = (await titles(tablet)).map(sortKey);
  expect(keys).toEqual([...keys].sort());

  // De volta ao começo, a lista é a nova.
  await scrollTo(tablet, 0);
  const first = await stored(remote, 'limit=5');
  await expect.poll(async () => (await titles(tablet)).slice(0, 5)).toEqual(first);
});

test('outra letra e outra busca começam do começo, sem a tela piscar', async ({ devices, karaoke, remote }) => {
  await addFolder(karaoke, 400);
  const tablet = await devices.tablet();
  await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
  await expect.poll(() => titles(tablet)).toHaveLength(60);
  await tablet.evaluate(() => {
    const seen = ((window as any).fewest = { rows: 60 });
    const look = () => {
      seen.rows = Math.min(seen.rows, document.querySelectorAll('.song-rows li').length);
      requestAnimationFrame(look);
    };
    look();
  });

  const isAtStart = () => tablet.locator('.content').evaluate((content) => content.scrollTop === 0);
  await scrollTo(tablet, 2500);
  await tablet.getByRole('group', { name: 'Inicial' }).getByRole('button', { name: 'C', exact: true }).click();
  await expect.poll(() => titles(tablet)).toEqual(await stored(remote, 'letter=c'));
  expect(await isAtStart()).toBe(true);
  await scrollTo(tablet, 600);
  await tablet.getByRole('button', { name: 'Todas', exact: true }).last().click();
  await expect.poll(async () => (await titles(tablet)).slice(0, 5)).toEqual(await stored(remote, 'limit=5'));
  expect(await isAtStart()).toBe(true);

  await scrollTo(tablet, 1500);
  await tablet.getByLabel('Buscar música').pressSequentially('exilio', { delay: 90 });
  await expect.poll(() => titles(tablet)).toEqual(['Canção do Exílio']);
  // O quadro com a lista nova pode ainda não ter sido pintado. Uma lista que ficou vazia continua contada.
  await expect.poll(() => tablet.evaluate(() => (window as any).fewest.rows)).toBe(1);
});

test('artistas aparecem conforme a rolagem, e a favorita some da tela quando deixa de ser', async ({ devices, karaoke, remote }) => {
  await addFolder(karaoke, 900);
  const tablet = await devices.tablet();
  await tablet.getByRole('button', { name: 'Artistas', exact: true }).click();
  const names = tablet.locator('.artists strong');
  await expect(names).toHaveCount(60);
  await scrollTo(tablet, 100_000);
  await expect.poll(() => names.count()).toBeGreaterThan(60);
  const keys = (await names.allTextContents()).map(sortKey);
  expect(new Set(keys).size).toBe(keys.length);

  await tablet.getByRole('button', { name: 'Favoritas', exact: true }).click();
  await expect(tablet.getByText('Nenhuma favorita ainda')).toBeVisible();
  await tablet.getByRole('button', { name: 'Artistas', exact: true }).click();
  const { id } = await remote.song('Escala');
  await remote.call('PUT', `/api/songs/${id}/favorite`, {});
  // Marcada em outro aparelho, aparece neste quando a pessoa abre a tela.
  await tablet.getByRole('button', { name: 'Favoritas', exact: true }).click();
  await tablet.getByRole('button', { name: 'Escala Banda Teste' }).click();
  await tablet.getByRole('button', { name: 'Tirar Escala das favoritas' }).click();
  await expect(tablet.getByText('Nenhuma favorita ainda')).toBeAttached();
});
