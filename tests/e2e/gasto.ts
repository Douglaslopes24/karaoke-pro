import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { parseArgs } from 'node:util';
import { chromium, type CDPSession, type Page } from '@playwright/test';
import { fillLibrary } from './biblioteca.ts';
import { Devices, Karaoke, plug, Remote } from './karaoke.ts';
import makeSamples from './samples.ts';
import { median } from './sync.ts';

// Quanto o programa gasta: tempo para abrir, processador parado e tocando, a televisão num computador várias
// vezes mais lento que este e, com --musicas, uma biblioteca enorme. Os números de docs/desempenho.md saem
// daqui.
//
//   npm run gasto
//   npm run gasto -- --musicas 50000
const { values: options } = parseArgs({ options: { musicas: { type: 'string', default: '0' } } });
const SONGS = Number(options.musicas);
const SECONDS = 12;
const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

interface Health {
  memoryMb: number;
  heapMb: number;
  cpuSeconds: number;
  databaseMb: number;
}

/** O que cada linha de execução do servidor já gastou, em segundos. Só no Linux. */
function threads(pid: number): Map<string, number> {
  const spent = new Map<string, number>();
  const folder = `/proc/${pid}/task`;
  for (const id of existsSync(folder) ? readdirSync(folder) : []) {
    const stat = readFileSync(`${folder}/${id}/stat`, 'utf8');
    const name = stat.slice(stat.indexOf('(') + 1, stat.lastIndexOf(')'));
    const fields = stat.slice(stat.lastIndexOf(')') + 2).split(' ');
    spent.set(name, (spent.get(name) ?? 0) + (Number(fields[11]) + Number(fields[12])) / 100);
  }

  return spent;
}

/** O programa compila de novo o que mais usa, enquanto roda. A medida começa quando isso sossega. */
async function settle(pid: number): Promise<void> {
  const spent = () => threads(pid).get('.NET Tiered Com');
  if (spent() === undefined) {
    await pause(10_000);
    return;
  }

  for (let i = 0, quiet = 0; i < 20 && quiet < 2; i++) {
    const before = spent()!;
    await pause(2500);
    quiet = spent()! - before < 0.03 ? quiet + 1 : 0;
  }
}

/** Quanto de um núcleo o servidor usa enquanto nada muda. */
async function server(what: string, karaoke: Karaoke, owner: Remote): Promise<void> {
  const read = () => owner.call<Health>('GET', '/api/system');
  const [before, mine, started] = [await read(), threads(karaoke.pid), performance.now()];
  await pause(SECONDS * 1000);
  const [after, seconds] = [await read(), (performance.now() - started) / 1000];
  const share = (cpu: number) => `${((100 * cpu) / seconds).toFixed(1).replace('.', ',')}%`;
  const parts = [...threads(karaoke.pid)]
    .map(([name, spent]) => ({ name, spent: spent - (mine.get(name) ?? 0) }))
    .filter((p) => p.spent / seconds > 0.002)
    .sort((a, b) => b.spent - a.spent)
    .map((p) => `${p.name} ${share(p.spent)}`);
  say(what, `${share(after.cpuSeconds - before.cpuSeconds)} de um núcleo, ${after.memoryMb} MB (${after.heapMb} em uso)`, parts.join(', '));
}

/** Os quadros por segundo da televisão, e quanto a página trabalha em cada um. */
async function screen(what: string, page: Page, session: CDPSession, slower: number): Promise<void> {
  await session.send('Emulation.setCPUThrottlingRate', { rate: slower });
  await pause(500);
  const read = async () => new Map((await session.send('Performance.getMetrics')).metrics.map((m) => [m.name, m.value]));
  const before = await read();
  const frames = await page.evaluate(async (seconds) => {
    const times: number[] = [];
    for (const until = performance.now() + seconds * 1000; performance.now() < until; ) {
      times.push(await new Promise<number>(requestAnimationFrame));
    }

    return times.slice(1).map((time, i) => time - times[i]!);
  }, SECONDS / 2);
  const after = await read();
  await session.send('Emulation.setCPUThrottlingRate', { rate: 1 });
  const total = frames.reduce((a, b) => a + b, 0);
  const spent = (name: string) => ((1000 * (after.get(name)! - before.get(name)!)) / frames.length).toFixed(1).replace('.', ',');
  const late = frames.filter((ms) => ms > 34).length;
  say(
    `${what}, ${slower}× mais lento`,
    `${((1000 * frames.length) / total).toFixed(0)} quadros por segundo; o pior esperou ${Math.max(...frames).toFixed(0)} ms; ${late} de ${frames.length} atrasados`,
    `por quadro: ${spent('TaskDuration')} ms no total, ${spent('ScriptDuration')} de código, ${spent('RecalcStyleDuration')} de estilo, ${spent('LayoutDuration')} de posição`,
  );
}

