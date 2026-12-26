import { appendFileSync, writeFileSync } from 'node:fs';
import { createConnection, type Socket } from 'node:net';
import { parseArgs } from 'node:util';
import { chromium, type CDPSession, type Page } from '@playwright/test';
import { Devices, Karaoke, Link, plug, Remote, type Stage } from './karaoke.ts';
import makeSamples from './samples.ts';
import { inkTiming, lyricLines, measureClock, median } from './sync.ts';

// Uma festa que não para: televisão, tablets, celular e painel de verdade, dois microfones cantando, uma
// multidão de aparelhos e gente mexendo em tudo ao mesmo tempo. A cada minuto confere se o programa continua
// do mesmo tamanho e se a letra continua na hora.
//
//   npm run noite -- --minutos 60 --aparelhos 40 --medidas medidas.csv
const { values: options } = parseArgs({
  options: {
    minutos: { type: 'string', default: '10' },
    aparelhos: { type: 'string', default: '40' },
    semente: { type: 'string', default: '1' },
    medidas: { type: 'string' },
  },
});
const MINUTES = Number(options.minutos);
const CROWD = Number(options.aparelhos);

/** O começo da festa ainda está abrindo telas e aquecendo o código: a comparação começa depois. */
const WARM_UP = Math.max(1, Math.min(10, MINUTES / 4));

/** Em menos tempo que isso a memória do servidor ainda está se acomodando. */
const SHORTEST_TO_JUDGE = 30;

const SONGS = ['Escala', 'Disco', 'Canção do Exílio', 'Marcha Soldado', 'Noite Feliz', 'Ode à Alegria'];
const PEOPLE = ['Marina', 'Rui', 'Bia', 'Zeca', 'Dona Lourdes', 'Tio Paulo'];

interface Health {
  memoryMb: number;
  heapMb: number;
  threads: number;
  handles: number;
  cpuSeconds: number;
  databaseMb: number;
}

interface Measure extends Health {
  minute: number;
  songs: number;
  /** Do pedido de um aparelho até cada um da multidão saber, em milissegundos; infinito se alguém não soube. */
  spreadTypical: number;
  spreadWorst: number;
  /** Quanto a letra está fora da hora na televisão. */
  ink: number;
  tvHeapMb: number;
  tvNodes: number;
  tvListeners: number;
  tabletHeapMb: number;
  tabletNodes: number;
  tabletListeners: number;
}

/** A mesma semente repete a mesma noite. */
let seed = Number(options.semente);
const random = () => {
  seed = (seed * 48271) % 2147483647;
  return seed / 2147483647;
};
const pick = <T>(list: readonly T[]) => list[Math.floor(random() * list.length)]!;
const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

/** Os outros convidados: cada um com o celular ligado no karaokê, sem abrir um navegador para cada. */
class Crowd {
  private readonly sockets = new Set<WebSocket>();
  private readonly deaf: Socket[] = [];
  private onVolume = (_: WebSocket, _volume: number): void => undefined;

  private constructor(
    private readonly karaoke: Karaoke,
    private readonly guests: Remote[],
  ) {}

  static async gather(karaoke: Karaoke, size: number): Promise<Crowd> {
    const guests: Remote[] = [];
    for (let i = 0; i < size; i++) {
      guests.push(await Remote.pair(karaoke, `Convidado ${i + 1}`));
    }

    const crowd = new Crowd(karaoke, guests);
    guests.forEach((guest) => crowd.join(guest));
    guests.slice(0, 2).forEach((guest) => crowd.ignore(guest));
    return crowd;
  }

  get size(): number {
    return this.sockets.size;
  }

