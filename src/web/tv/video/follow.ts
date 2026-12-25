/** Abaixo disto ninguém percebe; corrigir só causaria soluços. */
const NOTICEABLE = 22;
const SETTLED = 7;
/** Longe demais para alcançar correndo: pula. */
export const TOO_FAR = 400;
const MAX_NUDGE = 0.08;
const WINDOW = 5;

/**
 * Mantém a imagem junto do som. O vídeo nunca manda no tempo: quando se afasta da música, anda um
 * pouco mais rápido ou mais devagar até alcançar.
 */
export class Follower {
  private errors: number[] = [];
  private correcting = false;

  /** Afastamento atual em milissegundos; positivo, a imagem está adiantada. */
  get error(): number {
    const sorted = [...this.errors].sort((a, b) => a - b);
    return sorted[sorted.length >> 1] ?? 0;
  }

  /** @returns A velocidade para o vídeo, ou nulo se ele precisa pular. */
  next(error: number): number | null {
    this.errors = [...this.errors.slice(1 - WINDOW), error];
    const typical = this.error;
    // Um quadro atrasado não é motivo para pular; três seguidos são.
    if (Math.abs(typical) > TOO_FAR && this.errors.length >= 3) {
      this.reset();
      return null;
    }

    this.correcting = Math.abs(typical) > (this.correcting ? SETTLED : NOTICEABLE);
    return this.correcting ? 1 - Math.max(-MAX_NUDGE, Math.min(MAX_NUDGE, typical / 900)) : 1;
  }

  reset(): void {
    this.errors = [];
    this.correcting = false;
  }
}
