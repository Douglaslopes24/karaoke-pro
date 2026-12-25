import { type ChildProcess, spawn } from 'node:child_process';
import { existsSync, statSync } from 'node:fs';
import { cp, mkdtemp, rm } from 'node:fs/promises';
import { connect, createServer, type Server, type Socket } from 'node:net';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { type Browser, type BrowserContextOptions, expect, type Page, test as base } from '@playwright/test';
import { SAMPLES } from './samples.ts';

const root = resolve(import.meta.dirname, '../..');
const TABLET = { viewport: { width: 1280, height: 800 }, hasTouch: true };
const PHONE = { viewport: { width: 412, height: 860 }, hasTouch: true, isMobile: true };
const TV = { viewport: { width: 1280, height: 720 } };

/** O servidor do karaokê rodando de verdade, com dados só dele. */
export class Karaoke {
  pin = '';
  panelUrl = '';
  private process: ChildProcess | null = null;

  private constructor(
    private readonly folder: string,
    readonly port: number,
  ) {}

  static async start(): Promise<Karaoke> {
    const folder = await mkdtemp(join(tmpdir(), 'karaokepro-e2e-'));
    await cp(SAMPLES, join(folder, 'musicas'), { recursive: true });
    const karaoke = new Karaoke(folder, await freePort());
    await karaoke.launch();
    return karaoke;
  }

  get url(): string {
    return `http://127.0.0.1:${this.port}`;
  }

  async launch(): Promise<void> {
    const args = [findServer(), '--dados', join(this.folder, 'dados'), '--musicas', join(this.folder, 'musicas'), '--web', join(root, 'src/KaraokePro.Server/wwwroot')];
    const child = spawn('dotnet', [...args, '--porta', String(this.port), '--sem-https', '--sem-descoberta', '--sem-som'], { stdio: ['ignore', 'pipe', 'pipe'] });
    this.process = child;
    let output = '';
    const ready = new Promise<void>((done, fail) => {
      const read = (chunk: Buffer) => {
        output += chunk.toString();
        if (output.includes('Ctrl+C')) {
          done();
        }
      };
      child.stdout.on('data', read);
      child.stderr.on('data', read);
      child.once('exit', () => fail(new Error(`O servidor não abriu:\n${output}`)));
    });
    await ready;
    this.pin = /^PIN:\s+(\d+)/m.exec(output)![1]!;
    this.panelUrl = /^Painel:\s+(\S+)/m.exec(output)![1]!;
  }

  /** Mata o processo sem aviso, como numa queda de energia. */
  async kill(): Promise<void> {
    const child = this.process;
    this.process = null;
    if (child && child.exitCode === null) {
      const gone = new Promise((done) => child.once('exit', done));
      child.kill('SIGKILL');
      await gone;
    }
  }

  async dispose(): Promise<void> {
    await this.kill();
    await rm(this.folder, { recursive: true, force: true, maxRetries: 20, retryDelay: 200 });
  }
}

/** O caminho de rede de um aparelho até o servidor, que o teste pode cortar e religar. */
export class Link {
  private readonly sockets = new Set<Socket>();
  private listener: Server | null = null;

  constructor(
    private readonly target: number,
    readonly port: number,
  ) {}

  static async to(karaoke: Karaoke): Promise<Link> {
    const link = new Link(karaoke.port, await freePort());
    await link.restore();
    return link;
  }

  get url(): string {
    return `http://127.0.0.1:${this.port}`;
  }

  async restore(): Promise<void> {
    this.listener = createServer((near) => {
      const far = connect(this.target, '127.0.0.1');
      for (const [from, to] of [
        [near, far],
        [far, near],
      ] as const) {
        this.sockets.add(from);
        from.on('error', () => undefined);
        from.on('close', () => {
          this.sockets.delete(from);
          to.destroy();
        });
        from.pipe(to);
      }
    });
    await new Promise<void>((done) => this.listener!.listen(this.port, '127.0.0.1', done));
  }

  async cut(): Promise<void> {
    const closed = new Promise((done) => this.listener!.close(done));
    this.sockets.forEach((socket) => socket.destroy());
    await closed;
  }
}

/** Um cliente sem tela, com a mesma permissão de um tablet: confere o que o servidor pensa. */
export class Remote {
  private cookie = '';

  constructor(private readonly url: string) {}

  static async pair(karaoke: Karaoke, name = 'Conferência'): Promise<Remote> {
    const remote = new Remote(karaoke.url);
    await remote.call('POST', '/api/session', { pin: karaoke.pin, name });
    return remote;
  }

