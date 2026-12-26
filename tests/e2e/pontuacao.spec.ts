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

test('no tablet a nota anda com a música, e o resultado mostra de onde ela saiu', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb');
  await karaoke.room('cantar 1 15 0');
  const [tablet, phone] = [await devices.tablet(), await devices.phone()];
  await remote.queue('Escala', ['Bia']);
  await remote.perform();

  await expect(tablet.locator('.deck-label')).toHaveText(/^No palco · \d+,\d$/, { timeout: 12_000 });
  await phone.getByRole('button', { name: 'Abrir os controles do palco' }).click();
  const live = phone.getByRole('region', { name: 'Nota até agora' });
  await expect(live).toContainText('Bia');
  await expect(live).toContainText(/Afinação\d+/);

  // O celular vai da folha do palco direto ao resultado.
  await phone.getByRole('button', { name: 'Ver o resultado' }).click({ timeout: 25_000 });
  const performed = await remote.lastPerformance();
  const total = points(performed.voices[0]!.total);
  await expect(phone.getByRole('heading', { name: 'Resultado' })).toBeVisible();
  await expect(phone.getByRole('dialog')).toHaveCount(0);
  await expect(phone.locator('.placard .total')).toHaveText(total);
  await expect(phone.locator('.placard')).toContainText('Bia');

  // No tablet, o mesmo resultado pelo placar.
  await tablet.getByRole('navigation', { name: 'Principal' }).getByRole('button', { name: 'Placar' }).click();
  await tablet.getByRole('button', { name: 'Apresentações' }).click();
  await tablet.getByRole('button', { name: new RegExp(`Escala.*Bia.*${total}`) }).first().click();
  await expect(tablet.locator('.placard .total')).toHaveText(total);
  const verses = tablet.getByRole('slider', { name: 'Nota de cada verso' });
  await verses.press('Home');
  await expect(tablet.getByText('verso 1 de 4')).toBeVisible();
  await verses.press('ArrowRight');
  await expect(tablet.getByText('verso 2 de 4')).toBeVisible();
  const notes = tablet.getByRole('slider', { name: /^A voz sobre a melodia/ });
  await notes.press('ArrowRight');
  await expect(notes).toHaveAttribute('aria-valuetext', /^Acertou, .* 1\d centésimos acima do tom, /);
  await expect(tablet.locator('.tip')).toContainText('acima do tom');

  await tablet.getByRole('button', { name: 'Tabelas' }).click();
  await expect(tablet.getByRole('table')).toHaveCount(4);
  await tablet.getByRole('button', { name: 'Conferir a nota' }).click();
  await expect(tablet.getByRole('status')).toHaveText('Conferida: a conta deu a mesma nota.');
});

test('o painel muda as regras e as telas obedecem', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb');
  await karaoke.room('cantar 1 0 0');
  const [panel, tablet, tv] = [await devices.panel(), await devices.tablet(), await devices.tv()];
  try {
    await panel.getByRole('link', { name: 'Pontuação' }).click();
    await panel.getByRole('switch', { name: 'Melodia na televisão' }).click();
    await panel.getByRole('switch', { name: 'Nota durante a música' }).click();
    await panel.getByRole('button', { name: 'Exigente' }).click();
    await expect(panel.getByRole('slider', { name: 'Folga no tom' })).toHaveValue('20');
    await expect.poll(() => remote.call('GET', '/api/settings/scoring')).toMatchObject({ showNotes: false, showLiveScore: false, pitchTolerance: 20, rhythmTolerance: 50 });

    await remote.queue('Escala', ['Bia']);
    await remote.perform();
    await expect.poll(async () => (await remote.stage()).position?.ms ?? 0, { timeout: 15_000 }).toBeGreaterThan(9000);
    await expect(tv.locator('.lyric-row').first()).toBeVisible();
    await expect(tv.locator('.lane')).toHaveCount(0);
    await expect(tv.locator('.live-total')).toHaveCount(0);
    await expect(tablet.locator('.deck-label')).toHaveText('No palco');

    // O suspense acaba no fim: o resultado aparece em todo lugar.
    await expect(tv.locator('.result .total')).toBeVisible({ timeout: 20_000 });
    const total = points((await remote.lastPerformance()).voices[0]!.total);
    await expect(tablet.locator('.deck-label')).toHaveText(`Resultado · ${total}`);
    const latest = panel.locator('.score-line', { hasText: 'Escala' }).first();
    await expect(latest).toContainText(total);
    await latest.getByRole('button', { name: 'Conferir a nota de Escala' }).click();
    await expect(latest.getByRole('status')).toHaveText('Conferida: a conta deu a mesma nota.');

    // Desligada, a música diz que não vale pontos antes de alguém escolher.
    await remote.clear();
    await panel.getByRole('switch', { name: 'Dar nota a quem canta' }).click();
    await expect.poll(async () => (await remote.call<{ enabled: boolean }>('GET', '/api/settings/scoring')).enabled).toBe(false);
    await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
    await tablet.locator('.song-main', { hasText: 'Escala' }).click();
    await expect(tablet.getByRole('dialog', { name: 'Cantar' })).toContainText('a pontuação está desligada nesta festa');
  } finally {
    await remote.call('PATCH', '/api/settings/scoring', { enabled: true, showNotes: true, showLiveScore: true, pitchTolerance: 30, rhythmTolerance: 80 });
  }
});

test('recomeçar no meio do canto troca a faixa pintada por uma limpa, sem erro na televisão', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb');
  await karaoke.room('cantar 1 0 0');
  const tv = await devices.tv();
  // O aviso do palco chega um pouco antes dos outros: a faixa sai sozinha da tela, ainda pintada.
  await tv.routeWebSocket(/\/ws/, (page) => {
    const server = page.connectToServer();
    server.onMessage((message) => {
      if (String(message).includes('"topic":"stage"')) {
        page.send(message);
      } else {
        setTimeout(() => page.send(message), 60);
      }
    });
  });
  await tv.reload();
  await remote.queue('Escala', ['Bia']);
  await remote.perform();
  for (let i = 0; i < 3; i++) {
    await expect(tv.locator('.lane-tip[data-on]').first()).toBeVisible();
    await remote.call('POST', '/api/stage/restart');
    await expect(tv.locator('.lane-tip[data-on]')).toHaveCount(0);
  }
});
