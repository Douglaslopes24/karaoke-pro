import { useEffect, useState } from 'preact/hooks';
import { ExternalLink, MonitorPlay, MonitorX } from 'lucide-preact';
import { api } from '@/api';
import { bytes, count } from '@/format';
import type { ScreenSettings } from '@/protocol';
import { realtime } from '@/realtime';
import { run, Slider, Switch, toast } from '@/ui/controls';
import { useLive } from '@/ui/live';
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
      void run(async () => setSettings(await api.patch('/api/settings/desktop', change)));
    }
  };

  if (shell && !shell.available) {
    return (
      <Page title="Televisão" intro="O servidor está rodando sem janelas neste computador.">
        <div class="columns">
          <Module label="Abrir em outro navegador" class="span">
            <p>Abra a página abaixo no navegador que está na televisão e deixe em tela cheia (F11).</p>
            <a class="button small" href="/tv" target="_blank" rel="noreferrer">
              <ExternalLink size={16} /> Abrir a tela da televisão
            </a>
          </Module>
          <Picture />
          <PreparedVideos />
        </div>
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
        <Picture />
        <PreparedVideos />
      </div>
    </Page>
  );
}

/** Ajustes que a televisão obedece na hora, com uma miniatura dela para quem está longe da tela. */
function Picture() {
  const screen = realtime.topic('screen').value;
  const save = (change: Partial<ScreenSettings>) => run(() => api.patch('/api/settings/screen', change));
  const [size, setSize] = useLive(screen?.lyricsSize ?? 100, (lyricsSize) => save({ lyricsSize }));
  const [margin, setMargin] = useLive(screen?.margin ?? 0, (value) => save({ margin: value }));
  const [lag, setLag] = useLive(screen?.pictureLagMs ?? 0, (pictureLagMs) => save({ pictureLagMs }));
  if (!screen) {
    return null;
  }

  return (
    <Module label="Imagem">
      <div class="tv-preview" style={{ '--margin': `${margin}%`, '--lyrics': size / 100 }} aria-hidden="true">
        <div>
          <strong>Ó Senhor, Deus de amor,</strong>
          <span>pobrezinho nasceu em Belém.</span>
        </div>
      </div>
      <label class="field">
        <span>Tamanho da letra: {size}%</span>
        <Slider label="Tamanho da letra" min={70} max={130} step={5} value={size} text={`${size}%`} onInput={setSize} />
      </label>
      <label class="field">
        <span>Margem: {margin === 0 ? 'nenhuma' : `${margin}%`}</span>
        <Slider label="Margem da tela" max={8} value={margin} text={`${margin}%`} onInput={setMargin} />
        <small>Aumente se a televisão corta as bordas da imagem.</small>
      </label>
      <label class="field">
        <span>Adiantar a imagem: {lag === 0 ? 'não' : `${lag} ms`}</span>
        <Slider label="Adiantar a imagem" max={500} step={5} value={lag} text={`${lag} milissegundos`} onInput={setLag} />
        <small>Se a letra anda atrás da música, aumente até as duas se encontrarem. Se anda na frente, use o atraso na página Som.</small>
      </label>
    </Module>
  );
}

function PreparedVideos() {
  const [usage, setUsage] = useState<{ files: number; bytes: number } | null>(null);
  useEffect(() => {
    void run(async () => setUsage(await api.get('/api/library/prepared')));
  }, []);

  const clear = () =>
    run(async () => {
      const left = await api.delete<{ files: number; bytes: number }>('/api/library/prepared');
      setUsage(left);
      toast(left.files > 0 ? 'Limpo. Ficaram só os vídeos da fila de agora.' : 'Espaço liberado.');
    });
  return (
    <Module label="Vídeos preparados">
      <p class="readout-line">
        <strong>{usage ? (usage.files === 0 ? 'Nenhum' : bytes(usage.bytes)) : '…'}</strong>
        {!!usage?.files && <span class="hint">{count(usage.files, 'vídeo', 'vídeos')}</span>}
      </p>
      <p class="hint">Vídeos em formatos antigos são convertidos uma vez para a televisão mostrar. Os arquivos originais não mudam, e o que for apagado aqui é refeito quando a música voltar para a fila.</p>
      <button type="button" class="button small" disabled={!usage?.files} onClick={() => void clear()}>
        Limpar
      </button>
    </Module>
  );
}
