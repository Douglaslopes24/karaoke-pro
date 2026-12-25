import { useEffect, useState } from 'preact/hooks';
import { BellRing } from 'lucide-preact';
import { api } from '@/api';
import type { AudioConnection } from '@/protocol';
import { realtime } from '@/realtime';
import { run, Segmented, Slider, Switch } from '@/ui/controls';
import { useLive } from '@/ui/live';
import { Module, Page } from '../layout';

interface SoundSettings {
  outputDevice: string | null;
  outputName: string | null;
  exclusive: boolean;
  bufferMs: number;
  outputDelayMs: number;
  evenVolume: boolean;
}

const CONNECTIONS: Record<AudioConnection, string> = { unknown: '', jack: 'P2', usb: 'USB', bluetooth: 'Bluetooth', hdmi: 'HDMI', asio: 'ASIO', virtual: 'virtual' };

const BUFFERS = [
  { value: '15', label: 'Curto' },
  { value: '30', label: 'Normal' },
  { value: '80', label: 'Longo' },
] as const;

export function SoundPage() {
  const sound = realtime.topic('sound').value;
  const outputs = realtime.topic('audio-devices').value?.outputs ?? [];
  const [settings, setSettings] = useState<SoundSettings | null>(null);
  useEffect(() => {
    void run(async () => setSettings(await api.get('/api/settings/sound')));
  }, []);

  const save = (change: Partial<SoundSettings>) => {
    if (settings) {
      const next = { ...settings, ...change };
      setSettings(next);
      return run(async () => setSettings(await api.put('/api/settings/sound', next)));
    }

    return Promise.resolve(false);
  };
  const [music, setMusic] = useLive(sound?.musicVolume ?? 0, (value) => run(() => api.put('/api/sound/volume', { music: value })));
  const [guide, setGuide] = useLive(sound?.guideVolume ?? 0, (value) => run(() => api.put('/api/sound/volume', { guide: value })));
  const [delay, setDelay] = useLive(settings?.outputDelayMs ?? 0, (outputDelayMs) => save({ outputDelayMs }));
  if (!settings || !sound) {
    return <Page title="Som">{null}</Page>;
  }

  const isMissing = settings.outputDevice !== null && !outputs.some((o) => o.id === settings.outputDevice);
  return (
    <Page title="Som" intro="Por onde a música sai e com que volume.">
      {sound.problem && <p class="notice page-notice">{sound.problem}</p>}
      <div class="columns">
        <Module label="Saída">
          <p class="readout-line">
            <span class={sound.device ? 'led on' : 'led bad'} />
            <strong class="ellipsis">{sound.device ?? 'Sem som'}</strong>
          </p>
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
          <button type="button" class="button small" disabled={!sound.device} onClick={() => void run(() => api.post('/api/sound/test'))}>
            <BellRing size={16} /> Tocar um som de teste
          </button>
        </Module>

        <Module label="Volumes">
          <label class="field">
            <span>Música: {music}%</span>
            <Slider label="Volume da música" value={music} text={`${music}%`} onInput={setMusic} />
          </label>
          <label class="field">
            <span>Melodia guia dos arquivos MIDI: {guide}%</span>
            <Slider label="Melodia guia" value={guide} text={`${guide}%`} onInput={setGuide} />
          </label>
          <Switch label="Igualar o volume das músicas" hint="Gravações baixas sobem e altas descem, para ninguém correr até o botão." checked={settings.evenVolume} onChange={(evenVolume) => void save({ evenVolume })} />
        </Module>

        <Module label="Atraso da televisão ou da caixa">
          <label class="field">
            <span>{delay === 0 ? 'Sem atraso' : `${delay} ms`}</span>
            <Slider label="Atraso da saída" max={500} step={5} value={delay} text={`${delay} milissegundos`} onInput={setDelay} />
          </label>
          <p class="hint">Televisões, receivers e caixas Bluetooth atrasam o som. Se a letra anda na frente da música, aumente até os dois se encontrarem.</p>
        </Module>

        <Module label="Resposta">
          <div class="field">
            <span>Folga do som</span>
            <Segmented label="Folga do som" value={settings.bufferMs <= 20 ? '15' : settings.bufferMs <= 50 ? '30' : '80'} options={BUFFERS} onChange={(value) => void save({ bufferMs: Number(value) })} />
          </div>
          <p class="hint">Se a música falhar, use uma folga longa. Hoje o som leva {sound.latencyMs} ms para sair.</p>
          <Switch
            label="Modo exclusivo"
            hint={sound.exclusive ? 'Em uso: só o karaokê toca neste dispositivo.' : 'Resposta mais rápida, mas nenhum outro programa toca no mesmo dispositivo.'}
            checked={settings.exclusive}
            onChange={(exclusive) => void save({ exclusive })}
          />
        </Module>
      </div>
    </Page>
  );
}
