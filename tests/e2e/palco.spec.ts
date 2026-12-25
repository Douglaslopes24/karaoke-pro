import { expect, test } from './karaoke.ts';
import { DISC_PAINTS_AT } from './samples.ts';
import { inkTiming, lyricLines, measureClock, median, videoError } from './sync.ts';

/** O que uma pessoa não percebe entre som e imagem. */
const TOGETHER = 45;

test('do PIN ao palco: o tablet escolhe, a televisão chama e a letra anda com a música', async ({ devices, remote }) => {
  const [tablet, phone, tv] = [await devices.tablet(), await devices.phone(), await devices.tv()];
  await expect(tv.getByRole('img', { name: 'Hoje tem karaokê' })).toBeVisible();

  await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
  const kinds = tablet.getByRole('group', { name: 'Mostrar' });
  await kinds.getByRole('button', { name: 'Com vídeo' }).click();
  await expect(tablet.locator('.song-main')).toHaveText([/Canção do Exílio/]);
  await kinds.getByRole('button', { name: 'Todas' }).click();
  await tablet.getByLabel('Buscar música').fill('marcha sol');
  await tablet.locator('.song-main', { hasText: 'Marcha Soldado' }).click();
  const sheet = tablet.getByRole('dialog', { name: 'Cantar' });
  await sheet.getByRole('button', { name: 'Novo' }).click();
  await sheet.getByLabel('Nome').fill('Marina');
  await sheet.getByRole('button', { name: 'Cadastrar' }).click();
  await expect(sheet.getByRole('button', { name: 'Marina' })).toHaveAttribute('aria-pressed', 'true');
  await sheet.getByRole('button', { name: 'Pôr na fila' }).click();
  await expect(tv.getByText('Marina, com Marcha Soldado')).toBeVisible();

  await tablet.getByRole('button', { name: 'Começar', exact: true }).click();
  await expect(tv.getByText('Agora no palco')).toBeVisible();
  await expect(tv.getByRole('img', { name: 'Marina' })).toBeVisible();
  await expect(tv.getByText('começa em')).toBeVisible();
  await tablet.getByRole('button', { name: 'Começar', exact: true }).click();
  await expect(tv.locator('.announce')).toHaveCount(0);
  await expect(tv.locator('.lyric-row').first()).toHaveText(/Marcha, soldado/);

  const clock = await measureClock(tv);
  const ink = await inkTiming(tv, await remote.stage(), await lyricLines(remote), clock, 8);
  expect(ink.length, 'fileiras acompanhadas').toBeGreaterThanOrEqual(3);
  expect(Math.abs(median(ink.map((i) => i.late))), JSON.stringify(ink)).toBeLessThan(TOGETHER);

  await phone.getByRole('button', { name: 'Pausar' }).click();
  await expect(tv.getByRole('status')).toContainText('Pausa');
  await expect(tablet.locator('.deck-label')).toHaveText('Em pausa');
  await tablet.getByRole('button', { name: 'Continuar' }).click();
  await expect(tv.getByText('Pausa')).toHaveCount(0);
  await tablet.getByRole('button', { name: 'Pular para a próxima' }).click();
  await expect(tv.getByRole('img', { name: 'Hoje tem karaokê' })).toBeVisible();
});

test('o vídeo anda com a música, mesmo depois de pular, pausar e recarregar a tela', async ({ devices, remote }) => {
  const tv = await devices.tv();
  await remote.queue('Canção do Exílio');
  await remote.perform();
  await expect(tv.locator('.announce')).toHaveCount(0);
  let clock = await measureClock(tv);
  const check = async (moment: string, seconds = 1.5) => {
    const { frames, typical } = await videoError(tv, remote, clock, seconds);
    expect(frames, `quadros lidos ${moment}`).toBeGreaterThan(10);
    expect(Math.abs(typical), `imagem ${typical.toFixed(0)} ms fora do som ${moment}`).toBeLessThan(TOGETHER);
  };
  await tv.waitForTimeout(1200);
  await check('no começo');

  await remote.call('POST', '/api/stage/seek', { positionMs: 14_000 });
  await tv.waitForTimeout(1200);
  await check('depois de pular');

  await remote.call('POST', '/api/stage/pause');
  await tv.waitForTimeout(800);
  await check('na pausa', 0.5);
  await remote.call('POST', '/api/stage/play');
  await tv.waitForTimeout(1200);
  await check('ao continuar');

  await tv.reload();
  await expect(tv.locator('.performance')).toBeVisible();
  clock = await measureClock(tv);
  await tv.waitForTimeout(1200);
  await check('depois de recarregar');
});

