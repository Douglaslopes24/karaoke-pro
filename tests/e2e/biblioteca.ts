import { mkdir, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import type { Remote } from './karaoke.ts';

// Uma biblioteca do tamanho que alguém junta em vinte anos: milhares de músicas com letra e melodia, em
// pastas por gênero e artista. Só os nomes, as letras e as notas são inventados; os arquivos são de verdade.

const GENRES = ['Sertanejo', 'MPB', 'Samba', 'Rock', 'Forró', 'Pagode', 'Axé', 'Gospel', 'Internacional', 'Infantil', 'Bossa Nova', 'Brega'];
const SYLLABLES = ['ma', 'ri', 'na', 'co', 'ra', 'ção', 'sau', 'da', 'de', 'lu', 'a', 'ven', 'to', 'ca', 'mi', 'nho', 'flor', 'es', 'tre', 'la', 'so', 'li', 'dão', 'be', 'lo', 'pe', 'dra', 'ro', 'sa', 'vi', 'o', 'lão', 'noi', 'te', 'ja', 'ne', 'mar', 'rio', 'ver', 'mei'];

/** Escreve as músicas na pasta. A mesma quantidade dá sempre as mesmas músicas. */
export async function fillLibrary(folder: string, songs: number): Promise<void> {
  let seed = 7;
  const next = (limit: number) => {
    seed = (seed * 48271) % 2147483647;
    return seed % limit;
  };
  const share = () => next(1_000_000) / 1_000_000;
  const word = () => Array.from({ length: 1 + next(3) }, () => SYLLABLES[next(SYLLABLES.length)]).join('');
  const words = Array.from({ length: 3000 }, word);
  // Poucas palavras aparecem muito, como em qualquer letra.
  const some = (count: number) => Array.from({ length: count }, () => words[Math.floor(share() ** 3 * words.length)]!);
  const title = (count: number) => some(count).map((w) => w[0]!.toUpperCase() + w.slice(1)).join(' ');
  const artists = Array.from({ length: Math.max(1, Math.round(songs / 12)) }, () => ({ name: title(2), genre: GENRES[next(GENRES.length)]! }));

  for (let i = 0; i < songs; i += 200) {
    await Promise.all(
      Array.from({ length: Math.min(200, songs - i) }, async () => {
        const { name, genre } = artists[Math.floor(share() ** 2 * artists.length)]!;
        const song = `${title(2 + next(3))} ${next(1000)}`;
        const lyrics = some(120);
        await writeSong(join(folder, genre, name), name, song, lyrics, 48 + next(12));
      }),
    );
  }
}

export async function writeSong(folder: string, artist: string, title: string, lyrics = ['la'], lowest = 60): Promise<void> {
  await mkdir(folder, { recursive: true });
  await writeFile(join(folder, `${artist} - ${title}.kar`), karaoke(lyrics, lowest));
}

interface Import {
  folders: { path: string; order: string }[];
  demoSongs: boolean;
  scan: { running: boolean; finishedAt: string | null };
}

const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

/** A leitura das pastas, como o painel a acompanha. */
export class Reading {
  private state: Import | null = null;
  private readonly socket: WebSocket;

  constructor(private readonly owner: Remote) {
    this.socket = owner.listen(['import'], (_, data) => (this.state = data));
  }

  /** Espera a leitura que o karaokê faz ao abrir. */
  first(): Promise<void> {
    return this.after(null);
  }

  /** Acrescenta uma pasta e espera ela ser lida, fazendo outra coisa enquanto isso. */
  async add(path: string, meanwhile?: () => Promise<unknown>): Promise<void> {
    await this.first();
    const { folders, demoSongs, scan } = this.state!;
    await this.owner.call('PUT', '/api/library/folders', { folders: [...folders.map((folder) => ({ path: folder.path, order: folder.order })), { path, order: 'auto' }], demoSongs });
    await this.after(scan.finishedAt, meanwhile);
  }

  close(): void {
    this.socket.close();
  }

  private async after(finishedAt: string | null, meanwhile: () => Promise<unknown> = () => pause(20)): Promise<void> {
    while (!this.state || this.state.scan.running || this.state.scan.finishedAt === finishedAt) {
      await meanwhile();
    }
  }
}

/** Um arquivo .kar de um minuto: uma sílaba por meia batida, com uma nota para cada uma. */
function karaoke(words: string[], lowest: number): Uint8Array {
  const text: number[] = [];
  const notes: number[] = [];
  const meta = (track: number[], delta: number, type: number, data: number[]) => track.push(...variable(delta), 0xff, type, ...variable(data.length), ...data);
  meta(text, 0, 0x03, bytes('Words'));
  meta(notes, 0, 0x03, bytes('Melody'));
  words.forEach((word, i) => {
    meta(text, i === 0 ? 0 : 240, 0x01, bytes(`${i % 6 === 0 ? (i % 24 === 0 ? '\\' : '/') : ' '}${word}`));
    const key = lowest + ((i * 5) % 12);
    notes.push(...variable(i === 0 ? 0 : 40), 0x90, key, 90, ...variable(200), 0x80, key, 0);
  });
  const chunk = (name: string, data: number[]) => [...bytes(name), ...int(data.length, 4), ...data];
  const end = [0, 0xff, 0x2f, 0];
  return Uint8Array.from([...chunk('MThd', [...int(1, 2), ...int(2, 2), ...int(480, 2)]), ...chunk('MTrk', [...text, ...end]), ...chunk('MTrk', [...notes, ...end])]);
}

const bytes = (text: string) => [...new TextEncoder().encode(text)];
const int = (value: number, size: number) => Array.from({ length: size }, (_, i) => (value >> (8 * (size - 1 - i))) & 255);

function variable(value: number): number[] {
  return value < 128 ? [value] : [(value >> 7) | 128, value & 127];
}