  async call<T = unknown>(method: string, path: string, body?: unknown): Promise<T> {
    const response = await fetch(this.url + path, {
      method,
      headers: { 'content-type': 'application/json', origin: this.url, cookie: this.cookie },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    this.cookie = response.headers.get('set-cookie')?.split(';')[0] ?? this.cookie;
    const text = await response.text();
    if (!response.ok) {
      throw new Error(`${method} ${path}: ${response.status} ${text}`);
    }

    return (text ? JSON.parse(text) : undefined) as T;
  }

  async song(title: string): Promise<{ id: number; title: string }> {
    const found = await this.call<{ items: { id: number; title: string }[] }>('GET', '/api/songs?limit=100');
    return found.items.find((s) => s.title === title) ?? fail(`Sem a música ${title}`);
  }

  async person(name: string): Promise<number> {
    const people = await this.call<{ id: number; name: string }[]>('GET', '/api/participants');
    return (people.find((p) => p.name === name) ?? (await this.call<{ id: number }>('POST', '/api/participants', { name }))).id;
  }

  async queue(title: string, singers: string[] = [], how: { mode?: string; duet?: string } = {}): Promise<void> {
    const people = await Promise.all(singers.map(async (name) => ({ participantId: await this.person(name) })));
    await this.call('POST', '/api/queue', { songId: (await this.song(title)).id, mode: people.length > 1 ? 'duet' : 'solo', singers: people, ...how });
  }

  stage(): Promise<Stage> {
    return this.call('GET', '/api/stage');
  }

  /** Chama quem está na frente da fila e pula a contagem. */
  async perform(): Promise<void> {
    await this.call('POST', '/api/stage/play');
    await this.call('POST', '/api/stage/play');
    await expect.poll(async () => (await this.stage()).phase).toBe('playing');
  }

  async clear(): Promise<void> {
    await this.call('POST', '/api/stage/stop');
    await this.call('DELETE', '/api/queue');
  }
}

export interface Stage {
  phase: string;
  take: number;
  item: { song: { title: string } } | null;
  position: { ms: number; at: number; moving: boolean } | null;
}

/** Aparelhos ligados ao karaokê do teste. */
export class Devices {
  readonly problems: string[] = [];
  /** Durante uma queda o navegador reclama das conexões perdidas; é o esperado. */
  isOutage = false;

  constructor(
    private readonly browser: Browser,
    private readonly karaoke: Karaoke,
  ) {}

  /** Tablet que entra digitando o PIN, como a pessoa faria. */
  async tablet(url = this.karaoke.url, options: BrowserContextOptions = TABLET): Promise<Page> {
    const page = await this.open(options);
    await page.goto(url);
    for (const digit of this.karaoke.pin) {
      await page.getByRole('button', { name: digit, exact: true }).click();
    }

    await expect(page.getByRole('navigation', { name: 'Principal' })).toBeVisible();
    return page;
  }

  phone(url?: string): Promise<Page> {
    return this.tablet(url, PHONE);
  }

  async tv(url = this.karaoke.url): Promise<Page> {
    const page = await this.open(TV);
    await page.goto(`${url}/tv`);
    await page.getByLabel(/Digite o PIN/).fill(this.karaoke.pin);
    await expect(page.locator('.idle, .performance')).toBeVisible();
    return page;
  }

  async panel(): Promise<Page> {
    const page = await this.open(TV);
    await page.goto(this.karaoke.panelUrl);
    await expect(page.getByRole('link', { name: 'Televisão' })).toBeVisible();
    return page;
  }

  private async open(options: BrowserContextOptions): Promise<Page> {
    const context = await this.browser.newContext({ locale: 'pt-BR', ...options });
    const page = await context.newPage();
    page.on('pageerror', (error) => this.problems.push(error.stack ?? error.message));
    page.on('console', (message) => {
      if (['error', 'warning'].includes(message.type()) && !this.isOutage) {
        this.problems.push(`${message.type()}: ${message.text()}`);
      }
    });
    return page;
  }
}

export const test = base.extend<{ devices: Devices; remote: Remote }, { karaoke: Karaoke }>({
  karaoke: [
    async ({ browserName: _ }, use) => {
      const karaoke = await Karaoke.start();
      await use(karaoke);
      await karaoke.dispose();
    },
    { scope: 'worker', timeout: 60_000 },
  ],
  remote: async ({ karaoke }, use) => {
    const remote = await Remote.pair(karaoke);
    await expect.poll(async () => (await remote.call<{ total: number }>('GET', '/api/songs')).total, { message: 'músicas na biblioteca' }).toBeGreaterThanOrEqual(6);
    await remote.clear();
    await use(remote);
  },
  devices: async ({ browser, karaoke }, use) => {
    const devices = new Devices(browser, karaoke);
    await use(devices);
    await Promise.all(browser.contexts().map((context) => context.close()));
    expect(devices.problems, 'erros no console dos aparelhos').toEqual([]);
  },
});

export { expect };

/** A compilação mais nova, para não testar por engano uma antiga. */
function findServer(): string {
  const [newest] = ['Release', 'Debug']
    .map((mode) => join(root, `src/KaraokePro.Console/bin/${mode}/net10.0`))
    .filter((folder) => existsSync(join(folder, 'karaokepro-servidor.dll')))
    .sort((a, b) => builtAt(b) - builtAt(a));
  return newest ? join(newest, 'karaokepro-servidor.dll') : fail('Compile antes: dotnet build src/KaraokePro.Console');
}

const builtAt = (folder: string) => statSync(join(folder, 'KaraokePro.Server.dll')).mtimeMs;

async function freePort(): Promise<number> {
  const server = createServer();
  await new Promise<void>((done) => server.listen(0, '127.0.0.1', done));
  const { port } = server.address() as { port: number };
  await new Promise((done) => server.close(done));
  return port;
}

function fail(message: string): never {
  throw new Error(message);
}
