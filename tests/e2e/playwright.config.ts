import { defineConfig } from '@playwright/test';

export default defineConfig({
  testDir: '.',
  globalSetup: './samples.ts',
  timeout: 60_000,
  expect: { timeout: 10_000 },
  // Cada arquivo de teste tem o seu servidor, com porta e pasta de dados próprias.
  workers: 2,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'relatorio' }]],
  outputDir: 'falhas',
  use: {
    locale: 'pt-BR',
    actionTimeout: 10_000,
    screenshot: 'only-on-failure',
    // KARAOKE_NAVEGADOR=msedge usa o Edge já instalado no Windows, o mesmo motor da janela da TV.
    channel: process.env.KARAOKE_NAVEGADOR,
    launchOptions: { args: ['--autoplay-policy=no-user-gesture-required'] },
  },
});
