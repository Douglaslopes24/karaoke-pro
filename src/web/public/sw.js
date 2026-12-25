// Guarda só a casca do aplicativo, para ele abrir e explicar quando o computador está desligado.
// Dados, capas e tempo real vêm sempre do servidor.
const CACHE = 'karaoke-v1';

self.addEventListener('install', (event) => {
  event.waitUntil(caches.open(CACHE).then((cache) => cache.add('/')));
  self.skipWaiting();
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches
      .keys()
      .then((keys) => Promise.all(keys.filter((key) => key !== CACHE).map((key) => caches.delete(key))))
      .then(() => self.clients.claim()),
  );
});

self.addEventListener('fetch', (event) => {
  const { request } = event;
  const url = new URL(request.url);
  if (request.method !== 'GET' || url.origin !== location.origin) {
    return;
  }

  if (url.pathname.startsWith('/assets/')) {
    // O nome traz o hash do conteúdo: o que está guardado nunca fica velho.
    event.respondWith(
      caches.open(CACHE).then(async (cache) => {
        const saved = await cache.match(request);
        if (saved) {
          return saved;
        }

        const response = await fetch(request);
        if (response.ok) {
          await cache.put(request, response.clone());
        }

        return response;
      }),
    );
    return;
  }

  const isController = !/^\/(api|media|ws|tv|painel|healthz)(\/|$)/.test(url.pathname);
  if (request.mode === 'navigate' && isController) {
    event.respondWith(
      fetch(request)
        .then(async (response) => {
          if (response.ok && !url.search) {
            const cache = await caches.open(CACHE);
            await cache.put('/', response.clone());
          }

          return response;
        })
        .catch(async () => (await caches.match('/')) ?? Response.error()),
    );
  }
});
