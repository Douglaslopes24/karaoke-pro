import type { LyricLine, LyricVoice } from '@/protocol';
import { breakRows, canBreakBetween, paintedAt, type Piece } from './layout';
import { COUNTED_REST, entranceAt, schedule, turnAt, type Turn } from './schedule';

export interface BoardOptions {
  lines: readonly LyricLine[];
  /** Só o tempo de cada linha é conhecido: ela acende inteira. */
  wholeLines: boolean;
  /** Nome de quem canta cada voz; sem nome, a troca de voz não é anunciada. */
  names: Partial<Record<LyricVoice, string>>;
  /** Pouco espaço: a linha da vez fica no topo, sem mostrar a que passou. */
  compact: boolean;
}

interface Row {
  element: HTMLElement;
  pieces: Piece[];
  /** Onde a fileira começa na linha sem quebras. */
  from: number;
  width: number;
  wipe: HTMLElement;
  ink: HTMLElement;
  painted: number;
}

interface Line {
  element: HTMLElement;
  rows: Row[];
  /** Topo do texto e fim da linha, medidos na coluna. */
  top: number;
  bottom: number;
  entrance: { element: HTMLElement; seconds: HTMLElement } | null;
  isPainting: boolean;
}

/** Quanto cada linha aparece, conforme a distância da linha da vez. */
const FADES: Record<number, string> = { [-1]: '0.18', 0: '1', 1: '0.56', 2: '0.34', 3: '0.2' };
const COMPACT_FADES: Record<number, string> = { 0: '1', 1: '0.6' };

/** Folga em volta do texto, em frações do corpo, para o corte da tinta não comer acentos e pontas. */
const PAD = 0.12;
/** Uma linha continua acesa até a voz terminar, mesmo que a vez já seja da próxima. */
const STILL_SINGING = 60;

/**
 * A letra na televisão: uma coluna que sobe linha a linha e uma tinta que passa por cima das
 * sílabas. A pintura só move camadas prontas, sem redesenhar o texto a cada quadro.
 */
export class LyricsBoard {
  private readonly turns: Turn<LyricLine>[];
  private readonly column = element('div', 'lyrics-column');
  private lines: Line[] = [];
  private current = -1;
  private lastMs = Number.NaN;
  private anchor = 0;
  private width = 0;
  private height = 0;

  constructor(
    private readonly host: HTMLElement,
    private readonly options: BoardOptions,
  ) {
    this.turns = schedule(options.lines);
    host.replaceChildren(this.column);
    this.layout();
  }

  /** Mede e quebra as linhas; de novo, só se o espaço mudou. */
  layout(): void {
    const { options, turns, column, host } = this;
    if (host.clientWidth === this.width && host.clientHeight === this.height) {
      return;
    }

    const width = (this.width = host.clientWidth);
    this.height = host.clientHeight;
    const size = parseFloat(getComputedStyle(column).fontSize);
    const pad = Math.ceil(size * PAD);
    column.replaceChildren();
    column.classList.add('still');
    column.style.setProperty('--pad', `${pad}px`);
    let voice: LyricVoice = 'any';
    this.lines = turns.map((turn) => {
      const line = element('div', `lyric voice-${turn.line.voice}`);
      let entrance: Line['entrance'] = null;
      if (turn.rest >= COUNTED_REST) {
        const box = element('div', 'entrance');
        const seconds = element('span', 'entrance-seconds');
        box.append(seconds, element('i'), element('i'), element('i'));
        line.append(box);
        entrance = { element: box, seconds };
      }

      const name = options.names[turn.line.voice];
      if (name && turn.line.voice !== voice) {
        const label = element('div', 'who');
        label.textContent = name;
        line.append(label);
      }

      voice = turn.line.voice;
      column.append(line);
      return { element: line, rows: [], top: 0, bottom: 0, entrance, isPainting: false };
    });

    // Primeiro mede todas, depois monta todas: alternar faria o navegador refazer a página a cada linha.
    const probes = turns.map((turn, i) => {
      const probe = element('div', 'lyric-probe');
      probe.textContent = turn.line.syllables.map((s) => s[2]).join('');
      this.lines[i]!.element.append(probe);
      return probe;
    });
    const measured = turns.map((turn, i) => measure(probes[i]!, turn.line));
    turns.forEach((turn, i) => {
      probes[i]!.remove();
      const pieces = measured[i]!;
      const line = this.lines[i]!;
      const cuts = breakRows(pieces, width - pad * 2);
      const widest = Math.max(...cuts.map((cut, r) => pieces[(cuts[r + 1] ?? pieces.length) - 1]!.to - pieces[cut]!.from));
      const shrink = Math.min(1, (width - pad * 2) / Math.max(1, widest));
      if (shrink < 1) {
        // Uma palavra só já passa da tela.
        line.element.style.fontSize = `${shrink * 100}%`;
      }

      line.rows = cuts.map((cut, r) => {
        const own = pieces.slice(cut, cuts[r + 1]).map((p) => ({ ...p, from: p.from * shrink, to: p.to * shrink }));
        const text = turn.line.syllables
          .slice(cut, cuts[r + 1])
          .map((s) => s[2])
          .join('')
          .trim();
        const from = own[0]!.from;
        const rowWidth = Math.ceil(own.at(-1)!.to - from) + pad * 2;
        const row = element('div', 'lyric-row');
        const wipe = element('div', 'wipe');
        const ink = element('div', 'ink');
        row.style.width = `${rowWidth}px`;
        row.append(text, wipe);
        ink.textContent = text;
        wipe.append(ink);
        line.element.append(row);
        return { element: row, pieces: own, from: from - pad, width: rowWidth, wipe, ink, painted: Number.NaN };
      });
    });

    // O texto da vez fica sempre na mesma altura; o nome e a contagem aparecem acima dele.
    for (const line of this.lines) {
      const last = line.rows.at(-1)!.element;
      line.top = line.rows[0]!.element.offsetTop;
      line.bottom = last.offsetTop + last.offsetHeight;
    }

    this.anchor = Math.round(options.compact ? size * 0.95 : host.clientHeight * 0.28);
    this.current = -1;
    this.lastMs = Number.NaN;
  }