  /**
   * Quanto cada um que está ouvindo leva para saber de um volume novo. Só a primeira vez conta: o mesmo volume
   * chega de novo quando alguém mexe em outra parte do som, e quando um celular volta para a festa.
   */
  async learn(volume: number, change: () => Promise<unknown>): Promise<number[]> {
    const waiting = new Set([...this.sockets].filter((socket) => socket.readyState === WebSocket.OPEN));
    const times: number[] = [];
    const asked = performance.now();
    this.onVolume = (socket, heard) => {
      if (heard === volume && waiting.delete(socket)) {
        times.push(performance.now() - asked);
      }
    };
    await change();
    await pause(700);
    this.onVolume = () => undefined;
    return [...times, ...[...waiting].filter((socket) => socket.readyState === WebSocket.OPEN).map(() => Infinity)];
  }

  /** Alguém desliga a tela do celular, ou sai de perto do Wi-Fi, e volta. */
  async wander(): Promise<void> {
    const gone = [...this.sockets].filter(() => random() < 0.3);
    gone.forEach((socket) => socket.close());
    await pause(500 + random() * 2000);
    this.guests.slice(0, gone.length).forEach((guest) => this.join(guest));
  }

  leave(): void {
    this.sockets.forEach((socket) => socket.close());
    this.deaf.forEach((socket) => socket.destroy());
  }

  private join(guest: Remote): void {
    const socket = guest.listen(['server', 'queue', 'stage', 'sound', 'participants', 'library', 'score', 'scoreboard'], (topic, data) => {
      if (topic === 'sound') {
        this.onVolume(socket, data.musicVolume);
      }
    });
    this.sockets.add(socket);
    socket.onclose = () => this.sockets.delete(socket);
  }

  /** Um aparelho travado: continua conectado, mas não lê mais nada do que recebe. */
  private ignore(guest: Remote): void {
    const socket = createConnection(this.karaoke.port, '127.0.0.1', () => {
      socket.write(
        ['GET /ws HTTP/1.1', `Host: 127.0.0.1:${this.karaoke.port}`, 'Connection: Upgrade', 'Upgrade: websocket', 'Sec-WebSocket-Version: 13', 'Sec-WebSocket-Key: a2FyYW9rZS1wcm8ta2FyYQ==', `Origin: ${this.karaoke.url}`, `Cookie: ${guest.cookie}`, '', ''].join('\r\n'),
      );
      socket.pause();
    });
    socket.on('error', () => undefined);
    this.deaf.push(socket);
  }
}

/** Quanto uma página está usando, depois de jogar fora o que ela não precisa mais. */
class Weight {
  private constructor(private readonly session: CDPSession) {}

  static async of(page: Page): Promise<Weight> {
    const session = await page.context().newCDPSession(page);
    await session.send('Performance.enable');
    return new Weight(session);
  }

  async measure(): Promise<{ heapMb: number; nodes: number; listeners: number }> {
    await this.session.send('HeapProfiler.collectGarbage');
    const { metrics } = await this.session.send('Performance.getMetrics');
    const read = (name: string) => metrics.find((m) => m.name === name)!.value;
    return { heapMb: read('JSHeapUsedSize') / 1048576, nodes: read('Nodes'), listeners: read('JSEventListeners') };
  }
}

await makeSamples();
const karaoke = await Karaoke.start(true);
const browser = await chromium.launch({ channel: process.env.KARAOKE_NAVEGADOR, args: ['--autoplay-policy=no-user-gesture-required'] });
const devices = new Devices(browser, karaoke);
// A rede do segundo tablet cai de propósito.
devices.isOutage = true;
const failures: string[] = [];
const measures: Measure[] = [];
let songs = 0;
let changes = 0;
let isOver = false;
/** Enquanto se mede a letra, ninguém mexe no palco. */
let isHushed = false;

