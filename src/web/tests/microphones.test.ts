import { describe, expect, it } from 'vitest';
import { cents, height, lit, silentMicrophone, SoundCheck, stageMicrophone } from '@/microphones';
import type { Meter, Microphone, MicrophonesState } from '@/protocol';

const reading = (change: Partial<Meter>): Meter => ({ id: 'a', peakDb: -14, levelDb: -20, noiseDb: -60, clipped: false, voice: true, note: 57, noteName: 'Lá 3', wobble: 8, load: 0.01, cuts: 0, loweredDb: 0, ...change });

/** Ouve a mesma leitura por um tempo e diz o veredito no fim. */
function listen(check: SoundCheck, from: number, ms: number, change: Partial<Meter> = {}) {
  for (let now = from; now <= from + ms; now += 50) {
    check.add(reading(change), now);
  }

  return check.verdict(from + ms);
}

describe('medidor', () => {
  it('vai do silêncio ao máximo sem sair da escala', () => {
    expect([-120, -60, -30, 0, 6].map(height)).toEqual([0, 0, 0.5, 1, 1]);
  });

  it('acende luzes inteiras, nunca meia luz', () => {
    expect([-90, -58, -30.4, -30, 0, 6].map((db) => lit(db, 30) * 30)).toEqual([0, 1, 15, 15, 30, 30]);
  });

  it('mostra quanto falta para a nota mais próxima', () => {
    expect([57, 57.1, 56.8, 57.49].map(cents)).toEqual([0, 10, -20, 49]);
  });
});

describe('passagem de som', () => {
  it('espera alguém cantar e esquece depois que a pessoa para', () => {
    const check = new SoundCheck();
    expect(listen(check, 0, 1000, { voice: false, peakDb: -50 })).toBe('waiting');
    expect(listen(check, 1000, 1000)).toBe('good');
    expect(listen(check, 2000, 3000, { voice: false, peakDb: -50 })).toBe('good');
    expect(listen(check, 5000, 2000, { voice: false, peakDb: -50 })).toBe('waiting');
  });

  it('diz se está fraco, forte, estourando ou com barulho demais', () => {
    expect(listen(new SoundCheck(), 0, 1000, { peakDb: -34 })).toBe('weak');
    expect(listen(new SoundCheck(), 0, 1000, { peakDb: -1 })).toBe('loud');
    expect(listen(new SoundCheck(), 0, 1000, { peakDb: 0, clipped: true })).toBe('clipping');
    expect(listen(new SoundCheck(), 0, 1000, { noiseDb: -25 })).toBe('noisy');
  });

  it('muda de opinião pouco depois de o ganho mudar', () => {
    const check = new SoundCheck();
    listen(check, 0, 2000, { peakDb: -1 });
    expect(listen(check, 2000, 300, { peakDb: -10 })).toBe('loud');
    expect(listen(check, 2300, 1500, { peakDb: -10 })).toBe('good');
  });
});

describe('microfones do palco', () => {
  const microphone = (id: string, state: Microphone['state']) => ({ id, name: `Microfone ${id}`, state }) as Microphone;
  const state = (onStage: (string | null)[]): MicrophonesState => ({ microphones: [microphone('a', 'listening'), microphone('b', 'missing'), microphone('c', 'idle')], onStage: { take: 1, microphones: onStage }, calibrating: null });

  it('cada cantor com o seu', () => {
    expect(stageMicrophone(state(['c', 'a']), 1)?.id).toBe('a');
    expect(stageMicrophone(state(['c', null]), 1)).toBeUndefined();
    expect(stageMicrophone(undefined, 0)).toBeUndefined();
  });

  it('só avisa da falta de um microfone que alguém está usando', () => {
    expect(silentMicrophone(state(['a', 'b']))?.id).toBe('b');
    expect(silentMicrophone(state(['a', 'c']))).toBeUndefined();
    expect(silentMicrophone({ ...state(['b']), onStage: null })).toBeUndefined();
  });
});
