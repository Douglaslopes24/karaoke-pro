import type { StageSettings } from '@/protocol';
import { Segmented, Switch } from '@/ui/controls';
import { useSettings } from '@/ui/settings';
import { MusicVolume } from './Volume';

const PAUSES = [
  { value: '0', label: 'Sem pausa' },
  { value: '5', label: '5 s' },
  { value: '10', label: '10 s' },
  { value: '20', label: '20 s' },
  { value: '40', label: '40 s' },
] as const;

/** O ritmo da festa: volume, emenda entre as músicas e tempo de troca de cantor. */
export function PartySettings() {
  const [settings, save] = useSettings<StageSettings>('stage');
  return (
    <section class="block">
      <h2>A festa</h2>
      <div class="field">
        <span>Volume da música</span>
        <MusicVolume />
      </div>
      {settings && (
        <>
          <Switch label="Chamar a próxima sozinha" hint="Acabou uma música, a seguinte da fila entra no palco." checked={settings.autoPlay} onChange={(autoPlay) => void save({ autoPlay })} />
          <div class="field">
            <span>Tempo para pegar o microfone</span>
            <Segmented
              label="Tempo para pegar o microfone"
              value={PAUSES.find((p) => Number(p.value) === settings.announceSeconds)?.value ?? null}
              options={PAUSES}
              onChange={(value) => void save({ announceSeconds: Number(value) })}
            />
          </div>
        </>
      )}
    </section>
  );
}
