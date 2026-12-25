import type { Page } from '@playwright/test';
import { expect, type Karaoke, test } from './karaoke.ts';

// Os microfones simulados cantam a melodia da música que está no palco, cada um a sua parte.
test.use({ isRehearsal: true });

/** Atraso da sala do ensaio, em milissegundos. */
const ROOM_DELAY = 38;

const channel = (page: Page, name: string) => page.getByRole('region', { name, exact: true });

/** Deixa ligados só estes microfones, na ordem dada. */
async function plug(karaoke: Karaoke, ...devices: string[]): Promise<void> {
  const owner = await karaoke.owner();
  const { microphones } = await owner.call<{ microphones: { id: string }[] }>('GET', '/api/microphones');
  for (const { id } of microphones) {
    await owner.call('DELETE', `/api/microphones/${id}`);
  }

  for (const deviceId of devices) {
    await owner.call('POST', '/api/microphones', { deviceId });
  }
}

test('do cabo à nota: o painel liga os microfones, mede o atraso e cada voz aparece no seu medidor', async ({ devices, remote, karaoke }) => {
  await plug(karaoke);
  const [panel, tablet] = [await devices.panel(), await devices.tablet()];
  await panel.getByRole('link', { name: 'Microfones' }).click();
  await panel.getByRole('button', { name: 'Usar Microfone USB simulado' }).click();
  await panel.getByLabel('Canal de Interface de áudio simulada').selectOption('Canal 1');
  await panel.getByRole('button', { name: 'Usar Interface de áudio simulada' }).click();
  await expect(channel(panel, 'Microfone 2').getByText('Entrada, em 44,1 kHz')).toBeVisible();

  const first = channel(panel, 'Microfone 1');
  await first.getByRole('button', { name: 'Medir' }).click();
  await expect(first.getByRole('button', { name: 'Ouvindo os bipes…' })).toBeVisible();
  await expect(first.getByText(/^Atraso de \d+ ms$/)).toBeVisible();
  const measured = Number(/\d+/.exec(await first.getByText(/^Atraso de \d+ ms$/).innerText())![0]);
  expect(Math.abs(measured - ROOM_DELAY)).toBeLessThanOrEqual(3);

  // Na segunda metade da música as duas vozes cantam juntas.
  await remote.queue('Ode à Alegria', ['Bia', 'Rui'], { mode: 'duet', duet: 'parts' });
  await remote.perform();
  await remote.call('POST', '/api/stage/seek', { positionMs: 45_000 });
  for (const name of ['Microfone 1', 'Microfone 2']) {
    await expect(channel(panel, name).getByText('Bom nível')).toBeVisible();
    await expect(channel(panel, name).locator('.tuner.on strong')).toHaveText(/^(Dó|Ré|Mi|Fá|Sol|Lá|Si)#? \d$/);
  }

  // Quem está com o tablet passa o som de onde estiver; o painel acompanha.
  await tablet.getByRole('button', { name: 'Mais', exact: true }).click();
  await tablet.getByRole('button', { name: 'Passar o som' }).click();
  await expect(channel(tablet, 'Microfone 1').getByText('Bom nível')).toBeVisible();
  await channel(tablet, 'Microfone 1').getByLabel('Ganho de Microfone 1').fill('-18');
  await expect(first.getByText('Ganho: -18 dB')).toBeVisible();
  await expect(first.getByText('Fraco: aumente o ganho')).toBeVisible();
  await channel(tablet, 'Microfone 1').getByLabel('Ganho de Microfone 1').fill('0');
  await expect(first.getByText('Bom nível')).toBeVisible();
});

test('cada um pega o seu microfone, e a queda de um deles não para a música', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb', 'interface');
  const [tablet, tv] = [await devices.tablet(), await devices.tv()];
  for (const name of ['Bia', 'Rui']) {
    await remote.person(name);
  }

  await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
  await tablet.locator('.song-main', { hasText: 'Noite Feliz' }).click();
  const sheet = tablet.getByRole('dialog', { name: 'Cantar' });
  await sheet.getByRole('button', { name: 'Bia' }).click();
  await sheet.getByRole('button', { name: 'Rui' }).click();
  await sheet.getByLabel('Microfone para Bia').selectOption('Microfone 2');
  await sheet.getByRole('button', { name: 'Pôr na fila' }).click();
  await tablet.getByRole('button', { name: 'Começar', exact: true }).click();
  await expect(tv.getByRole('figure', { name: 'Bia com Microfone 2' })).toBeVisible();
  await expect(tv.getByRole('figure', { name: 'Rui com Microfone 1' })).toBeVisible();
  await remote.call('POST', '/api/stage/play');
  await expect(tv.locator('.announce')).toHaveCount(0);

  await karaoke.room('desligar interface');
  await expect(tv.getByRole('status')).toContainText('Microfone 2 sem som');
  await expect(tablet.getByRole('alert')).toContainText('Interface de áudio simulada não está conectado');
  const before = await remote.stage();
  await tv.waitForTimeout(500);
  const after = await remote.stage();
  expect([before.phase, after.phase]).toEqual(['playing', 'playing']);
  expect(after.position!.ms - before.position!.ms).toBeCloseTo(after.position!.at - before.position!.at, 0);

  await karaoke.room('ligar interface');
  await expect(tv.getByRole('status')).toHaveCount(0);
  await expect(tablet.getByRole('alert')).toHaveCount(0);
});
