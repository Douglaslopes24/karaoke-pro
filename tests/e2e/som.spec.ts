import { expect, plug, test } from './karaoke.ts';
import { ballError, measureClock } from './sync.ts';

// Na sala do ensaio há som saindo de verdade, para um dispositivo simulado.
test.use({ isRehearsal: true });

test('a mesa de som é uma só: o que o tablet mexe aparece no painel, e o contrário também', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb');
  const owner = await karaoke.owner();
  const { microphones } = await owner.call<{ microphones: { id: string }[] }>('GET', '/api/microphones');
  await owner.call('PATCH', `/api/microphones/${microphones[0]!.id}`, { monitor: true });
  const [panel, tablet] = [await devices.panel(), await devices.tablet()];
  await panel.getByRole('link', { name: 'Som', exact: true }).click();
  await tablet.getByRole('button', { name: 'Mais', exact: true }).click();
  await tablet.getByRole('button', { name: 'Abrir a mesa de som' }).click();

  await tablet.getByRole('slider', { name: 'Graves' }).fill('6');
  await expect(panel.getByRole('slider', { name: 'Graves' })).toHaveValue('6');
  await tablet.getByRole('slider', { name: 'Microfone 1' }).fill('40');
  await expect(panel.getByRole('slider', { name: 'Microfone 1' })).toHaveValue('40');

  const curves = panel.getByRole('group', { name: 'Curva pronta' });
  await curves.getByRole('button', { name: 'Madrugada' }).click();
  await expect(tablet.getByRole('slider', { name: 'Faixa de 63 Hz' })).toHaveValue('-9');
  await expect(tablet.getByRole('button', { name: 'Madrugada' })).toHaveAttribute('aria-pressed', 'true');
  await tablet.getByRole('slider', { name: 'Faixa de 1 kHz' }).fill('3');
  await expect(curves.locator('[aria-pressed=true]')).toHaveCount(0);

  await tablet.getByRole('button', { name: 'Catedral' }).click();
  await expect(panel.getByRole('button', { name: 'Catedral' })).toHaveAttribute('aria-pressed', 'true');
  expect(await remote.call('GET', '/api/settings/mix')).toMatchObject({ bass: 6, equalizer: [-9, -6, -1, 3, 0, -1, -2], echo: 0, reverb: 62, reverbSeconds: 4.5 });

  await expect(panel.getByText('Nada saindo agora')).toBeVisible();
  await remote.queue('Ode à Alegria', ['Bia']);
  await remote.perform();
  for (const page of [panel, tablet]) {
    await expect(page.getByText('Limpo, sem distorção')).toBeVisible();
    await expect.poll(async () => Number(await page.getByRole('meter', { name: 'Som nas caixas' }).getAttribute('aria-valuenow'))).toBeGreaterThan(30);
  }
});

test('imagem e som juntos: a bola bate no segundo do estalo, e o painel adianta a imagem', async ({ devices, remote, karaoke }) => {
  const [panel, tv] = [await devices.panel(), await devices.tv()];
  await panel.getByRole('link', { name: 'Televisão' }).click();
  await panel.getByRole('button', { name: 'Testar imagem e som' }).click();
  await expect(tv.locator('.sync-ball')).toBeVisible();
  const clock = await measureClock(tv);
  expect(Math.abs(await ballError(tv, clock, 3))).toBeLessThan(45);

  const shift = panel.getByRole('slider', { name: 'Imagem em relação ao som' });
  await shift.fill('200');
  await expect(panel.getByText('Imagem adiantada 200 ms')).toBeVisible();
  await expect.poll(async () => Math.abs((await ballError(tv, clock, 1.5)) - 200)).toBeLessThan(45);

  // Atrasar a imagem é adiantar o som: a letra e a nota passam a contar com a demora dele.
  await shift.fill('-150');
  await expect(panel.getByText('Imagem atrasada 150 ms')).toBeVisible();
  const owner = await karaoke.owner();
  await expect.poll(() => owner.call('GET', '/api/settings/sound')).toMatchObject({ outputDelayMs: 150 });
  expect(await owner.call('GET', '/api/settings/screen')).toMatchObject({ pictureLagMs: 0 });
  await shift.fill('0');
  await expect(panel.getByText('Sem ajuste')).toBeVisible();

  // A festa tem preferência: chamar alguém encerra o teste.
  await remote.queue('Noite Feliz', ['Bia']);
  await remote.perform();
  await expect(tv.locator('.sync-test')).toHaveCount(0);
  await expect(panel.getByRole('button', { name: 'Testar imagem e som' })).toBeDisabled();
});
