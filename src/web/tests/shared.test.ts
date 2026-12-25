import { beforeAll, describe, expect, it, vi } from 'vitest';
import { ago, bytes, clock, count, names, points } from '@/format';
import { composePoster } from '@/ui/visuals';

describe('textos', () => {
  it('mostra tamanhos de arquivo como as pessoas leem', () => {
    expect([0, 900, 1_500_000, 48_234_496, 1_288_490_189].map(bytes)).toEqual(['0 bytes', '900 bytes', '1,4 MB', '46 MB', '1,2 GB']);
  });

  it('mostra duração como relógio', () => {
    expect(clock(0)).toBe('0:00');
    expect(clock(754_900)).toBe('12:34');
    expect(clock(3_725_000)).toBe('1:02:05');
    expect(clock(-50)).toBe('0:00');
  });

  it('concorda singular e plural em português', () => {
    expect(count(0, 'música', 'músicas')).toBe('0 música');
    expect(count(1, 'música', 'músicas')).toBe('1 música');
    expect(count(1250, 'música', 'músicas')).toBe('1.250 músicas');
  });

  it('usa vírgula decimal nas notas', () => {
    expect(points(87.25)).toBe('87,3');
    expect(points(100)).toBe('100,0');
  });

  it('lista nomes', () => {
    expect(names([])).toBe('');
    expect(names(['Bia'])).toBe('Bia');
    expect(names(['Bia', 'João', 'Rui'])).toBe('Bia, João e Rui');
  });

  it('conta o tempo passado pelo calendário, não por blocos de 24 horas', () => {
    const now = new Date(2026, 4, 10, 0, 30);
    expect(ago(new Date(2026, 4, 10, 0, 29, 40).toISOString(), now)).toBe('agora');
    expect(ago(new Date(2026, 4, 10, 0, 10).toISOString(), now)).toBe('há 20 min');
    expect(ago(new Date(2026, 4, 9, 22, 0).toISOString(), now)).toBe('ontem às 22:00');
  });
});

describe('cartaz das músicas sem capa', () => {
  const fits = (title: string) => composePoster(title.toLocaleUpperCase('pt-BR'));

  it('mantém a ordem das palavras e cabe na área', () => {
    for (const title of ['Oi', 'Evidências', 'Ai Se Eu Te Pego', 'O Que É O Que É', 'Como Nossos Pais Nunca Esqueceram De Cantar Juntos']) {
      const lines = fits(title);
      expect(lines.map((l) => l.text).join(' ')).toBe(title.toLocaleUpperCase('pt-BR'));
      expect(lines.length).toBeLessThanOrEqual(5);
      for (const line of lines) {
        expect(line.y).toBeLessThanOrEqual(234);
        expect(line.size).toBeGreaterThan(10);
      }
    }
  });

  it('avisa com reticências quando o título não cabe inteiro', () => {
    const text = (title: string, words?: number) => composePoster(title, { width: 1160, height: 500, largest: 420, lines: 3, ...(words && { words }) }).map((l) => l.text).join(' ');
    expect(text('A B C D E F G H, I J')).toBe('A B C D E F G H, I…');
    expect(text('A B C D E F G H I, J')).toBe('A B C D E F G H I…');
    expect(text('A B C D E F G H I J', 14)).toBe('A B C D E F G H I J');
  });

  it('preenche também uma área larga, como a da televisão', () => {
    const box = { width: 1200, height: 520, largest: 520, lines: 3 };
    const lines = composePoster('MARIA E JOÃO', box);
    expect(lines.map((l) => l.text).join(' ')).toBe('MARIA E JOÃO');
    expect(Math.max(...lines.map((l) => l.size))).toBeGreaterThan(200);
    expect(lines.at(-1)!.y).toBeLessThanOrEqual(530);
  });

  it('ignora o que está entre parênteses e aceita título vazio', () => {
    expect(fits('Garota de Ipanema (Ao Vivo) [Remaster]').map((l) => l.text).join(' ')).toBe('GAROTA DE IPANEMA');
    expect(fits('   ')).toEqual([]);
  });
});

describe('rotas', () => {
  let match: (pattern: string, current?: string) => Record<string, string> | null;

  beforeAll(async () => {
    vi.stubGlobal('location', { pathname: '/' });
    vi.stubGlobal('addEventListener', () => {});
    ({ match } = await import('@/router'));
  });

  it('casa parâmetros e recusa tamanhos diferentes', () => {
    expect(match('/artistas/:id', '/artistas/12')).toEqual({ id: '12' });
    expect(match('/artistas/:id', '/artistas')).toBeNull();
    expect(match('/generos/:nome', '/generos/Samba%20de%20raiz')).toEqual({ nome: 'Samba de raiz' });
    expect(match('/', '/')).toEqual({});
  });
});
