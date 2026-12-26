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
  /** Tudo o que o servidor escreveu até agora; quando um teste falha, vai junto no relatório. */
  output = '';
  private panelUrl = '';
  private process: ChildProcess | null = null;
  private entered: Promise<Remote> | null = null;

  private constructor(
    private readonly folder: string,
    readonly port: number,
    /** Com os microfones simulados de ferramentas/Ensaio, que cantam a música do palco. */
    private readonly isRehearsal: boolean,
  ) {}

  static async start(isRehearsal: boolean): Promise<Karaoke> {
    const folder = await mkdtemp(join(tmpdir(), 'karaokepro-e2e-'));
    await cp(SAMPLES, join(folder, 'musicas'), { recursive: true });
    const karaoke = new Karaoke(folder, await freePort(), isRehearsal);
    await karaoke.launch();
    return karaoke;
  }

  get url(): string {
    return `http://127.0.0.1:${this.port}`;
  }

  get pid(): number {
    return this.process!.pid!;
  }

  async launch(): Promise<void> {
    const program = this.isRehearsal ? newest('ferramentas/Ensaio', 'karaokepro-ensaio.dll') : newest('src/KaraokePro.Console', 'karaokepro-servidor.dll');
    const args = [program, '--dados', join(this.folder, 'dados'), '--musicas', join(this.folder, 'musicas'), '--web', join(root, 'src/KaraokePro.Server/wwwroot')];
    const child = spawn('dotnet', [...args, '--porta', String(this.port), '--sem-https', '--sem-descoberta', '--sem-som'], { stdio: ['pipe', 'pipe', 'pipe'] });
    this.process = child;
    const started = this.output.length;
    const ready = new Promise<void>((done, fail) => {
      const read = (chunk: Buffer) => {
        this.output += chunk.toString();
        if (this.output.includes('Ctrl+C', started)) {
          done();
        }
      };
      child.stdout.on('data', read);
      child.stderr.on('data', read);
      child.once('exit', () => fail(new Error(`O servidor não abriu:\n${this.output.slice(started)}`)));
    });
    await ready;
    const output = this.output.slice(started);
    this.pin = /^PIN:\s+(\d+)/m.exec(output)![1]!;
    this.panelUrl = /^Painel:\s+(\S+)/m.exec(output)![1]!;
  }

  /** O dono do PC. O bilhete do painel vale uma vez só; depois dela, o cookie. */
  owner(): Promise<Remote> {
    return (this.entered ??= Remote.enter(this.url, { ticket: new URL(this.panelUrl).searchParams.get('t'), name: 'Painel' }));
  }

  /** Mexe na sala do ensaio: "cantar 1 +40", "calar 2", "desligar usb"… */
  async room(command: string): Promise<void> {
    const { stdin, stdout } = this.process!;
    const answer = new Promise<void>((done, fail) => {
      const read = (chunk: Buffer) => {
        const [, verdict] = new RegExp(`^(Feito|Não entendi): ${command}`, 'm').exec(chunk.toString()) ?? [];
        if (verdict) {
          stdout!.off('data', read);
          verdict === 'Feito' ? done() : fail(new Error(`O ensaio não entendeu "${command}"`));
        }
      };
      stdout!.on('data', read);
    });
    stdin!.write(`${command}\n`);
    await answer;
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
  cookie = '';

  private constructor(private readonly url: string) {}

  static pair(karaoke: Karaoke, name = 'Conferência'): Promise<Remote> {
    return Remote.enter(karaoke.url, { pin: karaoke.pin, name });
  }

  static async enter(url: string, credentials: object): Promise<Remote> {
    const remote = new Remote(url);
    await remote.call('POST', '/api/session', credentials);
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
    const found = await this.call<{ items: { id: number; title: string }[] }>('GET', `/api/songs?${new URLSearchParams({ q: title })}`);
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

  /** Assina tópicos como uma tela faria, sem abrir um navegador. */
  listen(topics: string[], heard: (topic: string, data: any) => void): WebSocket {
    // O WebSocket do Node aceita os cabeçalhos que o do navegador manda sozinho.
    const socket = new (WebSocket as unknown as new (url: string, options: object) => WebSocket)(`${this.url.replace('http', 'ws')}/ws`, { headers: { cookie: this.cookie, origin: this.url } });
    socket.onopen = () => socket.send(JSON.stringify({ t: 'subscribe', topics }));
    socket.onmessage = ({ data }) => {
      const message = JSON.parse(data as string);
      if (message.t === 'state') {
        heard(message.topic, message.data);
      }
    };
    return socket;
  }

  /** A apresentação mais recente que foi guardada. */
  async lastPerformance(): Promise<Performed> {
    const { items } = await this.call<{ items: Performed[] }>('GET', '/api/performances?limit=1');
    return items[0] ?? fail('Nenhuma apresentação guardada');
  }

  /** Chama quem está na frente da fila e pula a contagem. */
  async perform(): Promise<void> {
    await this.call('POST', '/api/stage/play');
    await this.call('POST', '/api/stage/play');
    // "Tocando" vem um instante antes de o primeiro som sair da placa; até lá a posição está parada.
    await expect.poll(async () => (await this.stage()).position?.moving).toBe(true);
  }

  async clear(): Promise<void> {
    await this.call('POST', '/api/stage/stop');
    await this.call('DELETE', '/api/queue');
  }
}

/** Deixa ligados só estes microfones, na ordem dada. */
export async function plug(karaoke: Karaoke, ...devices: string[]): Promise<void> {
  const owner = await karaoke.owner();
  const { microphones } = await owner.call<{ microphones: { id: string }[] }>('GET', '/api/microphones');
  for (const { id } of microphones) {
    await owner.call('DELETE', `/api/microphones/${id}`);
  }

  for (const deviceId of devices) {
    await owner.call('POST', '/api/microphones', { deviceId });
  }
}

export interface Stage {
  phase: string;
  take: number;
  item: { song: { title: string }; singers: { participant: { name: string } }[] } | null;
  position: { ms: number; at: number; moving: boolean } | null;
}

export interface Performed {
  id: number;
  song: { title: string };
  voices: { total: number | null; criteria: Record<string, number | null>; confidence: string }[];
  combined: number | null;
  winner: number | null;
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

  /** O painel do PC. Na primeira vez ele abre pelo assistente, que os outros testes já dão por visto. */
  async panel({ isFirstTime = false } = {}): Promise<Page> {
    const page = await this.open(TV);
    const owner = await this.karaoke.owner();
    await owner.call('PATCH', '/api/settings/setup', { isDone: !isFirstTime });
    const [name, value] = owner.cookie.split('=') as [string, string];
    await page.context().addCookies([{ name, value, url: this.karaoke.url }]);
    await page.goto(`${this.karaoke.url}/painel`);
    await expect(isFirstTime ? page.getByRole('heading', { name: 'Roteiro' }) : page.getByRole('link', { name: 'Televisão' })).toBeVisible();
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

export const test = base.extend<{ devices: Devices; remote: Remote }, { isRehearsal: boolean; karaoke: Karaoke }>({
  isRehearsal: [false, { scope: 'worker', option: true }],
  karaoke: [
    async ({ isRehearsal }, use) => {
      const karaoke = await Karaoke.start(isRehearsal);
      await use(karaoke);
      await karaoke.dispose();
    },
    { scope: 'worker', timeout: 60_000 },
  ],
  remote: async ({ karaoke }, use) => {
    const remote = await Remote.pair(karaoke);
    await expect.poll(async () => (await remote.call<{ total: number }>('GET', '/api/songs')).total, { message: 'músicas na biblioteca' }).toBeGreaterThanOrEqual(7);
    await remote.clear();
    await use(remote);
  },
  devices: async ({ browser, karaoke }, use, info) => {
    const devices = new Devices(browser, karaoke);
    await use(devices);
    if (info.status !== info.expectedStatus) {
      await info.attach('servidor', { body: karaoke.output, contentType: 'text/plain' });
    }

    await Promise.all(browser.contexts().map((context) => context.close()));
    expect(devices.problems, 'erros no console dos aparelhos').toEqual([]);
  },
});

export { expect };

/** A compilação mais nova, para não testar por engano uma antiga. */
function newest(project: string, program: string): string {
  const [folder] = ['Release', 'Debug']
    .map((mode) => join(root, project, 'bin', mode, 'net10.0'))
    .filter((folder) => existsSync(join(folder, program)))
    .sort((a, b) => builtAt(b) - builtAt(a));
  return folder ? join(folder, program) : fail(`Compile antes: dotnet build ${project}`);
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
