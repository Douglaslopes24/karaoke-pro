import type { AudioConnection, Meter, Microphone, MicrophonesState } from './protocol';

export const CONNECTIONS: Record<AudioConnection, string> = { unknown: '', jack: 'P2', usb: 'USB', bluetooth: 'Bluetooth', hdmi: 'HDMI', asio: 'ASIO', virtual: 'virtual' };

/** O pedaço da escala que interessa: abaixo disto é silêncio. */
export const LOWEST_DB = -60;

/** Altura no medidor, de 0 a 1. */
export function height(db: number): number {
  return Math.min(1, Math.max(0, 1 - db / LOWEST_DB));
}

/** A mesma altura numa escada de luzes, em que cada luz acende inteira. */
export function lit(db: number, lights: number): number {
  return Math.round(height(db) * lights) / lights;
}

/** Distância até a nota mais próxima, em centésimos de semitom, de -50 a 50. */
export function cents(note: number): number {
  return Math.round((note - Math.round(note)) * 100);
}

/** O microfone de quem está no palco, pela ordem dos cantores. */
export function stageMicrophone(state: MicrophonesState | undefined, singer: number): Microphone | undefined {
  const id = state?.onStage?.microphones[singer];
  return id ? state.microphones.find((m) => m.id === id) : undefined;
}

/** O primeiro microfone do palco que parou de ouvir. */
export function silentMicrophone(state: MicrophonesState | undefined): Microphone | undefined {
  return state?.microphones.find((m) => (m.state === 'missing' || m.state === 'failed') && state.onStage?.microphones.includes(m.id));
}

export type Verdict = 'waiting' | 'clipping' | 'loud' | 'weak' | 'noisy' | 'good';

export const VERDICTS: Record<Verdict, string> = {
  waiting: 'Cante ou fale para testar',
  clipping: 'Estourando na entrada',
  loud: 'Forte demais: abaixe o ganho',
  weak: 'Fraco: aumente o ganho',
  noisy: 'Muito barulho em volta',
  good: 'Bom nível',
};

const LOUD_DB = -3;
const WEAK_DB = -26;
const LEAST_OVER_NOISE_DB = 18;
const FORGETS_DB_PER_SECOND = 5;
const PAUSE = 200;
const VOICE_LASTS = 4000;
const CLIP_LASTS = 2000;

/** Passagem de som: junta as leituras do medidor e diz se o nível está bom para cantar. */
export class SoundCheck {
  private loudest = -Infinity;
  private noise = 0;
  private voiceAt = -Infinity;
  private clippedAt = -Infinity;

  add(meter: Meter, now: number): void {
    if (meter.clipped) {
      this.clippedAt = now;
    }

    if (meter.voice) {
      // Esquece aos poucos, e só enquanto a pessoa canta: uma pausa para respirar não muda a opinião.
      const elapsed = Math.min(now - this.voiceAt, PAUSE);
      this.loudest = Math.max(this.loudest - (elapsed / 1000) * FORGETS_DB_PER_SECOND, meter.peakDb);
      this.noise = meter.noiseDb;
      this.voiceAt = now;
    }
  }

  verdict(now: number): Verdict {
    if (now - this.clippedAt < CLIP_LASTS) {
      return 'clipping';
    }

    if (now - this.voiceAt > VOICE_LASTS) {
      return 'waiting';
    }

    return this.loudest > LOUD_DB ? 'loud' : this.loudest < WEAK_DB ? 'weak' : this.loudest - this.noise < LEAST_OVER_NOISE_DB ? 'noisy' : 'good';
  }
}
