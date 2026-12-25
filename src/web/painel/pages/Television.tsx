import { useEffect, useState } from 'preact/hooks';
import { ExternalLink, MonitorPlay, MonitorX } from 'lucide-preact';
import { api } from '@/api';
import { realtime } from '@/realtime';
import { run, Switch } from '@/ui/controls';
import { Module, Page } from '../layout';

interface DesktopSettings {
  openTvAutomatically: boolean;
  tvScreen: string | null;
  keepAwake: boolean;
}

export function TelevisionPage() {
  const shell = realtime.topic('shell').value;
  const [settings, setSettings] = useState<DesktopSettings | null>(null);

  useEffect(() => {
    void run(async () => setSettings(await api.get('/api/settings/desktop')));
  }, []);

  const save = (change: Partial<DesktopSettings>) => {
    if (settings) {
      void run(async () => setSettings(await api.put('/api/settings/desktop', { ...settings, ...change })));
    }
  };

  if (shell && !shell.available) {
    return (
      <Page title="Televisão" intro="O servidor está rodando sem janelas neste computador.">
        <Module label="Abrir em outro navegador">
          <p>Abra a página abaixo no navegador que está na televisão e deixe em tela cheia (F11).</p>
          <a class="button small" href="/tv" target="_blank" rel="noreferrer">
            <ExternalLink size={16} /> Abrir a tela da televisão
          </a>
        </Module>
      </Page>
    );
  }

  const external = shell?.screens.filter((s) => !s.isPrimary) ?? [];
  const chosen = settings?.tvScreen && shell?.screens.some((s) => s.id === settings.tvScreen) ? settings.tvScreen : external[0]?.id;
  return (
    <Page title="Televisão" intro="A tela que o público vê, em tela cheia no monitor ligado por HDMI.">
      {shell?.problem && <p class="notice page-notice">{shell.problem}</p>}
      <div class="columns">
        <Module label="Situação">
          <p class="readout-line">
            <span class={shell?.tvOpen ? 'led on' : 'led'} />
            <strong>{shell?.tvOpen ? 'No ar' : 'Fechada'}</strong>
          </p>
          <p class="hint">
            {external.length === 0
              ? 'Nenhuma televisão encontrada. Ligue o cabo HDMI e, se for preciso, aperte Windows + P e escolha “Estender”.'
              : 'Para fechar pela própria televisão, aperte Esc.'}
          </p>
          <button type="button" class={shell?.tvOpen ? 'button' : 'button primary'} onClick={() => void run(() => api.post('/api/shell/tv', { enabled: !shell?.tvOpen }))}>
            {shell?.tvOpen ? <MonitorX size={18} /> : <MonitorPlay size={18} />}
            {shell?.tvOpen ? 'Fechar a televisão' : external.length ? 'Abrir a televisão' : 'Abrir neste monitor'}
          </button>
        </Module>

        <Module label="Monitor da televisão">
          <ul class="screens">
            {shell?.screens.map((screen) => (
              <li key={screen.id}>
                <button
                  type="button"
                  class="screen"
                  aria-pressed={screen.id === chosen}
                  style={{ aspectRatio: `${screen.width} / ${screen.height}` }}
                  onClick={() => save({ tvScreen: screen.id })}
                >
                  <strong>{screen.label}</strong>
                  <span>
                    {screen.width} × {screen.height}
                  </span>
                  {screen.isPrimary && <span>principal</span>}
                </button>
              </li>
            ))}
          </ul>
        </Module>

        {settings && (
          <Module label="Comportamento" class="span">
            <Switch
              label="Abrir sozinha quando houver um segundo monitor"
              hint="Se o cabo HDMI cair, a tela volta sem precisar mexer no computador."
              checked={settings.openTvAutomatically}
              onChange={(openTvAutomatically) => save({ openTvAutomatically })}
            />
            <Switch
              label="Manter o computador acordado"
              hint="Enquanto a televisão está aberta, o Windows não apaga a tela nem suspende."
              checked={settings.keepAwake}
              onChange={(keepAwake) => save({ keepAwake })}
            />
          </Module>
        )}
      </div>
    </Page>
  );
}
