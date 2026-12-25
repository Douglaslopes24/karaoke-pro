import { useState } from 'preact/hooks';
import { AudioLines, Bluetooth, Cable, Mic, Plus, Trash2, Usb } from 'lucide-preact';
import { api } from '@/api';
import { CONNECTIONS } from '@/microphones';
import type { AudioConnection, AudioDevice, Microphone } from '@/protocol';
import { realtime } from '@/realtime';
import { Channel } from '@/ui/channel';
import { confirm, run, Switch } from '@/ui/controls';
import { useMeters } from '@/ui/meters';
import { Module, Page } from '../layout';

const ICONS: Partial<Record<AudioConnection, typeof Mic>> = { usb: Usb, jack: Cable, bluetooth: Bluetooth, asio: AudioLines };

/** Só depois de aberto um driver ASIO diz quantos canais tem. */
const UNKNOWN_CHANNELS = 2;

const channelsOf = (device: AudioDevice) => device.channels || UNKNOWN_CHANNELS;

export function MicrophonesPage() {
  useMeters();
  const state = realtime.topic('microphones').value;
  const inputs = realtime.topic('audio-devices').value?.inputs ?? [];
  if (!state) {
    return <Page title="Microfones">{null}</Page>;
  }

  const { microphones, calibrating } = state;
  return (
    <Page title="Microfones" intro={microphones.length ? 'Cante em todos ao mesmo tempo: cada um tem o seu medidor.' : 'O karaokê ouve pelos microfones ligados neste computador.'}>
      {microphones.length > 0 && (
        <div class="columns desk-channels">
          {microphones.map((microphone) => (
            <Channel key={microphone.id} microphone={microphone} calibrating={calibrating} actions={<Remove microphone={microphone} />}>
              <Wiring microphone={microphone} inputs={inputs} />
            </Channel>
          ))}
        </div>
      )}
      <Module label={microphones.length ? 'Ligar outro' : 'Entradas encontradas neste computador'}>
        {inputs.length === 0 ? (
          <p class="hint">Nenhuma entrada de som. Ligue o microfone, o receptor sem fio ou a interface: ele aparece aqui sozinho.</p>
        ) : (
          <ul class="rows">
            {inputs.map((input) => (
              <Input key={input.id} input={input} used={microphones.filter((m) => m.deviceId === input.id).map((m) => m.channel)} />
            ))}
          </ul>
        )}
      </Module>
    </Page>
  );
}

function Input({ input, used }: { input: AudioDevice; used: number[] }) {
  const Icon = ICONS[input.connection] ?? Mic;
  const channels = Array.from({ length: channelsOf(input) }, (_, i) => i);
  const free = channels.find((c) => !used.includes(c));
  const [chosen, setChosen] = useState<number | null>(null);
  const channel = chosen !== null && !used.includes(chosen) ? chosen : free;
  const facts = [CONNECTIONS[input.connection], input.channels ? (input.channels === 1 ? '1 canal' : `${input.channels} canais`) : '', input.sampleRate ? kilohertz(input.sampleRate) : ''];
  return (
    <li class="input-row">
      <Icon size={24} />
      <div>
        <strong class="ellipsis">{input.name}</strong>
        <span class="hint">{facts.filter(Boolean).join(' · ')}</span>
      </div>
      {channels.length > 1 && free !== undefined && (
        <select class="select" aria-label={`Canal de ${input.name}`} value={channel} onChange={(event) => setChosen(Number(event.currentTarget.value))}>
          {channels.map((c) => (
            <option key={c} value={c} disabled={used.includes(c)}>
              Canal {c + 1}
              {used.includes(c) ? ' (em uso)' : ''}
            </option>
          ))}
        </select>
      )}
      {channel === undefined ? (
        <span class="tag good">em uso</span>
      ) : (
        <button type="button" class="button small" aria-label={`Usar ${input.name}`} onClick={() => void run(() => api.post('/api/microphones', { deviceId: input.id, channel }))}>
          <Plus size={16} /> Usar
        </button>
      )}
    </li>
  );
}

function Remove({ microphone }: { microphone: Microphone }) {
  const remove = async () => {
    if (await confirm(`Tirar ${microphone.name}?`, 'O ganho, o dono e o atraso medido dele são esquecidos.', 'Tirar')) {
      await run(() => api.delete(`/api/microphones/${microphone.id}`));
    }
  };
  return (
    <button type="button" class="icon-button" aria-label={`Tirar ${microphone.name}`} onClick={() => void remove()}>
      <Trash2 size={18} />
    </button>
  );
}

/** Em que entrada ele está ligado, e de que jeito o Windows a abre. */
function Wiring({ microphone, inputs }: { microphone: Microphone; inputs: AudioDevice[] }) {
  const change = (values: Partial<Microphone>) => run(() => api.patch(`/api/microphones/${microphone.id}`, values));
  const current = `${microphone.channel}|${microphone.deviceId}`;
  const places = inputs.flatMap((input) =>
    Array.from({ length: channelsOf(input) }, (_, channel) => ({
      value: `${channel}|${input.id}`,
      label: channelsOf(input) > 1 ? `${input.name}, canal ${channel + 1}` : input.name,
    })),
  );
  return (
    <>
      <label class="field">
        <span>Entrada{microphone.sampleRate && microphone.state === 'listening' ? `, em ${kilohertz(microphone.sampleRate)}` : ''}</span>
        <select
          class="select"
          value={current}
          onChange={(event) => {
            const [channel, ...id] = event.currentTarget.value.split('|');
            void change({ deviceId: id.join('|'), channel: Number(channel) });
          }}
        >
          {!places.some((p) => p.value === current) && (
            <option value={current}>
              {microphone.deviceName}
              {inputs.some((i) => i.id === microphone.deviceId) ? `, canal ${microphone.channel + 1}` : ' (desligado)'}
            </option>
          )}
          {places.map((p) => (
            <option key={p.value} value={p.value}>
              {p.label}
            </option>
          ))}
        </select>
      </label>
      <Switch label="Modo exclusivo" hint="Menos atraso, mas nenhum outro programa ouve este dispositivo." checked={microphone.exclusive} onChange={(exclusive) => void change({ exclusive })} />
    </>
  );
}

function kilohertz(rate: number): string {
  return `${(rate / 1000).toLocaleString('pt-BR')} kHz`;
}
