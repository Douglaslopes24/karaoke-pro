import { names } from '@/format';
import type { DuetKind, Participant, SingingMode } from '@/protocol';

/** Quem vai cantar e de que jeito. */
export interface Lineup {
  people: number[];
  mode: SingingMode;
  duet: DuetKind | null;
}

/** Ajusta o modo ao número de pessoas: uma canta sozinha, três ou mais formam um grupo. */
export function arrange(people: number[], previous: Lineup, parts: number): Lineup {
  if (people.length < 2) {
    return { people, mode: 'solo', duet: null };
  }

  if (people.length > 2) {
    return { people, mode: 'group', duet: null };
  }

  const mode = previous.mode === 'solo' ? 'duet' : previous.mode;
  return { people, mode, duet: chooseKind(mode, previous.duet, parts) };
}

/**
 * De que jeito os dois cantam. No duelo, juntos ou um de cada vez; no dueto, só há duas partes separadas
 * quando a referência da música traz duas vozes escritas.
 */
export function chooseKind(mode: SingingMode, previous: DuetKind | null, parts: number): DuetKind | null {
  if (mode !== 'duet') {
    return mode === 'duel' && previous === 'turns' ? 'turns' : null;
  }

  const duet = previous === 'turns' || (previous === 'parts' && parts < 2) ? null : previous;
  return duet ?? (parts > 1 ? 'parts' : 'together');
}

const DUETS = { together: 'dueto', alternating: 'dueto revezado', parts: 'dueto a duas vozes', turns: 'dueto' };

/** "Bia e Rui · dueto" */
export function lineupText(people: readonly Participant[], mode: SingingMode, duet: DuetKind | null): string {
  if (people.length === 0) {
    return 'Quem quiser canta';
  }

  return [names(people.map((p) => p.name)), modeText(mode, duet)].filter(Boolean).join(' · ');
}

/** Vazio quando a pessoa canta sozinha. */
export function modeText(mode: SingingMode, duet: DuetKind | null): string {
  return { solo: '', duet: DUETS[duet ?? 'together'], duel: duet === 'turns' ? 'duelo, um de cada vez' : 'duelo', group: 'grupo' }[mode];
}