test('no dueto cada voz tem o seu nome e o seu lado', async ({ devices, remote }) => {
  const tv = await devices.tv();
  await remote.queue('Ode à Alegria', ['Bia', 'Rui'], { mode: 'duet', duet: 'parts' });
  await remote.call('POST', '/api/stage/play');
  await expect(tv.getByRole('img', { name: 'Bia e Rui' })).toBeVisible();
  await expect(tv.getByText('dueto a duas vozes')).toBeVisible();
  await remote.call('POST', '/api/stage/play');
  await expect(tv.locator('.lyric.voice-first .who').first()).toHaveText('Bia');
  await expect(tv.locator('.lyric.voice-second .who').first()).toHaveText('Rui');

  const first = (await tv.locator('.voice-first .lyric-row').first().boundingBox())!;
  const second = (await tv.locator('.voice-second .lyric-row').first().boundingBox())!;
  expect(first.x).toBeLessThan(120);
  expect(second.x + second.width).toBeGreaterThan(1280 - 120);
});

test('o disco de karaokê aparece na televisão no tempo certo', async ({ devices, remote }) => {
  const tv = await devices.tv();
  await remote.queue('Disco');
  await remote.perform();
  const pixel = () =>
    tv.locator('.cdg canvas').evaluate((canvas: HTMLCanvasElement) => {
      const copy = document.createElement('canvas').getContext('2d', { willReadFrequently: true })!;
      copy.drawImage(canvas, canvas.width / 2, canvas.height / 2, 1, 1, 0, 0, 1, 1);
      return [...copy.getImageData(0, 0, 1, 1).data];
    });
  await remote.call('POST', '/api/stage/pause');
  await remote.call('POST', '/api/stage/seek', { positionMs: DISC_PAINTS_AT * 1000 - 1000 });
  await expect.poll(pixel).toEqual([0, 0, 170, 255]);
  await remote.call('POST', '/api/stage/seek', { positionMs: DISC_PAINTS_AT * 1000 + 1000 });
  await expect.poll(pixel).toEqual([255, 221, 0, 255]);
  await remote.call('POST', '/api/stage/seek', { positionMs: DISC_PAINTS_AT * 1000 - 1000 });
  await expect.poll(pixel).toEqual([0, 0, 170, 255]);
  await expect(tv.locator('.cdg')).toHaveCSS('background-color', 'rgb(0, 0, 170)');
});

test('a televisão obedece na hora aos ajustes do painel', async ({ devices, remote }) => {
  const [panel, tv] = [await devices.panel(), await devices.tv()];
  await remote.queue('Noite Feliz');
  await remote.perform();
  const size = () => tv.locator('.lyrics-column').evaluate((column) => parseFloat(getComputedStyle(column).fontSize));
  await expect(tv.locator('.lyric-row').first()).toBeVisible();
  const normal = await size();

  await panel.getByRole('link', { name: 'Televisão' }).click();
  await panel.getByLabel('Tamanho da letra').fill('130');
  await expect.poll(size).toBeCloseTo(normal * 1.3, 0);
  await panel.getByLabel('Margem da tela').fill('5');
  await expect.poll(async () => (await tv.locator('.program').boundingBox())!.x).toBeGreaterThan(1280 * 0.05);
  await panel.getByLabel('Tamanho da letra').fill('100');
  await panel.getByLabel('Margem da tela').fill('0');
  await expect.poll(size).toBeCloseTo(normal, 0);
});
