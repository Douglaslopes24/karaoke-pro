/** CD+G: a imagem dos discos de karaokê, desenhada por 300 comandos de 24 bytes a cada segundo. */
const PACKET = 24;
const PACKETS_PER_MS = 0.3;
const MEMORY_WIDTH = 300;
const MEMORY_HEIGHT = 216;
const TILE_WIDTH = 6;
const TILE_HEIGHT = 12;

/** Parte da memória que aparece; em volta dela fica a moldura, de uma cor só. */
export const WIDTH = 288;
export const HEIGHT = 192;

export class CdgPlayer {
  /** Cor (0 a 15) de cada ponto da memória. */
  readonly memory = new Uint8Array(MEMORY_WIDTH * MEMORY_HEIGHT);

  /** As 16 cores, prontas para um ImageData (0xAABBGGRR). */
  readonly colors = new Uint32Array(16).fill(0xff000000);

  border = 0;
  private shiftX = 0;
  private shiftY = 0;
  private position = 0;

  constructor(private readonly data: Uint8Array) {}

  get durationMs(): number {
    return Math.floor(this.data.length / PACKET) / PACKETS_PER_MS;
  }

  /** Desenha até este ponto da música. Devolve se a imagem mudou. */
  seek(ms: number): boolean {
    const target = Math.min(Math.floor(this.data.length / PACKET), Math.max(0, Math.floor(ms * PACKETS_PER_MS)));
    let changed = false;
    if (target < this.position) {
      // Cada comando depende dos anteriores: para voltar, refaz do início. Leva milissegundos.
      this.memory.fill(0);
      this.colors.fill(0xff000000);
      this.border = this.shiftX = this.shiftY = this.position = 0;
      changed = true;
    }

    for (; this.position < target; this.position++) {
      changed = this.run(this.position * PACKET) || changed;
    }

    return changed;
  }

  /** Cor da moldura em CSS. */
  get borderColor(): string {
    const color = this.colors[this.border]!;
    return `rgb(${color & 0xff} ${(color >> 8) & 0xff} ${(color >> 16) & 0xff})`;
  }

  /**
   * A imagem visível com o dobro do tamanho, para um buffer de WIDTH·2 × HEIGHT·2. Os cantos em
   * escada das letras saem arredondados (Scale2x), sem borrar.
   */
  drawDoubled(out: Uint32Array): void {
    const { memory, colors } = this;
    const left = TILE_WIDTH + this.shiftX;
    const top = TILE_HEIGHT + this.shiftY;
    for (let y = 0; y < HEIGHT; y++) {
      const row = Math.min(MEMORY_HEIGHT - 1, y + top) * MEMORY_WIDTH;
      const above = Math.max(0, y + top - 1) * MEMORY_WIDTH;
      const below = Math.min(MEMORY_HEIGHT - 1, y + top + 1) * MEMORY_WIDTH;
      let to = y * 2 * WIDTH * 2;
      for (let x = 0; x < WIDTH; x++, to += 2) {
        const column = Math.min(MEMORY_WIDTH - 1, x + left);
        const e = memory[row + column]!;
        const b = memory[above + column]!;
        const h = memory[below + column]!;
        const d = memory[row + Math.max(0, column - 1)]!;
        const f = memory[row + Math.min(MEMORY_WIDTH - 1, column + 1)]!;
        const soften = b !== h && d !== f;
        out[to] = colors[soften && d === b ? d : e]!;
        out[to + 1] = colors[soften && b === f ? f : e]!;
        out[to + WIDTH * 2] = colors[soften && d === h ? d : e]!;
        out[to + WIDTH * 2 + 1] = colors[soften && h === f ? f : e]!;
      }
    }
  }

  private run(at: number): boolean {
    const { data } = this;
    if ((data[at]! & 0x3f) !== 9) {
      return false;
    }

    const byte = (i: number) => data[at + 4 + i]! & 0x3f;
    switch (data[at + 1]! & 0x3f) {
      case 1:
        this.memory.fill(byte(0) & 0x0f);
        return true;

      case 2:
        this.border = byte(0) & 0x0f;
        return true;

      case 6:
        return this.tile(byte, false);

      case 38:
        return this.tile(byte, true);

      case 20:
        this.scroll(byte(1), byte(2), byte(0) & 0x0f);
        return true;

      case 24:
        this.scroll(byte(1), byte(2), null);
        return true;

      case 30:
        return this.load(byte, 0);

      case 31:
        return this.load(byte, 8);

      default:
        return false;
    }
  }

  private tile(byte: (i: number) => number, isXor: boolean): boolean {
    const off = byte(0) & 0x0f;
    const on = byte(1) & 0x0f;
    const top = (byte(2) & 0x1f) * TILE_HEIGHT;
    const left = byte(3) * TILE_WIDTH;
    if (top + TILE_HEIGHT > MEMORY_HEIGHT || left + TILE_WIDTH > MEMORY_WIDTH) {
      return false;
    }

    for (let y = 0; y < TILE_HEIGHT; y++) {
      const bits = byte(4 + y);
      const row = (top + y) * MEMORY_WIDTH + left;
      for (let x = 0; x < TILE_WIDTH; x++) {
        const color = bits & (0x20 >> x) ? on : off;
        this.memory[row + x] = isXor ? this.memory[row + x]! ^ color : color;
      }
    }

    return true;
  }

  private load(byte: (i: number) => number, first: number): boolean {
    for (let i = 0; i < 8; i++) {
      const high = byte(i * 2);
      const low = byte(i * 2 + 1);
      const red = high >> 2;
      const green = ((high & 3) << 2) | (low >> 4);
      const blue = low & 0x0f;
      this.colors[first + i] = (0xff000000 | (blue * 17 << 16) | (green * 17 << 8) | (red * 17)) >>> 0;
    }

    return true;
  }

  /** @param fill Cor do espaço que se abre; nulo, o que sai de um lado entra pelo outro. */
  private scroll(horizontal: number, vertical: number, fill: number | null): void {
    this.shiftX = Math.min(TILE_WIDTH - 1, horizontal & 7);
    this.shiftY = Math.min(TILE_HEIGHT - 1, vertical & 0x0f);
    const direction = (command: number) => (command === 1 ? 1 : command === 2 ? -1 : 0);
    const moveX = direction((horizontal >> 4) & 3) * TILE_WIDTH;
    const moveY = direction((vertical >> 4) & 3) * TILE_HEIGHT;
    if (moveX === 0 && moveY === 0) {
      return;
    }

    const old = this.memory.slice();
    for (let y = 0; y < MEMORY_HEIGHT; y++) {
      for (let x = 0; x < MEMORY_WIDTH; x++) {
        const fromX = x - moveX;
        const fromY = y - moveY;
        const isInside = fromX >= 0 && fromX < MEMORY_WIDTH && fromY >= 0 && fromY < MEMORY_HEIGHT;
        this.memory[y * MEMORY_WIDTH + x] = !isInside && fill !== null
          ? fill
          : old[((fromY + MEMORY_HEIGHT) % MEMORY_HEIGHT) * MEMORY_WIDTH + ((fromX + MEMORY_WIDTH) % MEMORY_WIDTH)]!;
      }
    }
  }
}
