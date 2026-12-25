import { execFile } from 'node:child_process';
import { existsSync } from 'node:fs';
import { mkdir, rename, rm, writeFile } from 'node:fs/promises';
import { join } from 'node:path';
import { promisify } from 'node:util';

const run = promisify(execFile);
export const SAMPLES = join(import.meta.dirname, '.amostras');

export const FRAMES_PER_SECOND = 25;
/** O número do quadro vai escrito no rodapé do vídeo, um quadradinho por bit. */
export const BITS = 10;
export const BIT_SIZE = 12;

/** Gonçalves Dias, "Canção do exílio", 1843. */
const VERSES = ['Minha terra tem palmeiras,', 'Onde canta o sabiá;', 'As aves, que aqui gorjeiam,', 'Não gorjeiam como lá.', 'Nosso céu tem mais estrelas,', 'Nossas várzeas têm mais flores,'];

/** Cria uma vez as músicas dos testes: um clipe com letra ao lado, um disco de karaokê (CD+G) e uma melodia curta. */
export default async function makeSamples(): Promise<void> {
  if (existsSync(SAMPLES)) {
    return;
  }

  const folder = `${SAMPLES}-novo`;
  await rm(folder, { recursive: true, force: true });
  await mkdir(folder);
  const bit = `bitand(N,pow(2,floor(X/${BIT_SIZE})))`;
  const picture = `nullsrc=s=320x180:r=${FRAMES_PER_SECOND}:d=30,geq=lum='if(gte(Y,${180 - BIT_SIZE})*lt(X,${BITS * BIT_SIZE}),if(${bit},235,16),70+50*sin(X/40+N/9))':cb='128+60*sin(Y/40+N/15)':cr='128+60*cos(X/50-N/11)'`;
  await Promise.all([
    ffmpeg('-f', 'lavfi', '-i', picture, ...tone(330), '-c:v', 'libvpx', '-b:v', '900k', '-deadline', 'realtime', '-cpu-used', '8', '-c:a', 'libopus', join(folder, 'Gonçalves Dias - Canção do Exílio.webm')),
    writeFile(join(folder, 'Gonçalves Dias - Canção do Exílio.lrc'), lyrics()),
    ffmpeg(...tone(262), '-c:a', 'libmp3lame', join(folder, 'Banda Teste - Disco.mp3')),
    writeFile(join(folder, 'Banda Teste - Disco.cdg'), disc()),
    ffmpeg(...tone(131, 17), '-c:a', 'libmp3lame', join(folder, 'Banda Teste - Escala.mp3')),
    writeFile(join(folder, 'Banda Teste - Escala.txt'), scale()),
  ]);
  await rename(folder, SAMPLES);
}

const tone = (pitch: number, seconds = 30) => ['-f', 'lavfi', '-i', `sine=f=${pitch}:d=${seconds}`];

async function ffmpeg(...args: string[]): Promise<void> {
  await run('ffmpeg', ['-v', 'error', '-y', ...args]);
}

/** Uma melodia UltraStar de um quarto de minuto: dá para cantar inteira num teste. */
function scale(): string {
  const rows = ['#TITLE:Escala', '#ARTIST:Banda Teste', '#MP3:Banda Teste - Escala.mp3', '#BPM:150', '#GAP:1500'];
  let beat = 0;
  for (const [i, line] of ['024575', '424579', '754575', '420240'].entries()) {
    const words = VERSES[i]!.split(' ');
    for (const [j, height] of [...line].entries()) {
      // Cem milissegundos por batida; a última palavra passeia pelas notas que sobram.
      rows.push(`: ${beat} 4 ${height} ${j < words.length ? (j > 0 ? ' ' : '') + words[j] : '~'}`);
      beat += 5;
    }

    rows.push(`- ${beat}`);
    beat += 5;
  }

  return [...rows.slice(0, -1), 'E'].join('\n');
}

/** LRC com o tempo de cada palavra. */
function lyrics(): string {
  let at = 3;
  const stamp = () => `${String(Math.floor(at / 60)).padStart(2, '0')}:${(at % 60).toFixed(2).padStart(5, '0')}`;
  return VERSES.map((verse) => {
    const start = stamp();
    const words = verse.split(' ').map((word) => {
      const timed = `<${stamp()}>${word}`;
      at += 0.25 + word.length * 0.05;
      return timed;
    });
    const line = `[${start}]${words.join(' ')} <${stamp()}>`;
    at += 0.7;
    return line;
  }).join('\n');
}

/** Quando o disco pinta o quadro do meio, em segundos. */
export const DISC_PAINTS_AT = 5;

/** Fundo azul desde o começo; aos cinco segundos, um retângulo amarelo no meio da tela. */
function disc(): Uint8Array {
  const data = new Uint8Array(30 * 300 * 24);
  let packet = 0;
  const write = (command: number, values: number[]) => data.set([9, command, 0, 0, ...values], packet++ * 24);
  const color = (r: number, g: number, b: number) => [(r << 2) | (g >> 2), ((g & 3) << 4) | b];
  write(30, [...color(0, 0, 10), ...color(15, 13, 0), ...Array(12).fill(0)]);
  write(1, [0]);
  write(2, [0]);
  packet = DISC_PAINTS_AT * 300;
  for (let row = 6; row < 12; row++) {
    for (let column = 15; column < 35; column++) {
      write(6, [0, 1, row, column, ...Array(12).fill(0x3f)]);
    }
  }

  return data;
}
