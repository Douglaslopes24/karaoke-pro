import { resolve } from 'node:path';
import { defineConfig } from 'vitest/config';

const server = process.env.KARAOKE_SERVER ?? 'http://127.0.0.1:8123';

// Três telas independentes, um arquivo HTML para cada. O resultado vai para a pasta que o
// servidor entrega; tablets antigos (iPadOS 14, Android com Chrome 87) ainda funcionam.
export default defineConfig({
  oxc: { jsx: { runtime: 'automatic', importSource: 'preact' } },
  resolve: {
    alias: { '@': resolve(import.meta.dirname, 'shared') },
  },
  build: {
    outDir: resolve(import.meta.dirname, '../KaraokePro.Server/wwwroot'),
    emptyOutDir: true,
    target: ['chrome87', 'safari14', 'edge100'],
    cssTarget: ['chrome87', 'safari14', 'edge100'],
    assetsInlineLimit: 0,
    rollupOptions: {
      input: {
        controle: resolve(import.meta.dirname, 'index.html'),
        tv: resolve(import.meta.dirname, 'tv.html'),
        painel: resolve(import.meta.dirname, 'painel.html'),
      },
    },
  },
  server: {
    proxy: {
      '/api': server,
      '/media': server,
      '/ws': { target: server, ws: true },
    },
  },
  test: {
    include: ['tests/**/*.test.ts'],
  },
});
