import type { Page } from '@playwright/test';
import type { Remote, Stage } from './karaoke.ts';
import { BIT_SIZE, BITS, FRAMES_PER_SECOND } from './samples.ts';

/** Diferença entre o relógio desta página e o do servidor, medida sem usar nada do programa dela. */
export function measureClock(page: Page): Promise<number> {
  return page.evaluate(async () => {
    const socket = new WebSocket(`ws://${location.host}/ws?as=tv`);
    await new Promise((done) => (socket.onopen = done));
    let best = { trip: Infinity, offset: 0 };
    socket.onmessage = (event) => {
      const message = JSON.parse(event.data);
      const now = performance.now();
      if (message.t === 'pong' && now - message.c < best.trip) {
        best = { trip: now - message.c, offset: message.s + (now - message.c) / 2 - now };
      }
    };
    for (let i = 0; i < 12; i++) {
      socket.send(JSON.stringify({ t: 'ping', c: performance.now() }));
      await new Promise((done) => setTimeout(done, 40));
    }

    socket.close();
    return best.offset;
  });
}

/** Quanto a imagem está adiantada em relação à música, lendo o número escrito em cada quadro. */
export async function videoError(page: Page, remote: Remote, clock: number, seconds: number): Promise<{ frames: number; typical: number }> {
  const { video } = await remote.call<{ video: { gapMs: number } }>('GET', '/api/stage/sheet');
  const errors = await page.evaluate(
    async ({ stage, clock, seconds, gapMs, bits, size, fps }) => {
      const element = document.querySelector('video')!;
      const canvas = document.createElement('canvas');
      canvas.width = bits * size;
      canvas.height = size;
      const drawing = canvas.getContext('2d', { willReadFrequently: true })!;
      const found: number[] = [];
      for (const until = performance.now() + seconds * 1000; performance.now() < until; ) {
        const time = await new Promise<number>(requestAnimationFrame);
        const { ms, at, moving } = stage.position!;
        const music = ms + (moving ? time + clock - at : 0);
        drawing.drawImage(element, 0, element.videoHeight - size, bits * size, size, 0, 0, bits * size, size);
        const { data } = drawing.getImageData(0, size / 2, bits * size, 1);
        let frame = 0;
        for (let bit = 0; bit < bits; bit++) {
          frame |= Number(data[(bit * size + size / 2) * 4]! > 125) << bit;
        }

        found.push(((frame + 0.5) * 1000) / fps - music - gapMs);
      }

      return found;
    },
    { stage: await remote.stage(), clock, seconds, gapMs: video.gapMs, bits: BITS, size: BIT_SIZE, fps: FRAMES_PER_SECOND },
  );
  return { frames: errors.length, typical: median(errors) };
}

/** Quanto a bola do teste está adiantada em relação ao segundo do servidor, pela altura dela em cada quadro. */
export async function ballError(page: Page, clock: number, seconds: number): Promise<number> {
  const errors = await page.evaluate(
    async ({ clock, seconds }) => {
      const ball = document.querySelector('.sync-ball')!;
      const seen: { time: number; height: number }[] = [];
      for (const until = performance.now() + seconds * 1000; performance.now() < until; ) {
        const time = await new Promise<number>(requestAnimationFrame);
        seen.push({ time, height: -new DOMMatrix(getComputedStyle(ball).transform).m42 });
      }

      const top = Math.max(...seen.map((s) => s.height));
      const refresh = seen.slice(1).map((s, i) => s.time - seen[i]!.time);
      const frame = [...refresh].sort((a, b) => a - b)[refresh.length >> 1]!;
      return seen.slice(1).map(({ time, height }, i) => {
        // Quem é jogado para cima sobe e desce numa parábola: a altura e o sentido dizem em que ponto está.
        const side = Math.sqrt(Math.max(0, 1 - height / top));
        const turn = (1 + (height < seen[i]!.height ? side : -side)) / 2;
        // O que é desenhado agora aparece no quadro seguinte.
        const error = turn * 1000 - ((time + frame + clock) % 1000);
        return ((((error + 500) % 1000) + 1000) % 1000) - 500;
      });
    },
    { clock, seconds },
  );
  return median(errors);
}

export interface InkSample {
  text: string;
  /** Diferença, em milissegundos, entre a tinta e o tempo escrito na letra; positivo, atrasada. */
  late: number;
}

/** Acompanha a pintura da letra e compara o começo e o fim de cada fileira com o tempo da música. */
export function inkTiming(page: Page, stage: Stage, lines: Line[], clock: number, seconds: number): Promise<InkSample[]> {
  return page.evaluate(
    async ({ stage, lines, clock, seconds }) => {
      const rows = new Map<Element, { text: string; painted: number }>();
      const events: { text: string; edge: 'start' | 'end'; at: number }[] = [];
      for (const until = performance.now() + seconds * 1000; performance.now() < until; ) {
        const time = await new Promise<number>(requestAnimationFrame);
        const music = stage.position!.ms + time + clock - stage.position!.at;
        for (const row of document.querySelectorAll<HTMLElement>('.lyric-row')) {
          const width = row.offsetWidth;
          const painted = Math.round(width + new DOMMatrix(getComputedStyle(row.querySelector('.wipe')!).transform).m41);
          const known = rows.get(row);
          if (known && known.painted <= 0 && painted > 0) {
            events.push({ text: known.text, edge: 'start', at: music });
          }

          if (known && known.painted < width && painted >= width) {
            events.push({ text: known.text, edge: 'end', at: music });
          }

          rows.set(row, { text: row.firstChild!.textContent!, painted });
        }
      }

      return events.map(({ text, edge, at }) => {
        // O mesmo verso pode voltar na música: vale a repetição mais próxima.
        const expected = lines
          .filter((line) => line.syllables.map((s) => s[2]).join('').includes(text))
          .map((line) => {
            const whole = line.syllables.map((s) => s[2]).join('');
            const from = whole.indexOf(text);
            let length = 0;
            const inside = line.syllables.filter((s) => {
              const begins = length;
              length += s[2].length;
              return begins + s[2].trimEnd().length > from && begins < from + text.length;
            });
            return edge === 'start' ? inside[0]![0] : inside.at(-1)![1];
          })
          .sort((a, b) => Math.abs(a - at) - Math.abs(b - at))[0]!;
        return { text: `${edge === 'start' ? 'início' : 'fim'} de “${text}”`, late: Math.round(at - expected) };
      });
    },
    { stage, lines, clock, seconds },
  );
}

export interface Line {
  start: number;
  end: number;
  voice: string;
  syllables: [start: number, end: number, text: string][];
}

export async function lyricLines(remote: Remote): Promise<Line[]> {
  return (await remote.call<{ lyrics: { lines: Line[] } }>('GET', '/api/stage/sheet')).lyrics.lines;
}

export function median(values: number[]): number {
  return [...values].sort((a, b) => a - b)[values.length >> 1] ?? NaN;
}
