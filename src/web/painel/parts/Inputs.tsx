import { useState } from 'preact/hooks';
import { AudioLines, Bluetooth, Cable, Mic, Plus, Usb } from 'lucide-preact';
import { api } from '@/api';
import { CONNECTIONS } from '@/microphones';
import type { AudioConnection, AudioDevice } from '@/protocol';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { Module } from '../layout';

const ICONS: Partial<Record<AudioConnection, typeof Mic>> = { usb: Usb, jack: Cable, bluetooth: Bluetooth, asio: AudioLines };

/** Só depois de aberto um driver ASIO diz quantos canais tem. */
const UNKNOWN_CHANNELS = 2;

export const channelsOf = (device: AudioDevice) => device.channels || UNKNOWN_CHANNELS;

export function kilohertz(rate: number): string {
  return `${(rate / 1000).toLocaleString('pt-BR')} kHz`;
}

/** Tudo por onde uma voz pode entrar neste computador. O que for ligado aparece na hora. */
export function Inputs() {
  const inputs = realtime.topic('audio-devices').value?.inputs ?? [];
  const microphones = realtime.topic('microphones').value?.microphones ?? [];
  return (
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
