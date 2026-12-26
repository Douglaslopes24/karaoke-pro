import { describe, expect, it } from 'vitest';
import { BANDS, CURVES, curveOf, decibels, MOST_TONE, OutputCheck, placeOf, PLACES, type Room, TRAIL_SECONDS, trailOf } from '@/mixer';

/** O que o servidor traz numa instalação nova. */
const fresh: Room = { echo: 35, echoMs: 260, echoRepeats: 30, reverb: 45, reverbSeconds: 1.8 };

const place = (value: string): Room => ({ ...fresh, ...PLACES.find((p) => p.value === value)!.room });

it('decibéis levam o sinal, menos o zero', () => {
  expect([decibels(3), decibels(-3), decibels(0)]).toEqual(['+3 dB', '−3 dB', '0 dB']);
});

describe('curvas prontas', () => {
  it.each(CURVES)('$label mexe nas sete faixas, dentro do limite, e é reconhecida', ({ value, equalizer }) => {
    expect(equalizer).toHaveLength(BANDS.length);
    expect(Math.max(...equalizer.map(Math.abs))).toBeLessThanOrEqual(MOST_TONE);
    expect(curveOf([...equalizer])).toBe(value);
  });

  it('uma faixa fora do lugar já não é a curva', () => {
    const [first, ...rest] = CURVES[1].equalizer;
    expect(curveOf([first + 1, ...rest])).toBeNull();
  });
});

describe('lugares prontos', () => {
  it.each(PLACES)('$label é reconhecido depois de escolhido', ({ value }) => {
    expect(placeOf(place(value))).toBe(value);
  });

  it('a instalação nova soa como o palco', () => {
    expect(placeOf(fresh)).toBe('palco');
  });

  it('o que não soa num lugar não o descaracteriza', () => {
    // A sala não tem eco: tanto faz o intervalo que ficou guardado.
    expect(placeOf({ ...place('sala'), echoMs: 555, echoRepeats: 5 })).toBe('sala');
    expect(placeOf({ ...place('sala'), reverb: 46 })).toBeNull();
  });
});

describe('desenho do lugar', () => {
  it('num lugar seco não sobra nada da palavra', () => {
    expect(trailOf(place('seco'))).toEqual({ repeats: [], tail: null });
  });

  it('o eco volta de tanto em tanto tempo, cada vez mais baixo, até ninguém ouvir', () => {
    const { repeats } = trailOf({ ...fresh, echo: 50, echoMs: 300, echoRepeats: 50 });
    expect(repeats.slice(0, 3).map((r) => r.at)).toEqual([0.3, 0.6, 0.9]);
    for (const [i, { at, height }] of repeats.entries()) {
      expect(at).toBeLessThan(TRAIL_SECONDS);
      expect(height).toBeGreaterThan(0);
      expect(height).toBeLessThan(repeats[i - 1]?.height ?? 1);
    }

    // Metade do som a cada volta: quem começa em −12 dB passa de −48 na sétima.
    expect(repeats).toHaveLength(6);
  });

  it('lugar maior demora mais para se calar', () => {
    const ends = [0.7, 1.8, 4.5].map((reverbSeconds) => trailOf({ ...fresh, reverbSeconds }).tail!.end);
    expect(ends).toEqual([...ends].sort((a, b) => a - b));
    expect(ends[2]! / ends[0]!).toBeGreaterThan(3);
  });
});

describe('som nas caixas em palavras', () => {
  const quiet = { peakDb: -80, heldDb: 0 };
  const music = { peakDb: -9, heldDb: 0 };

  it('uma pausa curta na música não vira silêncio', () => {
    const check = new OutputCheck();
    expect(check.verdict(0)).toBe('silent');
    check.add(music, 1000);
    check.add(quiet, 1050);
    expect([check.verdict(2000), check.verdict(2600)]).toEqual(['good', 'silent']);
  });

  it('a proteção só é assunto quando dá para ouvir o que ela faz', () => {
    const check = new OutputCheck();
    check.add({ ...music, heldDb: 3 }, 1000);
    expect(check.verdict(1000)).toBe('good');
    check.add({ ...music, heldDb: 6 }, 1100);
    check.add(music, 1150);
    expect(check.verdict(2000)).toBe('held');
    check.add(music, 3150);
    expect(check.verdict(3150)).toBe('good');
  });
});
