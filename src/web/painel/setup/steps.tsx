import type { ComponentType } from 'preact';
import { Laptop, Smartphone, Tablet } from 'lucide-preact';
import type { DeviceKind } from '@/protocol';
import { realtime } from '@/realtime';
import { ChannelDelay, ChannelStrip, VoiceInSpeakers } from '@/ui/channel';
import { useMeters } from '@/ui/meters';
import { Volumes } from '@/ui/mixer';
import { useSettings } from '@/ui/settings';
import { Module } from '../layout';
import { Folders, MissingPieces, Scan } from '../parts/Folders';
import { Inputs } from '../parts/Inputs';
import { Output, type SoundSettings } from '../parts/Output';
import { PairByCamera, PairByTyping } from '../parts/Pairing';
import { Together } from '../parts/Together';
import { TvWindow } from '../parts/TvWindow';

export interface Step {
  id: string;
  /** Como aparece no roteiro. */
  name: string;
  question: string;
  help: string;
  /** Se o que este passo prepara já funciona. É o estado de verdade, não o clique em "continuar". */
  isReady: () => boolean;
  body: ComponentType;
}

const microphones = () => realtime.topic('microphones').value?.microphones ?? [];

/** Quem comanda a festa: tudo o que entrou pela rede e não é uma tela. */
const controllers = () => realtime.topic('devices').value?.filter((d) => !d.isInternal && d.kind !== 'tv') ?? [];

export const STEPS: readonly Step[] = [
  {
    id: 'musicas',
    name: 'Músicas',
    question: 'De onde vêm as músicas?',
    help: 'Escolha as pastas com os arquivos de karaokê. A leitura continua sozinha enquanto você segue adiante.',
    isReady: () => (realtime.topic('library').value?.songs ?? 0) > 0,
    body: Songs,
  },
  {
    id: 'som',
    name: 'Som',
    question: 'Por onde a música sai?',
    help: 'Escolha a saída e toque o som de teste. Se ele sair na caixa certa, é só continuar.',
    isReady: () => {
      const sound = realtime.topic('sound').value;
      return !!sound?.device && !sound.problem;
    },
    body: Speakers,
  },
  {
    id: 'microfones',
    name: 'Microfones',
    question: 'Onde as pessoas cantam?',
    help: 'Escolha as entradas e cante em cada uma: a luz sobe, e o recado ao lado diz se o ganho está bom.',
    isReady: () => microphones().some((m) => m.state !== 'missing' && m.state !== 'failed'),
    body: Voices,
  },
  {
    id: 'atraso',
    name: 'Atraso',
    question: 'Quanto o som demora?',
    help: 'O programa toca bipes nas caixas e procura cada um no microfone. É isso que põe a nota no tempo certo. Deixe os microfones onde se canta e faça silêncio.',
    isReady: () => microphones().length > 0 && microphones().every((m) => m.delay),
    body: Delays,
  },
  {
    id: 'televisao',
    name: 'Televisão',
    question: 'Para onde o público olha?',
    help: 'Abra a tela na televisão e confira se a imagem chega junto com o som.',
    isReady: () => !!realtime.topic('shell').value?.tvOpen || !!realtime.topic('devices').value?.some((d) => d.kind === 'tv' && d.online),
    body: Television,
  },
  {
    id: 'tablet',
    name: 'Tablet',
    question: 'Quem comanda a festa?',
    help: 'Aponte a câmera do tablet ou do celular para o código. Assim que ele entrar, aparece aqui.',
    isReady: () => controllers().length > 0,
    body: Controllers,
  },
];

function Songs() {
  const state = realtime.topic('import').value;
  return state ? (
    <>
      <MissingPieces state={state} />
      <div class="columns">
        <Folders state={state} />
        <Scan state={state} />
      </div>
    </>
  ) : null;
}

function Speakers() {
  const [settings, save] = useSettings<SoundSettings>('sound');
  return settings ? (
    <div class="columns">
      <Module label="Saída">
        <Output settings={settings} save={save} />
      </Module>
      <Volumes />
    </div>
  ) : null;
}

function Voices() {
  useMeters();
  return (
    <>
      {microphones().length > 0 && (
        <div class="columns desk-channels">
          {microphones().map((microphone) => (
            <ChannelStrip key={microphone.id} microphone={microphone}>
              <VoiceInSpeakers microphone={microphone} />
            </ChannelStrip>
          ))}
        </div>
      )}
      <Inputs />
    </>
  );
}

function Delays() {
  const calibrating = realtime.topic('microphones').value?.calibrating ?? null;
  return (
    <Module label="Atraso de cada microfone">
      {microphones().length === 0 && <p class="hint">Nenhum microfone ligado. Volte um passo e escolha uma entrada, ou deixe para depois.</p>}
      {microphones().map((microphone) => (
        <section key={microphone.id} class="setup-delay" aria-label={microphone.name}>
          <h3>{microphone.name}</h3>
          <ChannelDelay microphone={microphone} calibrating={calibrating} />
        </section>
      ))}
    </Module>
  );
}

function Television() {
  return (
    <div class="columns">
      <TvWindow />
      <Together />
    </div>
  );
}

const ICONS: Record<Exclude<DeviceKind, 'tv'>, typeof Tablet> = { tablet: Tablet, phone: Smartphone, computer: Laptop };

function Controllers() {
  return (
    <div class="columns">
      <PairByCamera />
      <div class="stack">
        <PairByTyping />
        <Module label="Quem já entrou">
          {controllers().length === 0 ? (
            <p class="hint">Ninguém ainda. O aparelho precisa estar no mesmo Wi-Fi deste computador.</p>
          ) : (
            <ul class="arrived">
              {controllers().map((device) => {
                const Icon = ICONS[device.kind as Exclude<DeviceKind, 'tv'>];
                return (
                  <li key={device.id}>
                    <Icon size={24} />
                    <strong class="ellipsis">{device.name}</strong>
                    <span class={device.online ? 'led on' : 'led'} />
                  </li>
                );
              })}
            </ul>
          )}
        </Module>
      </div>
    </div>
  );
}
