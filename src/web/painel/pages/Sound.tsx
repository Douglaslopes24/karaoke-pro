import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { Segmented, Switch } from '@/ui/controls';
import { MusicTone, VoicePlace, Volumes } from '@/ui/mixer';
import { useSettings } from '@/ui/settings';
import { Module, Page } from '../layout';
import { Output, type SoundSettings } from '../parts/Output';

const BUFFERS = [
  { value: '15', label: 'Curto' },
  { value: '30', label: 'Normal' },
  { value: '80', label: 'Longo' },
] as const;

export function SoundPage() {
  const sound = realtime.topic('sound').value;
  const [settings, save] = useSettings<SoundSettings>('sound');
  if (!settings || !sound) {
    return <Page title="Som">{null}</Page>;
  }

  return (
    <Page title="Som" intro="Por onde a música sai, com que volume e com que cara.">
      {sound.problem && <p class="notice page-notice">{sound.problem}</p>}
      <div class="columns">
        <div class="stack">
          <Module label="Saída">
            <Output settings={settings} save={save} />
          </Module>
          <Volumes>
            <Switch label="Igualar o volume das músicas" hint="Gravações baixas sobem e altas descem, para ninguém correr até o botão." checked={settings.evenVolume} onChange={(evenVolume) => void save({ evenVolume })} />
          </Volumes>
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
        <div class="stack">
          <MusicTone />
          <VoicePlace onMicrophones={() => navigate('/painel/microfones')} />
        </div>
      </div>
    </Page>
  );
}
