import { Trash2 } from 'lucide-preact';
import { api } from '@/api';
import type { AudioDevice, Microphone } from '@/protocol';
import { realtime } from '@/realtime';
import { Channel } from '@/ui/channel';
import { confirm, run, Switch } from '@/ui/controls';
import { useMeters } from '@/ui/meters';
import { Page } from '../layout';
import { channelsOf, Inputs, kilohertz } from '../parts/Inputs';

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
      <Inputs />
    </Page>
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
