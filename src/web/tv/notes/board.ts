import type { VoicePoints } from '@/protocol';
import { turnAt } from '../lyrics/schedule';
import { type LaneNote, type LanePage, type LaneSheet, pageAt } from './pages';

/** Tinta de cada voz: as mesmas da letra, em tv.css. */
export type LaneInk = 'any' | 'first' | 'second';
const INKS: Record<LaneInk, readonly string[]> = {
  any: ['#ffd23a', '#ff9a1f', '#ff6a5a'],
  first: ['#ffd52e', '#ffb01f'],
  second: ['#35c6f8', '#7be3ee'],
};
const PAPER = '246 239 226';
const TURN_TINTS: Record<LaneInk, string> = { any: PAPER, first: '255 213 46', second: '60 200 244' };

/** Medidas em "rem" da televisão: 10 pontos numa tela de 1920. */
const NOTE = 2.2;
/** Quando duas vozes cantam a mesma nota, cada uma pinta metade da altura. */
const SHARED_NOTE = 3;
const VOICE_LINE = 0.55;
const RULES = 2;

/** Pontos mais afastados que isto não são o mesmo som. */
const JOINED = 60;
/** Sem voz por este tempo, a bolinha some. */
const QUIET = 420;
/** Um ponto muito longe de onde a música está ficou de antes de um salto. */
const STRAY = 2500;

interface PageView {
  element: HTMLElement;
  canvas: HTMLCanvasElement;
  cursor: HTMLElement;
  tips: HTMLElement[];
  /** Tudo o que já foi ouvido nesta página, para redesenhar se a tela mudar de tamanho. */
  heard: number[][];
}

/**
 * As notas da melodia e a voz por cima delas. Cada página é desenhada uma vez; a voz é acrescentada
 * aos poucos, e a cada quadro só o cursor se move.
 */
export class NotesBoard {
  private readonly track = element('div', 'lane-track');
  private readonly views = new Map<number, PageView>();
  private readonly drawnUntil: number[];
  private current = -1;
  private lastMs = Number.NaN;
  private width = 0;
  private height = 0;
  private rem = 10;
  /** Altura de uma nota, em pontos da tela. */
  private thickness = 0;
  /** A área segura da televisão, a mesma do resto da tela. */
  private margin = 0;

  /** @param voices Número e tinta de cada voz desta faixa. */
  constructor(
    private readonly host: HTMLElement,
    private readonly sheet: LaneSheet,
    private readonly voices: readonly { voice: number; ink: LaneInk }[],
  ) {
    this.drawnUntil = voices.map(() => -Infinity);
    host.replaceChildren(this.track);
    this.layout();
  }

  layout(): void {
    const { host } = this;
    if (host.clientWidth === this.width && host.clientHeight === this.height) {
      return;
    }

    this.width = host.clientWidth;
    this.height = host.clientHeight;
    this.rem = parseFloat(getComputedStyle(document.documentElement).fontSize);
    this.margin = parseFloat(getComputedStyle(host).paddingLeft);
    this.thickness = (this.sheet.isShared ? SHARED_NOTE : NOTE) * this.rem;
    this.views.forEach((view, page) => this.paint(view, page));
    this.track.classList.add('still');
    this.place();
  }

  draw(ms: number): void {
    const { turns } = this.sheet;
    if (ms === this.lastMs || turns.length === 0) {
      return;
    }

    const jumped = !(ms - this.lastMs >= 0 && ms - this.lastMs < 1000);
    this.lastMs = ms;
    if (jumped) {
      // A música voltou ou saltou: o que foi cantado antes não vale mais aqui.
      this.drawnUntil.fill(-Infinity);
      this.views.forEach((view) => view.element.remove());
      this.views.clear();
    }

    const page = turnAt(turns, ms);
    if (page !== this.current || jumped) {
      this.turnTo(page, jumped);
    }

    const view = this.views.get(page)!;
    const { from, to } = turns[page]!.line;
    const isInside = ms >= from && ms <= to;
    view.cursor.style.opacity = isInside ? '1' : '0';
    if (isInside) {
      view.cursor.style.transform = `translate3d(${this.x(turns[page]!.line, ms)}px, 0, 0)`;
    }

    view.tips.forEach((tip, i) => {
      if (tip.dataset.on && ms - this.drawnUntil[i]! > QUIET) {
        delete tip.dataset.on;
      }
    });
  }

