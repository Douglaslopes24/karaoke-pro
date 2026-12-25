import { describe, expect, it } from 'vitest';
import type { LyricLine } from '@/protocol';
import { CdgPlayer, HEIGHT, WIDTH } from '../tv/cdg/player';
import { breakRows, canBreakBetween, paintedAt, type Piece } from '../tv/lyrics/layout';
import { entranceAt, schedule, turnAt } from '../tv/lyrics/schedule';
import { Follower } from '../tv/video/follow';

const line = (start: number, end: number): LyricLine => ({ start, end, voice: 'any', syllables: [[start, end, 'lá']] });

describe('vez de cada linha', () => {
  it('a primeira já está na tela e as outras sobem antes de serem cantadas', () => {
    const turns = schedule([line(5000, 7000), line(7100, 9000), line(12_000, 14_000), line(30_000, 32_000)]);
    // Coladas: sobe um pouco antes. Com folga: logo depois da anterior. Pausa longa: respira primeiro.
    expect(turns.map((t) => t.focusAt)).toEqual([-Infinity, 6850, 9120, 14_600]);
    expect(turns.map((t) => t.rest)).toEqual([5000, 100, 3000, 16_000]);
    expect([0, 6849, 6850, 9500, 99_000].map((ms) => turnAt(turns, ms))).toEqual([0, 0, 1, 2, 3]);
  });

  it('linhas sobrepostas nunca voltam para trás', () => {
    const turns = schedule([line(0, 9000), line(2000, 3000), line(2100, 4000)]);
    expect(turns.map((t) => t.focusAt)).toEqual([-Infinity, 1750, 1850]);
    expect(turnAt([], 10)).toBe(0);
  });

  it('conta a entrada só depois de uma pausa', () => {
    const [first, second, third] = schedule([line(5000, 7000), line(8000, 9000), line(30_000, 32_000)]);
    expect(entranceAt(first!, 1000)).toEqual({ seconds: 0, beats: 3 });
    expect(entranceAt(first!, 3500)).toEqual({ seconds: 0, beats: 2 });
    expect(entranceAt(first!, 5000)).toBeNull();
    expect(entranceAt(second!, 7500)).toBeNull();
    expect(entranceAt(third!, 10_500)).toEqual({ seconds: 20, beats: 3 });
    expect(entranceAt(third!, 27_500)).toEqual({ seconds: 0, beats: 3 });
  });
});

describe('fileiras da letra', () => {
  /** Palavras de larguras dadas, separadas por um espaço de 10. */
  const words = (...widths: number[]): Piece[] => {
    let x = 0;
    return widths.map((width, i) => {
      const piece = { start: i * 100, end: i * 100 + 80, from: x, to: x + width, canBreak: i > 0 };
      x += width + 10;
      return piece;
    });
  };

  it('uma linha que cabe não é quebrada', () => {
    expect(breakRows(words(100, 100, 100), 400)).toEqual([0]);
    expect(breakRows([], 400)).toEqual([]);
  });

  it('usa o mínimo de fileiras e deixa as larguras parecidas', () => {
    // Encher a primeira deixaria só a última palavra embaixo.
    expect(breakRows(words(100, 100, 100, 100), 330)).toEqual([0, 2]);
    expect(breakRows(words(300, 50, 50, 50, 50, 50, 50), 400)).toEqual([0, 1]);
    expect(breakRows(words(200, 200, 200, 200, 200, 200), 450)).toEqual([0, 2, 4]);
  });

  it('não corta palavra no meio, mesmo larga demais', () => {
    const pieces = words(300, 300, 100).map((p, i) => ({ ...p, canBreak: i === 2 }));
    expect(breakRows(pieces, 200)).toEqual([0, 2]);
    expect(canBreakBetween('ca', 'sa')).toBe(false);
    expect(canBreakBetween('a ', 'casa')).toBe(true);
    expect(canBreakBetween('guarda-', 'chuva')).toBe(true);
    expect(canBreakBetween('歌', 'う')).toBe(true);
  });

  it('pinta cada sílaba no tempo dela e espera entre uma e outra', () => {
    const row = words(100, 50);
    expect(paintedAt(row, -5)).toBe(0);
    expect(paintedAt(row, 40)).toBe(50);
    expect(paintedAt(row, 90)).toBe(100);
    expect(paintedAt(row, 140)).toBe(135);
    expect(paintedAt(row, 9999)).toBe(160);
  });
});

