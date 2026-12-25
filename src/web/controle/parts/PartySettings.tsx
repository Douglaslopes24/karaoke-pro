import { useEffect, useState } from 'preact/hooks';
import { api } from '@/api';
import { run, Segmented, Switch } from '@/ui/controls';
import { MusicVolume } from './Volume';

interface StageSettings {
  autoPlay: boolean;
  announceSeconds: number;
  resultsSeconds: number;
}

const PAUSES = [
  { value: '0', label: 'Sem pausa' },
  { value: '5', label: '5 s' },
  { value: '10', label: '10 s' },
  { value: '20', label: '20 s' },
  { value: '40', label: '40 s' },
] as const;

/** O ritmo da festa: volume, emenda entre as músicas e tempo de troca de cantor. */
export function PartySettings() {
  const [settings, setSettings] = useState<StageSettings | null>(null);
  useEffect(() => {
    void run(async () => setSettings(await api.get('/api/settings/stage')));
  }, []);

  const save = (change: Partial<StageSettings>) => {
    if (settings) {
      void run(async () => setSettings(await api.put('/api/settings/stage', { ...settings, ...change })));
    }
  };

  return (
    <section class="block">
      <h2>A festa</h2>
      <div class="field">
        <span>Volume da música</span>
        <MusicVolume />
      </div>
      {settings && (
        <>
          <Switch label="Chamar a próxima sozinha" hint="Acabou uma música, a seguinte da fila entra no palco." checked={settings.autoPlay} onChange={(autoPlay) => save({ autoPlay })} />
          <div class="field">
            <span>Tempo para pegar o microfone</span>
            <Segmented label="Tempo para pegar o microfone" value={String(settings.announceSeconds) as (typeof PAUSES)[number]['value']} options={PAUSES} onChange={(value) => save({ announceSeconds: Number(value) })} />
          </div>
        </>
      )}
    </section>
  );
}
