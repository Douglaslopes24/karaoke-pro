/** Medidas repartidas em faixas iguais em volta do ponto certo. */
export interface Scale {
  /** Largura de cada faixa. */
  width: number;
  /** Faixas para cada lado do centro. A da ponta junta tudo o que passa dela. */
  each: number;
  unit: string;
  sides: readonly [before: string, exact: string, after: string];
}

export interface Band {
  /** O meio da faixa; zero é o ponto certo. */
  middle: number;
  count: number;
}

/** Quanto a voz ficou fora do tom, em centésimos de semitom. */
export const TUNE: Scale = { width: 20, each: 5, unit: 'centésimos', sides: ['abaixo', 'no tom', 'acima'] };

/** Quanto a voz entrou fora da hora. */
export const TIME: Scale = { width: 50, each: 5, unit: 'ms', sides: ['antes', 'na hora', 'depois'] };

export function bands(values: readonly number[], { width, each }: Scale): Band[] {
  const result = Array.from({ length: 2 * each + 1 }, (_, i) => ({ middle: (i - each) * width, count: 0 }));
  for (const value of values) {
    result[Math.min(2 * each, Math.max(0, Math.round(value / width) + each))]!.count++;
  }

  return result;
}

/** "no tom", "de 10 a 30 centésimos acima", "mais de 90 centésimos abaixo". */
export function bandText(middle: number, { width, each, unit, sides }: Scale): string {
  if (middle === 0) {
    return sides[1];
  }

  const near = Math.abs(middle) - width / 2;
  const range = Math.abs(middle) >= each * width ? `mais de ${near}` : `de ${near} a ${near + width}`;
  return `${range} ${unit} ${middle < 0 ? sides[0] : sides[2]}`;
}