try {
  const owner = await karaoke.owner();
  const remote = await Remote.pair(karaoke, 'Quem opera');
  await plug(karaoke, 'usb', 'interface');
  const { microphones } = await owner.call<{ microphones: { id: string }[] }>('GET', '/api/microphones');
  for (const { id } of microphones) {
    await owner.call('PATCH', `/api/microphones/${id}`, { monitor: true, volume: 60, noise: 'light', bass: 2 });
  }

  await owner.call('PATCH', '/api/settings/stage', { autoPlay: true, announceSeconds: 2, resultsSeconds: 4 });
  await owner.call('PATCH', '/api/settings/mix', { bass: 3, echo: 30, reverb: 30 });
  const wifi = await Link.to(karaoke);
  const [tv, panel, tablet, far, phone] = [await devices.tv(), await devices.panel(), await devices.tablet(), await devices.tablet(wifi.url), await devices.phone()];
  await panel.goto(`${karaoke.url}/painel/microfones`);
  const crowd = await Crowd.gather(karaoke, CROWD);
  const [tvWeight, tabletWeight] = [await Weight.of(tv), await Weight.of(tablet)];
  const clock = await measureClock(tv);
  say(`${CROWD} convidados, 5 telas e 2 microfones. A festa dura ${MINUTES} minutos.`);

  /** Chama alguém para cantar sempre que a fila está acabando. */
  const keepSinging = async () => {
    const { items } = await remote.call<{ items: unknown[] }>('GET', '/api/queue');
    for (let i = items.length; i < 3; i++) {
      const singers = [pick(PEOPLE), pick(PEOPLE)];
      const isPair = singers[0] !== singers[1] && random() < 0.5;
      await remote.queue(pick(SONGS), isPair ? singers : [singers[0]!], isPair ? pick([{ mode: 'duet' }, { mode: 'duet', duet: 'together' }, { mode: 'duel' }]) : {});
    }

    const { phase } = await remote.stage();
    if (phase === 'idle' || phase === 'paused') {
      await remote.call('POST', '/api/stage/play');
    }
  };

  /** O que as pessoas fazem numa festa. */
  const mischief: (() => Promise<unknown>)[] = [
    async () => {
      await remote.call('POST', '/api/stage/pause');
      await pause(600);
      await remote.call('POST', '/api/stage/play');
    },
    async () => remote.call('POST', '/api/stage/seek', { positionMs: random() * 15_000 }),
    async () => remote.call('POST', '/api/stage/skip', { take: (await remote.stage()).take }),
    async () => remote.call('POST', '/api/stage/restart'),
    async () => remote.call('PATCH', '/api/settings/mix', { treble: Math.round(random() * 12 - 6), echo: Math.round(random() * 60), reverbSeconds: 0.5 + random() * 3 }),
    async () => karaoke.room(`cantar 1 ${Math.round(random() * 60 - 30)} ${Math.round(random() * 80)}`),
    async () => {
      await karaoke.room('desligar usb');
      await pause(1500 + random() * 3000);
      await karaoke.room('ligar usb');
    },
    async () => crowd.wander(),
    async () => {
      await wifi.cut();
      await pause(2000 + random() * 4000);
      await wifi.restore();
    },
    async () => {
      for (const name of ['Músicas', 'Artistas', 'Placar', 'Cantores', 'Início']) {
        await tablet.getByRole('button', { name, exact: true }).click();
        await pause(300);
      }
    },
    async () => phone.reload(),
    async () => {
      for (const name of ['Som', 'Biblioteca', 'Pontuação', 'Microfones']) {
        await panel.getByRole('link', { name, exact: true }).click();
        await pause(300);
      }
    },
    async () => far.reload().catch(() => undefined),
  ];

  const started = performance.now();
  const minutes = () => (performance.now() - started) / 60_000;
  const party = (async () => {
    let take = 0;
    while (!isOver) {
      if (isHushed) {
        await pause(200);
        continue;
      }

      await attempt('a fila', keepSinging);
      if (random() < 0.5) {
        await attempt('a bagunça', pick(mischief));
      }

      const stage = await remote.stage().catch(() => null);
      if (stage?.phase === 'playing' && stage.take !== take) {
        take = stage.take;
        songs++;
      }

      await pause(1500 + random() * 4000);
    }
  })();

  /** Mexe no volume sem parar até a hora marcada, e vê quando a multidão fica sabendo de cada ajuste. */
  const spread = async (until: number) => {
    const times: number[] = [];
    do {
      const music = 40 + (changes++ % 40);
      times.push(...(await crowd.learn(music, () => remote.call('PUT', '/api/sound/volume', { music }))));
    } while (performance.now() < until);
    return { typical: median(times), worst: Math.max(...times) };
  };

  /** Pinta a letra na hora? Espera uma música com letra e confere sem ninguém mexer nela. */
  const ink = async () => {
    isHushed = true;
    try {
      for (let i = 0; i < 6; i++) {
        const before = await remote.stage();
        const lines = before.phase === 'playing' && before.position?.moving ? await lyricLines(remote).catch(() => []) : [];
        const samples = lines.some((line) => line.end > before.position!.ms + 4000) ? await inkTiming(tv, before, lines, clock, 6) : [];
        if (samples.length >= 2 && isSamePlace(before, await remote.stage())) {
          return median(samples.map((s) => s.late));
        }

        await attempt('a fila', keepSinging);
        await pause(2500);
      }

      return NaN;
    } finally {
      isHushed = false;
    }
  };

  while (minutes() < MINUTES) {
    const known = await spread(Math.min(performance.now() + 60_000, started + MINUTES * 60_000));
    // Sem a limpeza, o que ninguém usa mais e ainda não foi recolhido pareceria memória presa.
    await karaoke.room('limpar');
    const health = await owner.call<Health>('GET', '/api/system');
    const [late, onTv, onTablet] = [await ink(), await tvWeight.measure(), await tabletWeight.measure()];
    const measure: Measure = {
      minute: minutes(),
      songs,
      ...health,
      spreadTypical: known.typical,
      spreadWorst: known.worst,
      ink: late,
      tvHeapMb: onTv.heapMb,
      tvNodes: onTv.nodes,
      tvListeners: onTv.listeners,
      tabletHeapMb: onTablet.heapMb,
      tabletNodes: onTablet.nodes,
      tabletListeners: onTablet.listeners,
    };
    measures.push(measure);
    record(measure);
  }

  isOver = true;
  await party;
  crowd.leave();
  await wifi.cut();
  judge();
} catch (error) {
  failures.push(String(error instanceof Error ? error.stack : error));
} finally {
  isOver = true;
  await browser.close();
  await karaoke.dispose();
}

