import { BellRing } from 'lucide-preact';
import { api } from '@/api';
import { CONNECTIONS } from '@/microphones';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { OutputLevel } from '@/ui/mixer';
import type { Save } from '@/ui/settings';

export interface SoundSettings {
  outputDevice: string | null;
  outputName: string | null;
  exclusive: boolean;
  bufferMs: number;
  evenVolume: boolean;
}

/** Por onde o som sai, o que está saindo e um som para conferir de longe. */
export function Output({ settings, save }: { settings: SoundSettings; save: Save<SoundSettings> }) {
  const sound = realtime.topic('sound').value;
  const outputs = realtime.topic('audio-devices').value?.outputs ?? [];
  const isMissing = settings.outputDevice !== null && !outputs.some((o) => o.id === settings.outputDevice);
  return (
    <>
      <p class="readout-line">
        <span class={sound?.device ? 'led on' : 'led bad'} />
        <strong class="ellipsis">{sound?.device ?? 'Sem som'}</strong>
      </p>
      <OutputLevel />
      <label class="field">
        <span>Tocar em</span>
        <select class="select" value={settings.outputDevice ?? ''} onChange={(event) => void save({ outputDevice: event.currentTarget.value || null })}>
          <option value="">Saída padrão do Windows</option>
          {isMissing && <option value={settings.outputDevice!}>{settings.outputName ?? 'Dispositivo removido'} (desligado)</option>}
          {outputs.map((output) => (
            <option key={output.id} value={output.id}>
              {output.name}
              {CONNECTIONS[output.connection] && !output.name.includes(CONNECTIONS[output.connection]) ? ` · ${CONNECTIONS[output.connection]}` : ''}
            </option>
          ))}
        </select>
      </label>
      <button type="button" class="button small" disabled={!sound?.device} onClick={() => void run(() => api.post('/api/sound/test'))}>
        <BellRing size={16} /> Tocar um som de teste
      </button>
    </>
  );
}
