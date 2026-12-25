import { expect, plug, test } from './karaoke.ts';

// Os microfones simulados cantam a melodia da música que está no palco.
test.use({ isRehearsal: true });

const points = (total: number | null) => total!.toFixed(1).replace('.', ',');

test('no duelo cada voz pinta a melodia, a nota sai ao vivo e o cartaz diz quem venceu', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb', 'interface');
  await karaoke.room('cantar 1 0 0');
  await karaoke.room('cantar 2 70 0');
  const tv = await devices.tv();
  await remote.queue('Escala', ['Bia', 'Rui'], { mode: 'duel' });
  await remote.queue('Noite Feliz', ['Carol']);
  await remote.perform();

  // A melodia está na tela, e cada voz é desenhada enquanto canta.
  await expect(tv.locator('.lane canvas').first()).toBeVisible();
  await expect(tv.locator('.lane-tip.ink-first[data-on]').first()).toBeVisible();
  await expect(tv.locator('.lane-tip.ink-second[data-on]').first()).toBeVisible();
  const inked = () => tv.locator('.lane canvas').first().evaluate((canvas: HTMLCanvasElement) => {
    const copy = new OffscreenCanvas(canvas.width, canvas.height).getContext('2d', { willReadFrequently: true })!;
    copy.drawImage(canvas, 0, 0);
    const { data } = copy.getImageData(0, 0, canvas.width, canvas.height);
    let [yellow, blue] = [0, 0];
    for (let i = 0; i < data.length; i += 4) {
      const [r, g, b, a] = [data[i]!, data[i + 1]!, data[i + 2]!, data[i + 3]!];
      yellow += a > 200 && r > 200 && b < 90 ? 1 : 0;
      blue += a > 200 && b > 200 && r < 160 && g > 150 ? 1 : 0;
    }

    return { yellow, blue };
  });
  await expect.poll(async () => (await inked()).yellow).toBeGreaterThan(400);
  expect((await inked()).blue).toBeGreaterThan(50);

  const live = tv.locator('.live-total');
  await expect(live).toHaveCount(2, { timeout: 12_000 });
  const [bia, rui] = (await live.allInnerTexts()).map(Number) as [number, number];
  expect(bia).toBeGreaterThan(rui + 10);

  const result = tv.locator('.result');
  await expect(result.getByText('Venceu')).toBeVisible({ timeout: 20_000 });
  const performed = await remote.lastPerformance();
  expect(performed.song.title).toBe('Escala');
  expect(performed.winner).toBe(0);
  for (const { total } of performed.voices) {
    await expect(result.getByRole('img', { name: `${points(total)} pontos` })).toBeVisible();
  }

  await expect(result.locator('.corner').first()).toContainText('Bia');
  await expect(result.getByText('Verso a verso')).toBeVisible();
  await expect(result.getByText('Carol, com Noite Feliz')).toBeVisible();
  // O número que sobe termina no valor guardado.
  await expect(result.locator('.corner .total').first()).toHaveText(points(performed.voices[0]!.total));

  // A próxima é chamada por cima do resultado.
  await remote.call('POST', '/api/stage/skip', { take: (await remote.stage()).take });
  await expect(tv.getByRole('img', { name: 'Carol' })).toBeVisible();
  await expect(result).toHaveCount(0);
});
