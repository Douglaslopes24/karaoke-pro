import { describe, expect, it } from 'vitest';
import { ServerClock } from '@/clock';

/** Um aparelho e o servidor, cada um com o seu relógio, e a rede entre os dois. */
class Link {
  readonly clock = new ServerClock();
  /** O relógio do aparelho. */
  now = 5000;
  /** O quanto o servidor está à frente dele. */
  ahead = 123_456;
  /** O quanto o relógio do aparelho atrasa, em partes por milhão. */
  slow = 0;

  pass(ms: number): void {
    this.now += ms;
    this.ahead += (ms * this.slow) / 1e6;
  }

  /** O aparelho dorme: o relógio dele para, o do servidor não. */
  sleep(ms: number): void {
    this.ahead += ms;
  }

  /** Pergunta a hora; a pergunta leva `there` para chegar e a resposta, `back`. */
  ask(there: number, back: number): void {
    const sentAt = this.now;
    this.pass(there);
    const answer = this.now + this.ahead;
    this.pass(back);
    this.clock.measure(sentAt, answer, this.now);
  }

  get error(): number {
    return Math.abs(this.clock.toServer(this.now) - (this.now + this.ahead));
  }
}

/** Sorteio que se repete igual a cada vez. */
function dice(seed: number): () => number {
  return () => {
    seed = (seed * 1_664_525 + 1_013_904_223) % 4_294_967_296;
    return seed / 4_294_967_296;
  };
}

describe('hora do servidor no aparelho', () => {
  it('fica com a medida mais rápida, e não com a média', () => {
    const link = new Link();
    link.ask(180, 4);
    expect(link.error).toBe(88);
    link.ask(3, 2);
    link.ask(6, 160);
    expect(link.error).toBeLessThan(1);
    expect(link.clock.doubtAt(link.now)).toBeCloseTo(2.5, 1);
  });

  it('acerta de novo na primeira resposta depois que o tablet dormiu', () => {
    const link = new Link();
    for (let i = 0; i < 10; i++) {
      link.ask(2, 2);
      link.pass(4000);
    }

    link.sleep(30_000);
    expect(link.error).toBe(30_000);
    // O Wi-Fi que acaba de acordar demora; a dúvida é grande, mas a hora de antes já não vale.
    link.ask(150, 30);
    expect(link.error).toBeLessThanOrEqual(90);
    link.pass(120);
    link.ask(3, 4);
    expect(link.error).toBeLessThan(1);
  });

  it('uma resposta de antes do cochilo só engana até a próxima', () => {
    const link = new Link();
    link.ask(2, 2);
    const sentAt = link.now;
    const answer = link.now + link.ahead;
    link.sleep(8000);
    link.pass(15);
    link.clock.measure(sentAt, answer, link.now);
    expect(link.error).toBeGreaterThan(7900);
    link.ask(9, 5);
    expect(link.error).toBeLessThan(3);
  });

  it('acompanha relógios que se afastam durante a noite, com o Wi-Fi ruim', () => {
    const random = dice(7);
    for (const slow of [100, -100]) {
      const link = new Link();
      link.slow = slow;
      const delay = () => 2 + random() * 12 + (random() < 0.15 ? random() * 400 : 0);
      let worst = 0;
      for (let i = 0; i < (3 * 3600) / 4; i++) {
        link.ask(delay(), delay());
        link.pass(4000);
        expect(link.error).toBeLessThanOrEqual(link.clock.doubtAt(link.now) + 1e-6);
        worst = Math.max(worst, i > 5 ? link.error : 0);
      }

      expect(worst).toBeLessThan(12);
    }
  });

  it('não joga fora medidas boas porque uma demorou', () => {
    const link = new Link();
    for (let i = 0; i < 5; i++) {
      link.ask(3, 3);
    }

    link.ask(1, 900);
    expect(link.clock.measures).toBe(6);
    expect(link.error).toBeLessThan(0.1);
  });
});