  /** Recebe o que cada voz acabou de cantar; os pontos podem vir repetidos. */
  hear(points: readonly VoicePoints[]): void {
    this.voices.forEach(({ voice }, slot) => {
      const heard = points[voice];
      if (!heard) {
        return;
      }

      for (let i = 0; i + 2 < heard.length; i += 3) {
        const ms = heard[i]!;
        if (ms <= this.drawnUntil[slot]! || Math.abs(ms - this.lastMs) > STRAY) {
          continue;
        }

        const page = pageAt(this.sheet.turns, ms);
        const view = this.views.get(page);
        this.drawnUntil[slot] = ms;
        if (view) {
          view.heard[slot]!.push(ms, heard[i + 1]!, heard[i + 2]!);
          this.paintVoice(view, page, slot, view.heard[slot]!.length - 3);
        }
      }
    });
  }

  dispose(): void {
    this.host.replaceChildren();
  }

  private turnTo(page: number, isStill: boolean): void {
    this.current = page;
    // A anterior ainda está saindo e a próxima já entra pronta.
    for (const [index, view] of this.views) {
      if (Math.abs(index - page) > 1) {
        view.element.remove();
        this.views.delete(index);
      } else if (index !== page) {
        view.cursor.style.opacity = '0';
        view.tips.forEach((tip) => delete tip.dataset.on);
      }
    }

    for (const index of [page, page + 1]) {
      if (index < this.sheet.turns.length && !this.views.has(index)) {
        this.open(index);
      }
    }

    this.track.classList.toggle('still', isStill);
    this.place();
  }

  private place(): void {
    if (this.current >= 0) {
      this.track.style.transform = `translate3d(${-this.current * this.width}px, 0, 0)`;
    }
  }

  private open(page: number): void {
    const root = element('div', 'lane-page');
    root.style.left = `${page * 100}%`;
    const canvas = document.createElement('canvas');
    const cursor = element('i', 'lane-cursor');
    const tips = this.voices.map(({ ink }) => element('i', `lane-tip ink-${ink}`));
    root.append(canvas, cursor, ...tips);
    const view: PageView = { element: root, canvas, cursor, tips, heard: this.voices.map(() => []) };
    this.views.set(page, view);
    this.track.append(root);
    this.paint(view, page);
  }

  private x(page: LanePage, ms: number): number {
    return this.margin + ((ms - page.from) / (page.to - page.from)) * (this.width - this.margin * 2);
  }

  private y(page: LanePage, midi: number): number {
    const edge = this.thickness / 2;
    const y = this.height / 2 - ((midi - page.center) * (this.height - edge * 2)) / this.sheet.span;
    // Quem está fora da faixa aparece encostado na borda.
    return Math.min(this.height - edge, Math.max(edge, y));
  }

  private paint(view: PageView, index: number): void {
    const page = this.sheet.turns[index]!.line;
    const ratio = devicePixelRatio || 1;
    view.canvas.width = Math.round(this.width * ratio);
    view.canvas.height = Math.round(this.height * ratio);
    const context = view.canvas.getContext('2d')!;
    context.scale(ratio, ratio);
    context.fillStyle = `rgb(${PAPER} / 0.07)`;
    for (let midi = Math.ceil(page.center - this.sheet.span / 2); midi <= page.center + this.sheet.span / 2; midi++) {
      if (midi % RULES === 0) {
        context.fillRect(0, Math.round(this.y(page, midi)), this.width, 1);
      }
    }

    for (const note of page.notes) {
      this.paintNote(context, page, note);
    }

    this.voices.forEach((_, slot) => {
      for (let i = 0; i < view.heard[slot]!.length; i += 3) {
        this.paintVoice(view, index, slot, i);
      }
    });
  }

  private paintNote(context: CanvasRenderingContext2D, page: LanePage, note: LaneNote): void {
    const { left, top, width, height } = this.box(page, note);
    const owner = this.voices.length > 1 && note.voices.length === 1 ? this.voices.find((v) => v.voice === note.voices[0])!.ink : 'any';
    const strength = note.alternative ? 0.15 : note.kind === 'golden' ? 0.5 : 0.3;
    context.save();
    pill(context, left, top, width, height);
    if (note.kind === 'freestyle') {
      context.strokeStyle = `rgb(${TURN_TINTS[owner]} / 0.3)`;
      context.lineWidth = 0.2 * this.rem;
      context.stroke();
    } else {
      context.fillStyle = `rgb(${TURN_TINTS[owner]} / ${strength})`;
      context.fill();
      context.clip();
      if (note.kind === 'rap') {
        hatch(context, left, top, width, height, this.rem);
      } else if (note.kind === 'golden') {
        star(context, left + Math.min(width / 2, height * 0.62), top + height / 2, height * 0.36);
      }
    }

    context.restore();
  }

