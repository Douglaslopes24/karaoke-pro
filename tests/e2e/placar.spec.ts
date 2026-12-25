import { expect, plug, test } from './karaoke.ts';

// Os microfones simulados cantam a melodia da música que está no palco.
test.use({ isRehearsal: true });

const points = (total: number | null) => total!.toFixed(1).replace('.', ',');

test('o recorde cai na televisão, o ranking muda na hora e a nota segue quem cantou de verdade', async ({ devices, remote, karaoke }) => {
  await plug(karaoke, 'usb');
  const [tablet, phone, tv] = [await devices.tablet(), await devices.phone(), await devices.tv()];
  await phone.getByRole('navigation', { name: 'Principal' }).getByRole('button', { name: 'Placar' }).click();
  await remote.person('Nando');

  const sing = async (name: string, cents: number) => {
    await karaoke.room(`cantar 1 ${cents} 0`);
    await remote.queue('Escala', [name]);
    await remote.perform();
    await expect(tv.locator('.result', { hasText: name }).locator('.total')).toBeVisible({ timeout: 25_000 });
    return points((await remote.lastPerformance()).voices[0]!.total);
  };
  const ranked = (name: string, total: string) => phone.getByRole('button', { name: new RegExp(`${name}.*${total}`) });
  const before = await sing('Carol', 55);
  await expect(ranked('Carol', before)).toBeVisible();
  await remote.clear();
  await expect(tv.locator('.result')).toHaveCount(0);
  const now = await sing('Carol', 0);
  await expect(tv.locator('.feat')).toContainText(new RegExp(`Recorde .*antes, ${before}`));
  await expect(ranked('Carol', now)).toBeVisible();

  // Quem cantou foi Nando: a nota, a ficha e o ranking vão junto.
  await tablet.getByRole('button', { name: 'Ver o resultado' }).click();
  await tablet.getByRole('button', { name: 'Trocar quem cantou' }).click();
  const sheet = tablet.getByRole('dialog', { name: 'Quem cantou?' });
  await sheet.getByLabel('No lugar de Carol').selectOption('Nando');
  await sheet.getByRole('button', { name: 'Salvar' }).click();
  await expect(tablet.locator('.placard')).toContainText('Nando');
  await expect(ranked('Carol', before)).toBeVisible();
  await ranked('Nando', now).click();
  await expect(phone.getByRole('heading', { name: 'Nando' })).toBeVisible();
  await expect(phone.getByRole('button', { name: new RegExp(`Escala.*${now}`) }).first()).toBeVisible();
});
