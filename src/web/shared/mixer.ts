import type { Mix } from './protocol';

/** O centro de cada faixa do equalizador. */
export const BANDS = ['63 Hz', '160 Hz', '400 Hz', '1 kHz', '2,5 kHz', '6,3 kHz', '16 kHz'] as const;

/** Até onde o tom sobe e desce, em decibéis. */
export const MOST_TONE = 12;

export function decibels(db: number): string {
  return `${db > 0 ? '+' : db < 0 ? '−' : ''}${Math.abs(db)} dB`;
}

/** Curvas prontas do equalizador, com o nome do que resolvem. */
export const CURVES = [
  { value: 'plano', label: 'Plano', equalizer: [0, 0, 0, 0, 0, 0, 0] },
  { value: 'festa', label: 'Festa', equalizer: [5, 3, -1, -2, 0, 3, 4] },
  { value: 'voz', label: 'Voz à frente', equalizer: [1, 0, -2, -4, -4, -1, 1] },
  { value: 'pequena', label: 'Caixinha', equalizer: [-9, 2, 3, 0, 0, 2, 2] },
  { value: 'madrugada', label: 'Madrugada', equalizer: [-9, -6, -1, 0, 0, -1, -2] },
] as const;

export type Curve = (typeof CURVES)[number]['value'];

export function curveOf(equalizer: readonly number[]): Curve | null {
  return CURVES.find((curve) => curve.equalizer.every((db, i) => db === equalizer[i]))?.value ?? null;
}

/** O que faz um lugar soar como soa. */
export type Room = Pick<Mix, 'echo' | 'echoMs' | 'echoRepeats' | 'reverb' | 'reverbSeconds'>;

/** Lugares prontos. O que não soa num deles fica como estava. */
export const PLACES: readonly { value: string; label: string; room: Partial<Room> }[] = [
  { value: 'seco', label: 'Seco', room: { echo: 0, reverb: 0 } },
  { value: 'estudio', label: 'Estúdio', room: { echo: 20, echoMs: 110, echoRepeats: 10, reverb: 32, reverbSeconds: 1 } },
  { value: 'sala', label: 'Sala', room: { echo: 0, reverb: 45, reverbSeconds: 0.7 } },
  { value: 'palco', label: 'Palco', room: { echo: 35, echoMs: 260, echoRepeats: 30, reverb: 45, reverbSeconds: 1.8 } },
  { value: 'catedral', label: 'Catedral', room: { echo: 0, reverb: 62, reverbSeconds: 4.5 } },
  { value: 'videoke', label: 'Videokê', room: { echo: 58, echoMs: 330, echoRepeats: 45, reverb: 35, reverbSeconds: 1.2 } },
];

export function placeOf(room: Room): string | null {
  return PLACES.find((place) => (Object.keys(place.room) as (keyof Room)[]).every((field) => place.room[field] === room[field]))?.value ?? null;
}

/** Quanto tempo o desenho de um lugar mostra, em segundos. */
export const TRAIL_SECONDS = 2.4;

/** Abaixo disto ninguém ouve o que sobrou da voz. */
const TRAIL_FLOOR_DB = -48;

/** A palavra curta que o desenho mostra se apagando. */
export const WORD_SECONDS = 0.14;

export interface Trail {
  /** As repetições do eco: a hora, em segundos, e a altura, de 0 a 1. */
  repeats: { at: number; height: number }[];
  /** O que o lugar devolve quando a palavra acaba: de que altura parte e em que segundo some. */
  tail: { height: number; end: number } | null;
}

/** O que sobra de uma palavra curta em cada lugar, na escala em que o ouvido percebe. */
export function trailOf({ echo, echoMs, echoRepeats, reverb, reverbSeconds }: Room): Trail {
  const height = (level: number) => (level > 0 ? 1 - (20 * Math.log10(level)) / TRAIL_FLOOR_DB : 0);
  const repeats = [];
  for (let n = 1, level = strength(echo); height(level) > 0 && (n * echoMs) / 1000 < TRAIL_SECONDS; n++, level *= echoRepeats / 100) {
    repeats.push({ at: (n * echoMs) / 1000, height: height(level) });
  }

  // Um lugar grande demora para se encher de som: a palavra curta não chega a acordá-lo inteiro.
  const filled = Math.sqrt(1 - 10 ** ((-6 * WORD_SECONDS) / reverbSeconds));
  const top = height(strength(reverb) * filled);
  return { repeats, tail: top > 0 ? { height: top, end: WORD_SECONDS + (top * -TRAIL_FLOOR_DB * reverbSeconds) / 60 } : null };
}

/** De uma força de 0 a 100 para o que multiplica o som: a mesma conta do servidor. */
function strength(percent: number): number {
  return (percent / 100) ** 2;
}

export type OutputVerdict = 'silent' | 'good' | 'held';

export const OUTPUT_VERDICTS: Record<OutputVerdict, string> = {
  silent: 'Nada saindo agora',
  good: 'Limpo, sem distorção',
  held: 'Forte demais: a proteção está segurando. Abaixe a música ou as vozes.',
};

const HEARD_DB = -50;
const HEARD_LASTS = 1500;
/** Até aqui a proteção trabalha sem ninguém perceber. */
const UNNOTICED_DB = 4;
const HELD_LASTS = 2000;

/** Junta as leituras da saída e diz em palavras se o som está bom. */
export class OutputCheck {
  private heardAt = -Infinity;
  private heldAt = -Infinity;

  add(level: { peakDb: number; heldDb: number }, now: number): void {
    if (level.peakDb > HEARD_DB) {
      this.heardAt = now;
    }

    if (level.heldDb > UNNOTICED_DB) {
      this.heldAt = now;
    }
  }

  verdict(now: number): OutputVerdict {
    return now - this.heldAt < HELD_LASTS ? 'held' : now - this.heardAt < HEARD_LASTS ? 'good' : 'silent';
  }
}
