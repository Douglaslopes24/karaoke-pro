import { expect, Link, test } from './karaoke.ts';
import { inkTiming, lyricLines, measureClock, median } from './sync.ts';

test('o tablet perde a rede no meio da música: ela continua e, na volta, ele sabe onde está', async ({ devices, karaoke, remote }) => {
  const wifi = await Link.to(karaoke);
  const tablet = await devices.tablet(wifi.url);
  await remote.queue('Noite Feliz', ['Marina']);
  await remote.perform();
  await expect(tablet.locator('.deck-label')).toHaveText('No palco');

  devices.isOutage = true;
  const before = await remote.stage();
  await wifi.cut();
  await expect(tablet.getByText('Sem conexão com o karaokê')).toBeVisible();
  await remote.queue('Marcha Soldado', ['Bia']);
  const during = await remote.stage();
  expect(during.phase).toBe('playing');
  expect(during.take).toBe(before.take);
  // Mesma âncora: a música não parou, não pulou e nem soube da queda.
  expect(Math.abs(during.position!.ms - before.position!.ms - (during.position!.at - before.position!.at))).toBeLessThan(15);

  await wifi.restore();
  await expect(tablet.getByText('Sem conexão com o karaokê')).toHaveCount(0);
  await expect(tablet.locator('.queue-panel')).toContainText('Marcha Soldado');
  await expect(tablet.locator('.deck-label')).toHaveText('No palco');
  await tablet.getByRole('button', { name: 'Pausar' }).click();
  await expect.poll(async () => (await remote.stage()).phase).toBe('paused');
  await wifi.cut();
});

test('a televisão perde a conexão e a letra continua no tempo', async ({ devices, karaoke, remote }) => {
  const cable = await Link.to(karaoke);
  const tv = await devices.tv(cable.url);
  await remote.queue('Marcha Soldado');
  await remote.perform();
  await expect(tv.locator('.announce')).toHaveCount(0);
  const clock = await measureClock(tv);
  const [stage, lines] = [await remote.stage(), await lyricLines(remote)];

  devices.isOutage = true;
  await cable.cut();
  const ink = await inkTiming(tv, stage, lines, clock, 8);
  expect(ink.length, 'fileiras pintadas sem conexão').toBeGreaterThanOrEqual(3);
  expect(Math.abs(median(ink.map((i) => i.late))), JSON.stringify(ink)).toBeLessThan(45);
  await expect(tv.getByText('Sem contato com o computador')).toBeVisible();

  await cable.restore();
  await expect(tv.getByText('Sem contato com o computador')).toHaveCount(0);
  await remote.call('POST', '/api/stage/pause');
  await expect(tv.getByRole('status')).toContainText('Pausa');
  await cable.cut();
});

test('o servidor cai e volta: a fila continua e ninguém precisa entrar de novo', async ({ devices, karaoke, remote }) => {
  const [tablet, tv] = [await devices.tablet(), await devices.tv()];
  await remote.queue('Noite Feliz', ['Marina']);
  await remote.queue('Marcha Soldado', ['Bia']);
  await remote.perform();
  await expect(tablet.locator('.deck-label')).toHaveText('No palco');

  devices.isOutage = true;
  await karaoke.kill();
  await expect(tablet.getByText('Sem conexão com o karaokê')).toBeVisible();
  await karaoke.launch();

  await expect(tablet.getByText('Sem conexão com o karaokê')).toHaveCount(0, { timeout: 15_000 });
  // Quem estava no palco volta para a frente da fila, e a música espera alguém mandar.
  await expect(tablet.locator('.queue-text strong')).toHaveText(['Noite Feliz', 'Marcha Soldado']);
  expect((await remote.stage()).phase).toBe('idle');
  await expect(tv.getByRole('img', { name: 'Hoje tem karaokê' })).toBeVisible({ timeout: 15_000 });
  await expect(tv.getByText('Marina, com Noite Feliz')).toBeVisible();

  await tablet.getByRole('button', { name: 'Começar', exact: true }).click();
  await expect(tv.getByText('Agora no palco')).toBeVisible();
});

test('morto à força no meio das gravações, o que ele confirmou continua guardado', async ({ karaoke, remote }) => {
  const confirmed: string[] = [];
  for (let fall = 1; fall <= 4; fall++) {
    const already = confirmed.length;
    const devices = Array.from({ length: 4 }, async (_, device) => {
      for (let i = 0; ; i++) {
        const name = `Pessoa ${fall}-${device}-${i}`;
        try {
          await remote.call('POST', '/api/participants', { name });
          confirmed.push(name);
        } catch {
          return; // Ele morreu antes de responder: esta pode ter sido guardada ou não.
        }
      }
    });
    await expect.poll(() => confirmed.length - already).toBeGreaterThan(40);
    await karaoke.kill();
    await Promise.all(devices);
    await karaoke.launch();
  }

  const people = new Set((await remote.call<{ name: string }[]>('GET', '/api/participants')).map((person) => person.name));
  expect(confirmed.filter((name) => !people.has(name))).toEqual([]);
  const { isDamaged, restoration } = await (await karaoke.owner()).call<{ isDamaged: boolean; restoration: unknown }>('GET', '/api/system');
  expect({ isDamaged, restoration }).toEqual({ isDamaged: false, restoration: null });
});