console.log(failures.length === 0 ? '\nA festa terminou como começou.' : `\nProblemas:\n${failures.map((f) => `  - ${f}`).join('\n')}`);
process.exit(failures.length === 0 ? 0 : 1);

/** Dois pedidos podem se cruzar, e o servidor recusa o que não faz mais sentido; só o inesperado é defeito. */
async function attempt(what: string, action: () => Promise<unknown>): Promise<void> {
  try {
    await action();
  } catch (error) {
    const text = String(error);
    if (!/: 409 /.test(text)) {
      failures.push(`${what}: ${text.split('\n')[0]}`);
    }
  }
}

function isSamePlace(a: Stage, b: Stage): boolean {
  return a.take === b.take && !!a.position && !!b.position && b.position.moving && Math.abs(b.position.ms - a.position.ms - (b.position.at - a.position.at)) < 20;
}

/** Compara o fim da festa com o que ela era depois de aquecer. */
function judge(): void {
  const settled = measures.filter((m) => m.minute > WARM_UP);
  if (settled.length === 0) {
    failures.push('A festa acabou antes de aquecer, e não há o que julgar: use --minutos 2 ou mais');
    return;
  }

  const third = Math.max(1, Math.floor(settled.length / 3));
  const [first, last] = [settled.slice(0, third), settled.slice(-third)];
  const low = (list: Measure[], read: (m: Measure) => number) => Math.min(...list.map(read));
  const grew = (what: string, read: (m: Measure) => number, allowed: number) => {
    const [before, after] = [low(first, read), low(last, read)];
    say(`${what}: ${round(before)} → ${round(after)}`);
    if (after - before > allowed) {
      failures.push(`${what} cresceu de ${round(before)} para ${round(after)}`);
    }
  };
  grew('Memória do servidor (MB)', (m) => m.memoryMb, MINUTES < SHORTEST_TO_JUDGE ? Infinity : 60);
  grew('Memória em uso no servidor (MB)', (m) => m.heapMb, MINUTES < SHORTEST_TO_JUDGE ? Infinity : 15);
  grew('Linhas de execução', (m) => m.threads, 12);
  grew('Arquivos e conexões abertos', (m) => m.handles, 60);
  grew('Memória da televisão (MB)', (m) => m.tvHeapMb, 6);
  grew('Elementos na televisão', (m) => m.tvNodes, 1500);
  grew('Ouvintes na televisão', (m) => m.tvListeners, 60);
  grew('Memória do tablet (MB)', (m) => m.tabletHeapMb, 8);
  grew('Elementos no tablet', (m) => m.tabletNodes, 4000);
  grew('Ouvintes no tablet', (m) => m.tabletListeners, 400);

  const inks = settled.map((m) => m.ink).filter((n) => !Number.isNaN(n));
  say(`Letra: ${inks.length} medidas, a pior ${Math.max(...inks.map(Math.abs))} ms fora da hora`);
  if (Math.abs(median(inks)) > 45) {
    failures.push(`A letra terminou ${median(inks)} ms fora da hora`);
  }

  const typical = median(settled.map((m) => m.spreadTypical));
  const worst = settled.map((m) => m.spreadWorst);
  say(`${changes} ajustes de volume: um aparelho fica sabendo em ${round(typical)} ms e, na pior vez, em ${round(Math.max(...worst))} ms`);
  if (CROWD > 0 && !(typical <= 150)) {
    failures.push(`Os aparelhos levam ${round(typical)} ms para saber de uma mudança`);
  }

  const unheard = worst.filter((ms) => ms === Infinity).length;
  if (unheard > 0) {
    failures.push(`Em ${unheard} de ${worst.length} minutos algum aparelho não soube de um ajuste`);
  }

  const complaints = karaoke.output.split('\n').filter((line) => /\b(fail|crit|error)\b.*:/i.test(line.slice(0, 40)));
  if (complaints.length > 0) {
    failures.push(`O servidor registrou ${complaints.length} erros; o primeiro: ${complaints[0]}`);
  }

  const missed = karaoke.output.split('\n').filter((line) => /Faltou áudio/.test(line));
  say(`${songs} músicas; em ${missed.length} faltou áudio`);
  const surprises = devices.problems.filter((p) => !/WebSocket|ERR_|Failed to (fetch|load resource)/.test(p));
  if (surprises.length > 0) {
    failures.push(`As telas registraram ${surprises.length} erros; o primeiro: ${surprises[0]}`);
  }
}

function record(measure: Measure): void {
  const names = Object.keys(measure).filter((name) => typeof measure[name as keyof Measure] === 'number') as (keyof Measure)[];
  if (options.medidas) {
    if (measures.length === 1) {
      writeFileSync(options.medidas, `${names.join(',')}\n`);
    }

    appendFileSync(options.medidas, `${names.map((name) => round(measure[name])).join(',')}\n`);
  }

  const m = measure;
  say(
    `${m.minute.toFixed(1).padStart(6)} min | ${String(m.songs).padStart(3)} músicas | servidor ${m.memoryMb} MB (${m.heapMb} em uso), ${m.threads} linhas, ${m.handles} abertos, banco ${m.databaseMb} MB | TV ${round(m.tvHeapMb)} MB, ${m.tvNodes} | tablet ${round(m.tabletHeapMb)} MB, ${m.tabletNodes} | aviso ${round(m.spreadTypical)}/${round(m.spreadWorst)} ms | letra ${Number.isNaN(m.ink) ? '–' : `${m.ink} ms`}`,
  );
}

function round(value: number): number {
  return Math.round(value * 10) / 10;
}

function say(text: string): void {
  console.log(text);
}
