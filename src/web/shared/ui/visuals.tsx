import type { Participant, QrCode } from '../protocol';

/** Pares e trios de tinta do cartaz. O preto por cima passa de 4,5:1 de contraste em todos. */
const INKS: readonly (readonly string[])[] = [
  ['#ffcb1f', '#ff7a1f', '#f2296b'],
  ['#ffd93b', '#8fd14f'],
  ['#ff8fb1', '#ff7a1f'],
  ['#3cc8f4', '#8fe36b'],
  ['#ffb01f', '#f4482f'],
  ['#f6efe2', '#ffcb1f'],
  ['#7fe0c3', '#ffd93b'],
  ['#8ab8ff', '#3fd8e0'],
];

export function inkFor(text: string): number {
  let hash = 7;
  for (const char of text) {
    hash = (hash * 31 + char.codePointAt(0)!) | 0;
  }

  return Math.abs(hash) % INKS.length;
}

export function inksOf(index: number): readonly string[] {
  return INKS[index % INKS.length]!;
}

export function inkGradient(index: number, angle = 160): string {
  return `linear-gradient(${angle}deg, ${INKS[index % INKS.length]!.join(', ')})`;
}

export interface PosterLine {
  text: string;
  size: number;
  y: number;
}

export interface PosterBox {
  width: number;
  height: number;
  /** Corpo da maior letra; sem limite, um título curto viraria uma letra só na tela. */
  largest: number;
  lines: number;
  /** Mais palavras que isto viram letra miúda: o resto sai, com reticências. */
  words?: number;
}

const COVER: PosterBox = { width: 268, height: 226, largest: 150, lines: 5 };
/** Largura média de uma letra da Big Shoulders pesada, em relação ao corpo. */
const LETTER = 0.475;
/** Espaço de uma linha acima da base (um "Á" pede mais que um "A") e abaixo dela (vírgula, cedilha). */
const ascent = (text: string, size: number) => size * (/[À-ÆÈ-ÖØ-Þ]/.test(text) ? 1.02 : 0.86);
const descent = (text: string, size: number) => size * (/[,;ÇQ]/.test(text) ? 0.1 : 0);
const lineHeight = (text: string, size: number) => ascent(text, size) + descent(text, size);

/**
 * Compõe o título como nos cartazes de tipo de madeira: cada linha ocupa a largura toda, então
 * palavras curtas saem enormes. Testa as quebras possíveis e fica com a que melhor preenche. As
 * posições são contadas do topo da área.
 */
export function composePoster(title: string, box: PosterBox = COVER): PosterLine[] {
  const { words: most = 9 } = box;
  const all = title
    .replace(/\s*[([].*?[)\]]\s*/g, ' ')
    .trim()
    .split(/\s+/);
  if (!all[0]) {
    return [];
  }

  const words = all.length > most ? [...all.slice(0, most - 1), `${all[most - 1]!.replace(/[.,;:]+$/, '')}…`] : all;
  let best: { lines: string[]; sizes: number[]; score: number } | null = null;
  for (const lines of breaks(words, box.lines)) {
    let sizes = lines.map((l) => Math.min(box.largest, box.width / (LETTER * Math.max(l.length, 2))));
    const total = sizes.reduce((sum, s, i) => sum + lineHeight(lines[i]!, s), 0);
    const scale = Math.min(1, box.height / total);
    sizes = sizes.map((s) => s * scale);
    const smallest = Math.min(...sizes);
    const score = Math.min(1, total / box.height) * 2 + scale + smallest / (box.height * 0.265);
    if (!best || score > best.score) {
      best = { lines, sizes, score };
    }
  }

  const height = best!.sizes.reduce((sum, s, i) => sum + lineHeight(best!.lines[i]!, s), 0);
  let y = (box.height - height) / 2;
  return best!.lines.map((text, i) => {
    const size = best!.sizes[i]!;
    const baseline = y + ascent(text, size);
    y += lineHeight(text, size);
    return { text, size, y: baseline - size * 0.07 };
  });
}