describe('vídeo junto do som', () => {
  /** Simula um vídeo de 25 quadros por segundo com ruído na medida. */
  function run(start: number, seconds: number, drift = 0): { error: number; jumps: number; steady: number } {
    const follower = new Follower();
    let error = start;
    let jumps = 0;
    let steady = 0;
    for (let i = 0; i < seconds * 25; i++) {
      const rate = follower.next(error + (i % 3) * 6 - 6);
      if (rate === null) {
        jumps++;
        error = 30;
      } else {
        steady = rate === 1 ? steady + 1 : 0;
        error += 40 * (rate * (1 + drift) - 1);
      }
    }

    return { error, jumps, steady };
  }

  it('alcança sem pular e depois não mexe mais', () => {
    for (const start of [150, -150, 300, -300]) {
      const { error, jumps, steady } = run(start, 12);
      expect(Math.abs(error)).toBeLessThan(15);
      expect(jumps).toBe(0);
      expect(steady).toBeGreaterThan(50);
    }
  });

  it('longe demais, pula uma vez só', () => {
    expect(run(5000, 10)).toMatchObject({ jumps: 1 });
  });

  it('um engasgo isolado não provoca pulo', () => {
    const follower = new Follower();
    [2, -3, 1].forEach((e) => follower.next(e));
    expect(follower.next(900)).toBe(1);
  });

  it('acompanha um relógio que anda um pouco diferente', () => {
    expect(Math.abs(run(0, 60, 0.0005).error)).toBeLessThan(35);
  });
});

describe('CD+G', () => {
  const command = (instruction: number, ...data: number[]): number[] => [9, instruction, 0, 0, ...data, ...Array<number>(16 - data.length).fill(0), 0, 0, 0, 0];
  const file = (...packets: number[][]) => new Uint8Array(packets.flat());
  /** Vermelho na cor 1, verde na 2. */
  const palette = command(30, 0, 0, 0x3c, 0, 0x03, 0x30);
  const full = Array<number>(12).fill(0x3f);
  const at = (player: CdgPlayer, x: number, y: number) => player.memory[y * 300 + x];

  it('desenha blocos nas cores certas e ignora o que não é karaokê', () => {
    const player = new CdgPlayer(file(palette, command(1, 2), [0, 6, 0, 0, ...Array<number>(20).fill(1)], command(6, 2, 1, 1, 1, 0x20, ...full.slice(1))));
    expect(player.durationMs).toBeCloseTo(13.3, 1);
    expect(player.seek(1000)).toBe(true);
    expect(player.colors[1]).toBe(0xff0000ff);
    expect(player.colors[2]).toBe(0xff00ff00);
    // Primeira linha do bloco: só o ponto da esquerda está aceso.
    expect([at(player, 6, 12), at(player, 7, 12), at(player, 11, 13), at(player, 12, 13)]).toEqual([1, 2, 1, 2]);
    expect(player.seek(1000)).toBe(false);
  });

  it('desenhar duas vezes com inversão apaga', () => {
    const tile = command(38, 0, 3, 5, 5, ...full);
    const player = new CdgPlayer(file(tile, tile));
    player.seek(4);
    expect(at(player, 30, 60)).toBe(3);
    player.seek(7);
    expect(at(player, 30, 60)).toBe(0);
  });

  it('voltar na música refaz a imagem daquele ponto', () => {
    const player = new CdgPlayer(file(command(1, 4), command(1, 7)));
    player.seek(100);
    expect(at(player, 0, 0)).toBe(7);
    player.seek(4);
    expect(at(player, 0, 0)).toBe(4);
  });

  it('rola a imagem dando a volta ou abrindo espaço', () => {
    const tile = command(6, 0, 5, 0, 0, ...full);
    const copied = new CdgPlayer(file(tile, command(24, 0, 0, 0x20)));
    copied.seek(100);
    expect([at(copied, 0, 0), at(copied, 0, 210)]).toEqual([0, 5]);
    const filled = new CdgPlayer(file(tile, command(20, 9, 0x10, 0)));
    filled.seek(100);
    expect([at(filled, 0, 0), at(filled, 6, 0), at(filled, 12, 0)]).toEqual([9, 5, 0]);
  });

  it('a imagem ampliada mostra a área visível com cantos suaves', () => {
    const player = new CdgPlayer(file(palette, command(2, 1), command(6, 0, 1, 1, 1, 0x20, 0x30, 0x38, 0x3c, 0x3e, ...Array<number>(7).fill(0x3f))));
    player.seek(1000);
    const out = new Uint32Array(WIDTH * 2 * HEIGHT * 2);
    player.drawDoubled(out);
    expect(player.borderColor).toBe('rgb(255 0 0)');
    const red = player.colors[1]!;
    const black = player.colors[0]!;
    // A escada da diagonal ganha meio degrau: o canto entre dois pontos acesos também acende.
    expect([out[0], out[2 * WIDTH * 2 + 1], out[2]]).toEqual([red, red, black]);
    expect(out[WIDTH * 2 + 2]).toBe(red);
  });
});