function say(what: string, result: string, detail = ''): void {
  console.log(`${what}\n    ${result}${detail ? `\n    ${detail}` : ''}`);
}

interface Import {
  folders: { path: string; order: string }[];
  demoSongs: boolean;
  scan: { running: boolean; finishedAt: string | null };
}

/** O andamento da leitura das pastas, como o painel vê. */
class Reading {
  private last: Import | null = null;
  private readonly socket: WebSocket;

  constructor(owner: Remote) {
    this.socket = owner.listen(['import'], (_, data) => (this.last = data));
  }

  get state(): Import {
    return this.last!;
  }

  /** Espera acabar uma leitura mais nova que esta. */
  async after(finishedAt: string | null, meanwhile: () => Promise<unknown> = () => pause(20)): Promise<string> {
    while (!this.last || this.last.scan.running || this.last.scan.finishedAt === finishedAt) {
      await meanwhile();
    }

    return this.last.scan.finishedAt!;
  }

  close(): void {
    this.socket.close();
  }
}

/** Uma biblioteca enorme: ler, procurar, rolar e abrir de novo. */
async function bigLibrary(): Promise<void> {
  const folder = await mkdtemp(join(tmpdir(), 'karaokepro-biblioteca-'));
  const karaoke = await Karaoke.start(false);
  const browser = await chromium.launch({ channel: process.env.KARAOKE_NAVEGADOR });
  try {
    await fillLibrary(folder, SONGS);
    const owner = await karaoke.owner();
    const guest = await Remote.pair(karaoke);
    const tablet = await new Devices(browser, karaoke).tablet();
    const session = await tablet.context().newCDPSession(tablet);
    await session.send('Performance.enable');
    await tablet.getByRole('button', { name: 'Músicas', exact: true }).click();
    await tablet.locator('.song-rows li').first().waitFor();

    const reading = new Reading(owner);
    const search = async (query: string) => {
      const started = performance.now();
      await guest.call('GET', query);
      return performance.now() - started;
    };

    const finishedAt = await reading.after(null);
    const { folders, demoSongs } = reading.state;
    const [before, started] = [await owner.call<Health>('GET', '/api/system'), performance.now()];
    let requests = 0;
    tablet.on('request', (request) => (requests += request.url().includes('/api/') ? 1 : 0));
    await owner.call('PUT', '/api/library/folders', { folders: [...folders.map(({ path, order }) => ({ path, order })), { path: folder, order: 'auto' }], demoSongs });
    const searches: number[] = [];
    const heights: number[] = [];
    await reading.after(finishedAt, async () => {
      searches.push(await search('/api/songs?q=can&sort=relevance'));
      // A pessoa rola a lista e olha: o que está na tela não pode fugir.
      heights.push(await tablet.locator('.content').evaluate((content) => content.scrollTop));
      if (heights.length === 10) {
        await tablet.locator('.content').evaluate((content) => content.scrollTo(0, 900));
      }

      await pause(250);
    });
    reading.close();
    const [after, seconds] = [await owner.call<Health>('GET', '/api/system'), (performance.now() - started) / 1000];
    const jumps = heights.slice(12).filter((height) => height < 300).length;
    say(
      `Ler ${SONGS} músicas novas`,
      `${seconds.toFixed(0)} s, ${(SONGS / seconds).toFixed(0)} por segundo, com ${((100 * (after.cpuSeconds - before.cpuSeconds)) / seconds).toFixed(0)}% de um núcleo; ${after.memoryMb} MB (${after.heapMb} em uso), banco ${after.databaseMb} MB`,
      `enquanto isso, uma busca leva ${median(searches).toFixed(0)} ms (a pior, ${Math.max(...searches).toFixed(0)}); o tablet fez ${requests} pedidos e a lista fugiu ${jumps} vezes em ${heights.length}`,
    );

    const { items } = await guest.call<{ items: { title: string; artist: string }[] }>('GET', '/api/songs?offset=20000&limit=1');
    const asks: Record<string, string> = {
      'página inicial': '/api/home',
      'primeira página': '/api/songs?limit=60',
      'última página': `/api/songs?limit=60&offset=${SONGS - 60}`,
      'uma letra': '/api/songs?q=a&sort=relevance',
      'três letras': '/api/songs?q=mar&sort=relevance',
      'título inteiro': `/api/songs?q=${encodeURIComponent(items[0]?.title ?? 'mar')}&sort=relevance`,
      'inicial M': '/api/songs?letter=M',
      'valem pontos': '/api/songs?scored=true',
      artistas: '/api/artists?limit=200',
      gêneros: '/api/genres',
    };
    const times: string[] = [];
    for (const [what, query] of Object.entries(asks)) {
      const each: number[] = [];
      for (let i = 0; i < 7; i++) {
        each.push(await search(query));
      }

      times.push(`${what} ${median(each).toFixed(0)} ms`);
    }

    say('Procurar', times.join(', '));
    await scroll('Rolar a lista de músicas no tablet', tablet, session, 6);
    await tablet.getByRole('button', { name: 'Artistas', exact: true }).click();
    await tablet.locator('.artists li').first().waitFor();
    await pause(3000);
    await scroll('Rolar a lista de artistas no tablet', tablet, session, 6);
  } finally {
    await browser.close();
  }

  await karaoke.kill();
  const opening = performance.now();
  await karaoke.launch();
  const opened = (performance.now() - opening) / 1000;
  const owner = await karaoke.owner();
  const reading = new Reading(owner);
  await reading.after(null);
  reading.close();
  const read = (performance.now() - opening) / 1000;
  const health = await owner.call<Health>('GET', '/api/system');
  say('Abrir de novo', `no ar em ${opened.toFixed(1)} s; pastas conferidas em ${read.toFixed(1)} s, com ${health.cpuSeconds} s de processador; ${health.memoryMb} MB (${health.heapMb} em uso)`);
  await karaoke.dispose();
  await rm(folder, { recursive: true, force: true });
}

