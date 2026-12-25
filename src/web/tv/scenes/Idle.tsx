import { useEffect, useState } from 'preact/hooks';
import { api } from '@/api';
import { names } from '@/format';
import type { PairingState, QueueItem, Song, StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { Poster, PosterText, QrImage, type PosterBox } from '@/ui/visuals';
import { Strip } from '../Strip';
import { Boards } from './Boards';

type WallSong = Pick<Song, 'id' | 'title' | 'artist' | 'cover'>;

const ROWS = 4;
/** Cartazes numa fileira: o bastante para sobrar dos dois lados da tela. */
const PER_ROW = 8;
const HEADLINE: PosterBox = { width: 560, height: 300, largest: 300, lines: 2 };

/** Ninguém no palco: o muro de cartazes da casa e o convite para entrar. */
export function Idle({ stage }: { stage: StageState }) {
  const pairing = realtime.topic('pairing').value;
  const server = realtime.topic('server').value;
  const next = realtime.topic('queue').value?.items.find((item) => item.song.available);
  return (
    <main class="idle">
      <Wall />
      <section class="bill">
        <p class="bill-venue ellipsis">{server?.name}</p>
        <svg class="bill-headline" viewBox={`0 0 ${HEADLINE.width} ${HEADLINE.height}`} role="img" aria-label="Hoje tem karaokê">
          <PosterText text="Hoje tem karaokê" box={HEADLINE} />
        </svg>
        {pairing?.showOnTv && <Invitation pairing={pairing} />}
      </section>
      <Boards />
      {stage.problem ? <Strip place="bottom">{stage.problem}</Strip> : next && <Strip place="bottom" label="A seguir">{nextText(next)}</Strip>}
    </main>
  );
}

function Invitation({ pairing }: { pairing: PairingState }) {
  if (!pairing.online) {
    return <p class="bill-offline">O computador está sem rede. Conecte o Wi-Fi para usar o tablet e o celular.</p>;
  }

  return (
    <div class="bill-invitation">
      <span class="bill-qr">
        <QrImage code={pairing.qr} label="QR Code para conectar" />
      </span>
      <div>
        <p class="bill-how">Aponte a câmera do celular, escolha a música e suba ao palco.</p>
        <dl>
          <div>
            <dt>Ou abra no navegador</dt>
            <dd class="bill-address">{pairing.localAddress}</dd>
          </div>
          {pairing.pin && (
            <div>
              <dt>PIN</dt>
              <dd class="bill-pin">
                {pairing.pin.slice(0, 3)} {pairing.pin.slice(3)}
              </dd>
            </div>
          )}
        </dl>
      </div>
    </div>
  );
}

function Wall() {
  const version = realtime.topic('library').value?.version;
  const [songs, setSongs] = useState<WallSong[]>([]);
  useEffect(() => {
    if (version !== undefined) {
      void api
        .get<WallSong[]>('/api/screen/wall?as=tv')
        .then(setSongs)
        .catch(() => undefined);
    }
  }, [version]);

  return (
    <div class="wall" aria-hidden="true">
      {songs.length > 0 &&
        Array.from({ length: ROWS }, (_, row) => {
          const line = Array.from({ length: PER_ROW }, (__, i) => songs[(row * Math.ceil(songs.length / ROWS) + i) % songs.length]!);
          return (
            <div key={row} class="wall-row">
              {/* Repetida, a fileira recomeça sem ninguém ver a emenda. */}
              {[...line, ...line].map((song, i) => (
                <Poster key={i} title={song.title} artist={song.artist} cover={song.cover} />
              ))}
            </div>
          );
        })}
    </div>
  );
}

export function nextText(item: QueueItem): string {
  const people = names(item.singers.map((s) => s.participant.name));
  return people ? `${people}, com ${item.song.title}` : `${item.song.title}, de ${item.song.artist}`;
}
