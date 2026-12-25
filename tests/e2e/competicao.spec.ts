import { expect, plug, test } from './karaoke.ts';

// Os microfones simulados cantam a melodia da música que está no palco.
test.use({ isRehearsal: true });

const points = (total: number | null) => total!.toFixed(1).replace('.', ',');

test('do sorteio ao campeão: o tablet monta a chave e um microfone só decide a final, uma voz de cada vez', async ({ devices, remote, karaoke }) => {
  test.setTimeout(90_000);
  await plug(karaoke, 'usb');
  await Promise.all(['Bia', 'Rui'].map((name) => remote.person(name)));
  const [tablet, tv] = [await devices.tablet(), await devices.tv()];
  await tablet.getByRole('navigation', { name: 'Principal' }).getByRole('button', { name: 'Placar' }).click();
  await tablet.getByRole('button', { name: 'Competições' }).click();
  await tablet.getByRole('button', { name: 'Nova competição' }).click();
  await tablet.getByRole('textbox', { name: 'Nome' }).fill('Copa');
  await tablet.getByRole('button', { name: 'Mata-mata' }).click();
  await tablet.getByRole('button', { name: 'Bia' }).click();
  await tablet.getByRole('button', { name: 'Rui' }).click();
  await tablet.getByRole('button', { name: 'Sortear a chave' }).click();
  await expect(tablet.getByRole('heading', { name: 'Copa' })).toBeVisible();

  // A chave já está na parede; do confronto, o tablet vai ao cardápio e volta com a música na fila.
  await expect(tv.locator('.board', { hasText: 'Copa' })).toContainText('Final', { timeout: 16_000 });
  await tablet.locator('.match').getByRole('button', { name: 'Escolher música' }).click();
  await expect(tablet.getByText('Escolhendo para')).toContainText(/(Bia e Rui|Rui e Bia) · duelo/);
  await tablet.locator('.song-main', { hasText: 'Escala' }).click();
  await expect(tablet.getByRole('switch', { name: 'Vale para Copa' })).toBeChecked();
  await tablet.getByRole('button', { name: 'Pôr na fila' }).click();
  await expect(tablet.locator('.match')).toContainText('na fila');

  await karaoke.room('cantar 1 0 0');
  await remote.call('POST', '/api/stage/play');
  const [first, second] = (await remote.stage()).item!.singers.map((s) => s.participant.name) as [string, string];
  const announce = tv.locator('.announce');
  await expect(announce).toContainText('Copa · final');
  await expect(announce).toContainText(`${first} canta primeiro`);
  await expect(tablet.locator('.match')).toContainText('no palco agora');
  await remote.call('POST', '/api/stage/play');

  // A segunda vez já diz a nota a bater.
  await expect(announce).toContainText('Agora é a vez de', { timeout: 30_000 });
  await expect(announce.getByRole('img', { name: second })).toBeVisible();
  await expect(announce).toContainText(/Nota a bater\s*\d+,\d\s*de/);
  await karaoke.room('cantar 1 60 0');
  await remote.call('POST', '/api/stage/play');
  await expect(tv.locator('.program-singers .resting')).toContainText(first);
  await expect(tablet.locator('.deck-label')).toHaveText(new RegExp(`^Vez de ${second} · \\d+,\\d × \\d+,\\d$`), { timeout: 15_000 });

  const result = tv.locator('.result');
  await expect(result.locator('.corner', { hasText: 'Venceu a competição' })).toContainText(first, { timeout: 25_000 });
  await expect(result.locator('.corner', { hasText: 'Fica com o vice' })).toContainText(second);
  const performed = await remote.lastPerformance();
  expect(performed.winner).toBe(0);
  await expect(result.locator('.corner .total').first()).toHaveText(points(performed.voices[0]!.total));

  await expect(tablet.locator('.champions')).toContainText(first);
  // De volta à espera, o primeiro cartaz é o de quem acabou de vencer.
  await remote.clear();
  await expect(tv.locator('.board-champions')).toContainText(`${first}venceu`);
});