/** Todas as maneiras de repartir as palavras em até tantas linhas, sem mudar a ordem. */
function* breaks(words: readonly string[], most: number): Generator<string[]> {
  yield [words.join(' ')];
  for (let i = 1; most > 1 && i < words.length; i++) {
    const first = words.slice(0, i).join(' ');
    for (const rest of breaks(words.slice(i), most - 1)) {
      yield [first, ...rest];
    }
  }
}

interface PosterProps {
  title: string;
  artist: string;
  cover?: string | null;
}

/** As linhas de um cartaz, cada uma esticada até a largura que lhe cabe. */
export function PosterText({ text, box = COVER, x = 0, y = 0, align = 'middle' }: { text: string; box?: PosterBox; x?: number; y?: number; align?: 'start' | 'middle' }) {
  return (
    <g fill="#141013" font-family="var(--display)" font-weight="900">
      {composePoster(text.toLocaleUpperCase('pt-BR'), box).map((line, i) => (
        <text key={i} x={align === 'start' ? x : x + box.width / 2} y={y + line.y} font-size={line.size} text-anchor={align} textLength={line.text.length > 1 ? Math.min(box.width, line.text.length * line.size * 0.52) : undefined} lengthAdjust="spacingAndGlyphs">
          {line.text}
        </text>
      ))}
    </g>
  );
}

/** Capa da música. Sem imagem no arquivo, imprime um cartaz com o nome dela. */
export function Poster({ title, artist, cover }: PosterProps) {
  if (cover) {
    return <img class="poster" src={`/media/covers/${cover}`} alt="" loading="lazy" decoding="async" />;
  }

  const inks = INKS[inkFor(artist || title)]!;
  const id = `ink-${inkFor(artist || title)}`;
  return (
    <svg class="poster" viewBox="0 0 300 300" aria-hidden="true">
      <defs>
        <linearGradient id={id} x1="0" y1="0" x2="0.35" y2="1">
          {inks.map((color, i) => (
            <stop key={color} offset={i / (inks.length - 1)} stop-color={color} />
          ))}
        </linearGradient>
      </defs>
      <rect width="300" height="300" fill={`url(#${id})`} />
      <PosterText text={title} x={16} y={16} />
      <rect x="16" y="256" width="268" height="3" fill="#141013" />
      <text x="16" y="280" font-family="var(--body)" font-weight="700" font-size="17" fill="#141013" style={{ fontStretch: '78%' }}>
        {artist.length > 34 ? `${artist.slice(0, 33)}…` : artist}
      </text>
    </svg>
  );
}

interface AvatarProps {
  person: Pick<Participant, 'name' | 'color' | 'avatar'>;
  size?: number;
}

export function Avatar({ person, size = 44 }: AvatarProps) {
  return (
    <span class="avatar" style={{ '--size': `${size}px`, background: inkGradient(person.color) }} aria-hidden="true">
      {person.avatar ? <img src={`/media/avatars/${person.avatar}`} alt="" decoding="async" /> : person.name.slice(0, 1)}
    </span>
  );
}

export function QrImage({ code, label }: { code: QrCode; label: string }) {
  return (
    <svg class="qr" viewBox={`0 0 ${code.size} ${code.size}`} shape-rendering="crispEdges" role="img" aria-label={label}>
      <path d={code.path} fill="#141013" />
    </svg>
  );
}

/** Marca: o K do cartaz, impresso sobre a tinta em degradê. */
export function Logo({ size = 40 }: { size?: number }) {
  return (
    <svg width={size} height={size} viewBox="0 0 48 48" aria-hidden="true">
      <defs>
        <linearGradient id="logo-ink" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="#ffcb1f" />
          <stop offset="0.5" stop-color="#ff7a1f" />
          <stop offset="1" stop-color="#f2296b" />
        </linearGradient>
      </defs>
      <rect width="48" height="48" rx="9" fill="url(#logo-ink)" />
      <path d="M13 9h7v13L30 9h8L27 22.500 39 39h-8.400L22 26.600l-2 2.500V39h-7z" fill="#141013" />
    </svg>
  );
}
