import { ExternalLink, MonitorPlay, MonitorX } from 'lucide-preact';
import { api } from '@/api';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { useSettings } from '@/ui/settings';
import { Module } from '../layout';

export interface DesktopSettings {
  openTvAutomatically: boolean;
  tvScreen: string | null;
  keepAwake: boolean;
}

/** A mesma tela, no navegador que a pessoa já tem. */
const OpenInBrowser = ({ label }: { label: string }) => (
  <a class="button small" href="/tv" target="_blank" rel="noreferrer">
    <ExternalLink size={16} /> {label}
  </a>
);

/** Abre e fecha a tela do público e escolhe em que monitor ela fica. Sem janelas neste PC, explica o outro caminho. */
export function TvWindow() {
  const shell = realtime.topic('shell').value;
  const [settings, save] = useSettings<DesktopSettings>('desktop');
  if (!shell?.available) {
    return (
      <Module label="Abrir em outro navegador">
        <p>Abra a página abaixo no navegador que está na televisão e deixe em tela cheia (F11).</p>
        <OpenInBrowser label="Abrir a tela da televisão" />
      </Module>
    );
  }

  const external = shell.screens.filter((s) => !s.isPrimary);
  const chosen = settings?.tvScreen && shell.screens.some((s) => s.id === settings.tvScreen) ? settings.tvScreen : external[0]?.id;
  return (
    <Module label="Tela do público">
      {shell.problem && (
        <>
          <p class="notice">{shell.problem}</p>
          <p>Enquanto isso, ela abre no navegador: leve a janela para a televisão e deixe em tela cheia (F11).</p>
          <OpenInBrowser label="Abrir no navegador" />
        </>
      )}
      <p class="readout-line">
        <span class={shell.tvOpen ? 'led on' : 'led'} />
        <strong>{shell.tvOpen ? 'No ar' : 'Fechada'}</strong>
      </p>
      <p class="hint">
        {external.length === 0
          ? 'Nenhuma televisão encontrada. Ligue o cabo HDMI e, se for preciso, aperte Windows + P e escolha “Estender”.'
          : 'Para fechar pela própria televisão, aperte Esc.'}
      </p>
      <ul class="screens">
        {shell.screens.map((screen) => (
          <li key={screen.id}>
            <button
              type="button"
              class="screen"
              aria-pressed={screen.id === chosen}
              style={{ aspectRatio: `${screen.width} / ${screen.height}` }}
              onClick={() => void save({ tvScreen: screen.id })}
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
      <button type="button" class={shell.tvOpen ? 'button' : 'button primary'} onClick={() => void run(() => api.post('/api/shell/tv', { enabled: !shell.tvOpen }))}>
        {shell.tvOpen ? <MonitorX size={18} /> : <MonitorPlay size={18} />}
        {shell.tvOpen ? 'Fechar a televisão' : external.length ? 'Abrir a televisão' : 'Abrir neste monitor'}
      </button>
    </Module>
  );
}
