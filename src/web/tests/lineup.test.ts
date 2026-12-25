import { describe, expect, it } from 'vitest';
import { arrange, chooseKind, lineupText, type Lineup } from '@/lineup';
import { composePoster } from '../shared/ui/visuals';

const nobody: Lineup = { people: [], mode: 'solo', duet: null };

describe('quem vai cantar', () => {
  it('uma pessoa canta sozinha, duas fazem dueto e três viram grupo', () => {
    expect(arrange([1], nobody, 1)).toEqual({ people: [1], mode: 'solo', duet: null });
    expect(arrange([1, 2], nobody, 1)).toEqual({ people: [1, 2], mode: 'duet', duet: 'together' });
    expect(arrange([1, 2, 3], nobody, 1)).toEqual({ people: [1, 2, 3], mode: 'group', duet: null });
  });

  it('só oferece "cada um a sua parte" quando a música tem duas vozes', () => {
    expect(arrange([1, 2], nobody, 2).duet).toBe('parts');
    expect(arrange([1, 2], { people: [1, 2], mode: 'duet', duet: 'parts' }, 1).duet).toBe('together');
  });

  it('mantém o duelo escolhido ao trocar uma das pessoas', () => {
    expect(arrange([1, 3], { people: [1, 2], mode: 'duel', duet: null }, 1)).toEqual({ people: [1, 3], mode: 'duel', duet: null });
  });

  it('um de cada vez é só do duelo, e fica ao trocar uma das pessoas', () => {
    expect(chooseKind('duel', 'turns', 1)).toBe('turns');
    expect(chooseKind('duel', 'parts', 2)).toBeNull();
    expect(chooseKind('duet', 'turns', 1)).toBe('together');
    expect(chooseKind('duet', 'turns', 2)).toBe('parts');
    expect(arrange([1, 3], { people: [1, 2], mode: 'duel', duet: 'turns' }, 1).duet).toBe('turns');
    expect(arrange([1, 2, 3], { people: [1, 2], mode: 'duel', duet: 'turns' }, 1).duet).toBeNull();
  });

  it('descreve o grupo em uma linha', () => {
    const person = (name: string) => ({ id: 1, name, color: 0, avatar: null, createdBy: '' });
    expect(lineupText([], 'solo', null)).toBe('Quem quiser canta');
    expect(lineupText([person('Bia')], 'solo', null)).toBe('Bia');
    expect(lineupText([person('Bia'), person('Rui')], 'duet', 'parts')).toBe('Bia e Rui · dueto a duas vozes');
    expect(lineupText([person('Bia'), person('Rui')], 'duel', 'turns')).toBe('Bia e Rui · duelo, um de cada vez');
  });
});

describe('cartaz', () => {
  it('mantém qualquer título dentro da área impressa', () => {
    for (const title of ['É', 'SE...', 'ÁGUAS DE MARÇO', 'COMO É GRANDE O MEU AMOR POR VOCÊ', 'INCONSTITUCIONALISSIMAMENTE', 'A B C D E F G H I J K L']) {
      const lines = composePoster(title);
      expect(lines.length).toBeGreaterThan(0);
      expect(lines[0]!.y - lines[0]!.size * 0.92).toBeGreaterThan(-20);
      expect(lines[lines.length - 1]!.y).toBeLessThan(230);
    }
  });
});