  /** Acrescenta um ponto da voz: dentro da nota, ela se enche de tinta; fora, fica só um traço na altura cantada. */
  private paintVoice(view: PageView, index: number, slot: number, at: number): void {
    const page = this.sheet.turns[index]!.line;
    const context = view.canvas.getContext('2d')!;
    const { voice, ink } = this.voices[slot]!;
    const heard = view.heard[slot]!;
    const [ms, midi, isHit] = [heard[at]!, heard[at + 1]!, heard[at + 2] === 1];
    const hasPrevious = at > 0 && ms - heard[at - 3]! <= JOINED;
    const before = hasPrevious ? heard[at - 3]! : ms - 11;
    const [x, y] = [this.x(page, ms), this.y(page, midi)];
    const fill = context.createLinearGradient(this.margin, 0, this.width - this.margin, 0);
    INKS[ink].forEach((color, i) => fill.addColorStop(i / (INKS[ink].length - 1), color));

    const note = isHit ? page.notes.find((n) => n.voices.includes(voice) && ms >= n.start - 1 && ms <= n.end + 1 && Math.abs(n.midi - midi) < 1.5) : undefined;
    if (note) {
      const box = this.box(page, note);
      // Duas vozes na mesma nota dividem a altura dela.
      const share = note.voices.length > 1 && this.voices.length > 1 ? this.voices.length : 1;
      const row = share > 1 ? slot : 0;
      const left = Math.max(this.x(page, before), box.left);
      context.save();
      pill(context, box.left, box.top, box.width, box.height);
      context.clip();
      context.fillStyle = fill;
      context.fillRect(left - 0.5, box.top + (box.height / share) * row, x - left + 1, box.height / share);
      context.restore();
    } else {
      context.strokeStyle = fill;
      context.lineWidth = VOICE_LINE * this.rem;
      context.lineCap = 'round';
      context.lineJoin = 'round';
      context.beginPath();
      context.moveTo(this.x(page, before), hasPrevious ? this.y(page, heard[at - 2]!) : y);
      context.lineTo(x, y);
      context.stroke();
    }

    if (index === this.current) {
      const tip = view.tips[slot]!;
      tip.style.transform = `translate3d(${x}px, ${y}px, 0)`;
      tip.dataset.on = '1';
    }
  }

  private box(page: LanePage, note: LaneNote): { left: number; top: number; width: number; height: number } {
    const height = this.thickness;
    const left = this.x(page, note.start);
    // Uma fresta entre notas coladas: duas sílabas na mesma altura não viram uma nota longa.
    const width = Math.max(height * 0.5, this.x(page, note.end) - left - 0.25 * this.rem);
    return { left, top: this.y(page, note.midi) - height / 2, width, height };
  }
}

function pill(context: CanvasRenderingContext2D, left: number, top: number, width: number, height: number): void {
  const radius = Math.min(width, height) / 2;
  context.beginPath();
  context.moveTo(left + radius, top);
  context.arcTo(left + width, top, left + width, top + height, radius);
  context.arcTo(left + width, top + height, left, top + height, radius);
  context.arcTo(left, top + height, left, top, radius);
  context.arcTo(left, top, left + width, top, radius);
  context.closePath();
}

/** Listras do trecho falado, em que a altura não conta. */
function hatch(context: CanvasRenderingContext2D, left: number, top: number, width: number, height: number, rem: number): void {
  context.strokeStyle = `rgb(${PAPER} / 0.4)`;
  context.lineWidth = 0.25 * rem;
  context.beginPath();
  for (let x = left - height; x < left + width; x += 0.9 * rem) {
    context.moveTo(x, top + height);
    context.lineTo(x + height, top);
  }

  context.stroke();
}

function star(context: CanvasRenderingContext2D, x: number, y: number, radius: number): void {
  context.fillStyle = '#141013';
  context.beginPath();
  for (let i = 0; i < 10; i++) {
    const reach = i % 2 === 0 ? radius : radius * 0.42;
    const angle = (i * Math.PI) / 5 - Math.PI / 2;
    context.lineTo(x + Math.cos(angle) * reach, y + Math.sin(angle) * reach);
  }

  context.closePath();
  context.fill();
}

function element(tag: string, className: string): HTMLElement {
  const created = document.createElement(tag);
  created.className = className;
  return created;
}
