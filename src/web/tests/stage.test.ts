import { describe, expect, it } from 'vitest';
import type { StageState } from '../shared/protocol';
import { countdown, onTurn, positionAt } from '../shared/stage';

const playing = { durationMs: 180_000, position: { ms: 10_000, at: 5_000, moving: true } };

describe('ponto da música', () => {
  it('anda junto com o relógio do servidor', () => {
    expect(positionAt(playing, 5_000)).toBe(10_000);
    expect(positionAt(playing, 7_500)).toBe(12_500);
  });

  it('fica parado na pausa', () => {
    expect(positionAt({ ...playing, position: { ms: 10_000, at: 5_000, moving: false } }, 99_000)).toBe(10_000);
  });

  it('não passa do fim nem fica negativo', () => {
    expect(positionAt(playing, 500_000)).toBe(180_000);
    expect(positionAt({ ...playing, position: { ms: 0, at: 5_000, moving: true } }, 4_900)).toBe(0);
  });

  it('é zero sem música no palco', () => {
    expect(positionAt(undefined, 1)).toBe(0);
    expect(positionAt({ durationMs: 0, position: null }, 1)).toBe(0);
  });
});

describe('duelo um de cada vez', () => {
  const stage = (turn: StageState['turn'], ...names: string[]) => ({ turn, item: { singers: names.map((name, id) => ({ participant: { id, name } })) } }) as unknown as StageState;

  it('diz de quem é a vez, e nada quando os dois cantam juntos', () => {
    expect([0, 1].map((turn) => onTurn(stage(turn as 0 | 1, 'Bia', 'Rui'))?.name)).toEqual(['Bia', 'Rui']);
    expect(onTurn(stage(null, 'Bia', 'Rui'))).toBeNull();
    expect(onTurn({ turn: 0, item: null } as StageState)).toBeNull();
  });
});

describe('contagem', () => {
  it('mostra segundos inteiros, sem chegar a negativo', () => {
    expect(countdown({ continuesAt: 10_000 }, 0)).toBe(10);
    expect(countdown({ continuesAt: 10_000 }, 9_001)).toBe(1);
    expect(countdown({ continuesAt: 10_000 }, 12_000)).toBe(0);
    expect(countdown({ continuesAt: null }, 0)).toBe(0);
  });
});