  draw(ms: number): void {
    if (ms === this.lastMs || this.lines.length === 0) {
      return;
    }

    const jumped = !(ms - this.lastMs >= 0 && ms - this.lastMs < 1000);
    this.lastMs = ms;
    const current = turnAt(this.turns, ms);
    if (current !== this.current || jumped) {
      this.moveTo(current, jumped);
    }

    for (let i = 0; i < this.lines.length; i++) {
      const { line } = this.turns[i]!;
      const isPainting = ms >= line.start && ms < line.end + STILL_SINGING;
      if (jumped || isPainting || this.lines[i]!.isPainting) {
        this.paint(this.lines[i]!, line, ms);
      }

      if (isPainting !== this.lines[i]!.isPainting) {
        this.lines[i]!.isPainting = isPainting;
        this.fade(i);
      }
    }

    this.count(ms);
  }

  dispose(): void {
    this.host.replaceChildren();
  }

  /** Linha da vez, para o diagnóstico. */
  get focus(): number {
    return this.current;
  }

  private moveTo(current: number, jumped: boolean): void {
    this.current = current;
    this.column.classList.toggle('still', jumped);
    this.column.style.transform = `translate3d(0, ${this.anchor - this.lines[current]!.top}px, 0)`;
    this.lines.forEach((line, i) => {
      this.fade(i);
      // Só o que está para ser pintado vira camada própria da placa de vídeo.
      line.element.classList.toggle('near', i === current || i === current + 1);
    });
  }

  private fade(index: number): void {
    const line = this.lines[index]!;
    const fades = this.options.compact ? COMPACT_FADES : FADES;
    // Linha que não cabe inteira só aparece quando subir.
    const fits = line.bottom - this.lines[this.current]!.top + this.anchor <= this.height;
    const opacity = line.isPainting ? '1' : ((fits || index === this.current ? fades[index - this.current] : null) ?? '0');
    if (line.element.style.opacity !== opacity) {
      line.element.style.opacity = opacity;
    }
  }

  private paint(line: Line, { start }: LyricLine, ms: number): void {
    for (const row of line.rows) {
      const reach = this.options.wholeLines ? (ms >= start ? row.width : 0) : paintedAt(row.pieces, ms) - row.from;
      // Antes da primeira sílaba nada aparece, nem a folga da borda.
      const painted = ms < row.pieces[0]!.start ? 0 : ms >= row.pieces.at(-1)!.end ? row.width : snap(reach);
      if (painted !== row.painted) {
        row.painted = painted;
        const hidden = row.width - painted;
        row.wipe.style.transform = `translate3d(${-hidden}px, 0, 0)`;
        row.ink.style.transform = `translate3d(${hidden}px, 0, 0)`;
      }
    }
  }

  private count(ms: number): void {
    this.lines.forEach(({ entrance }, i) => {
      if (!entrance) {
        return;
      }

      const state = i === this.current ? entranceAt(this.turns[i]!, ms) : null;
      const beats = String(state?.beats ?? 0);
      const seconds = state?.seconds ? String(state.seconds) : '';
      if (entrance.element.dataset.beats !== beats) {
        entrance.element.dataset.beats = beats;
      }

      if (entrance.seconds.textContent !== seconds) {
        entrance.seconds.textContent = seconds;
      }
    });
  }
}

/** Pontos inteiros da tela: entre dois, o texto tremeria. */
function snap(value: number): number {
  const ratio = devicePixelRatio || 1;
  return Math.round(value * ratio) / ratio;
}

function element(tag: string, className = ''): HTMLElement {
  const created = document.createElement(tag);
  created.className = className;
  return created;
}

function measure(probe: HTMLElement, line: LyricLine): Piece[] {
  const text = probe.firstChild!;
  const left = probe.getBoundingClientRect().left;
  const range = document.createRange();
  let at = 0;
  let to = 0;
  return line.syllables.map(([start, end, value], i) => {
    const before = value.length - value.trimStart().length;
    const visible = value.trim().length;
    let from = to;
    if (visible > 0) {
      range.setStart(text, at + before);
      range.setEnd(text, at + before + visible);
      const box = range.getBoundingClientRect();
      from = box.left - left;
      to = box.right - left;
    }

    at += value.length;
    return { start, end, from, to, canBreak: i > 0 && visible > 0 && canBreakBetween(line.syllables[i - 1]![2], value) };
  });
}