/** Rola a tela como um dedo apressado e conta os quadros. */
async function scroll(what: string, page: Page, session: CDPSession, slower: number): Promise<void> {
  const moving = page.locator('.content').evaluate(async (content, seconds) => {
    for (const until = performance.now() + seconds * 1000; performance.now() < until; ) {
      await new Promise(requestAnimationFrame);
      content.scrollBy(0, 40);
    }
  }, SECONDS / 2);
  await screen(what, page, session, slower);
  await moving;
}

await makeSamples();
if (SONGS > 0) {
  await bigLibrary();
  process.exit();
}

const plain = await Karaoke.start(false);
const opening: number[] = [];
for (let i = 0; i < 4; i++) {
  await plain.kill();
  const started = performance.now();
  await plain.launch();
  opening.push(performance.now() - started);
}

say('Do clique até o karaokê estar no ar', `${(Math.min(...opening) / 1000).toFixed(1).replace('.', ',')} s`);
const alone = await plain.owner();
await alone.call('GET', '/api/system');
await settle(plain.pid);
await server('Parado, sem ninguém', plain, alone);
await plain.dispose();

const karaoke = await Karaoke.start(true);
const browser = await chromium.launch({ channel: process.env.KARAOKE_NAVEGADOR, args: ['--autoplay-policy=no-user-gesture-required'] });
try {
  const [owner, remote] = [await karaoke.owner(), await Remote.pair(karaoke)];
  const devices = new Devices(browser, karaoke);
  await owner.call('PATCH', '/api/settings/stage', { announceSeconds: 1, resultsSeconds: 0 });
  await plug(karaoke);
  const tv = await devices.tv();
  const session = await tv.context().newCDPSession(tv);
  await session.send('Performance.enable');
  await devices.tablet();
  await settle(karaoke.pid);
  await server('Parado, com a televisão e um tablet', karaoke, owner);
  await screen('Televisão esperando', tv, session, 1);
  await screen('Televisão esperando', tv, session, 6);

  const play = async (title: string, singers: string[] = []) => {
    await remote.clear();
    await remote.queue(title, singers, singers.length > 1 ? { mode: 'duel' } : {});
    await remote.perform();
    await pause(1500);
  };
  /** Toca uma vez para aquecer, e outra para medir. */
  const warm = async (title: string, singers: string[] = []) => {
    await play(title, singers);
    await settle(karaoke.pid);
    await play(title, singers);
  };
  await warm('Noite Feliz');
  await server('Tocando, sem microfone', karaoke, owner);

  await plug(karaoke, 'usb', 'interface');
  await warm('Noite Feliz', ['Marina', 'Rui']);
  await server('Duas vozes, cada uma com a própria nota', karaoke, owner);
  await play('Noite Feliz', ['Marina', 'Rui']);
  for (const slower of [1, 4, 6]) {
    await screen('Duelo na televisão', tv, session, slower);
  }

  await play('Canção do Exílio', ['Marina']);
  await screen('Vídeo com letra e nota', tv, session, 1);
  await screen('Vídeo com letra e nota', tv, session, 6);
} finally {
  await browser.close();
  await karaoke.dispose();
}
