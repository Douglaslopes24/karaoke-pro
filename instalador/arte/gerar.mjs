// Fotografa arte.html nos tamanhos que o assistente usa em cada escala do Windows (100% a 250%).
// Precisa de "npm ci" em src/web (letras) e em tests/e2e (navegador).
import { readdir, rm } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { chromium } from '../../tests/e2e/node_modules/@playwright/test/index.mjs';

const folder = new URL('.', import.meta.url);
const pieces = { cartaz: [202, 269, 336, 430, 534], selo: [58, 77, 97, 124, 159], muro: [596, 994, 1630] };

for (const file of await readdir(folder)) {
  if (file.endsWith('.png')) {
    await rm(new URL(file, folder));
  }
}

const browser = await chromium.launch(process.env.KARAOKE_CHROMIUM ? { executablePath: process.env.KARAOKE_CHROMIUM } : {});
for (const [id, widths] of Object.entries(pieces)) {
  for (const width of widths) {
    const page = await browser.newPage({ viewport: { width: 700, height: 1000 }, deviceScaleFactor: width / widths[0] });
    await page.goto(new URL('arte.html', folder).href);
    await page.locator('body[data-pronto]').waitFor({ state: 'attached' });
    await page.locator(`#${id}`).screenshot({ path: fileURLToPath(new URL(`${id}-${width}.png`, folder)), omitBackground: true });
    await page.close();
  }
}

await browser.close();
