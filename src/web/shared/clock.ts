/** Medidas mais velhas não valem. */
const OLDEST = 60_000;
const MOST = 24;
/** O quanto dois relógios comuns se afastam sozinhos: até um décimo de milissegundo por segundo. */
const DRIFT = 1e-4;
/** Alguns navegadores arredondam o relógio para 1 ms. */
const ROUNDING = 1;

interface Sample {
  offset: number;
  /** A resposta pode ter saído em qualquer ponto da ida e volta: metade dela é o maior erro possível. */
  doubt: number;
  at: number;
}

/** A hora do servidor vista deste aparelho. Os instantes são os de `performance.now()`. */
export class ServerClock {
  private samples: Sample[] = [];
  private best: Sample = { offset: 0, doubt: 0, at: 0 };

  /** Quantas medidas sustentam a hora atual. */
  get measures(): number {
    return this.samples.length;
  }

  /** Conexão nova: o servidor pode ser outro. A hora de antes serve até a primeira medida. */
  reset(): void {
    this.samples = [];
  }

  toServer(time: number): number {
    return time + this.best.offset;
  }

  /** O maior erro possível agora, em milissegundos. */
  doubtAt(now: number): number {
    return this.best.doubt + (now - this.best.at) * DRIFT;
  }

  /**
   * Vale a medida de menor dúvida, e não a média, que os atrasos do Wi-Fi distorcem. As que não combinam
   * com a mais nova saem: o relógio de um tablet para enquanto ele dorme, e as de antes ficaram erradas.
   */
  measure(sentAt: number, serverTime: number, now: number): void {
    const doubt = (now - sentAt) / 2;
    const latest = { offset: serverTime + doubt - now, doubt, at: now };
    const doubtOf = (s: Sample) => s.doubt + (now - s.at) * DRIFT;
    this.samples = this.samples
      .filter((s) => now - s.at < OLDEST && Math.abs(s.offset - latest.offset) <= doubtOf(s) + doubt + ROUNDING)
      .slice(1 - MOST);
    this.samples.push(latest);
    this.best = this.samples.reduce((a, b) => (doubtOf(b) < doubtOf(a) ? b : a));
  }
}
