import { useEffect, useState } from 'preact/hooks';
import { api } from '@/api';
import { bytes, count } from '@/format';
import type { ScreenSettings } from '@/protocol';
import { realtime } from '@/realtime';
import { run, Slider, Switch, toast } from '@/ui/controls';
import { useLive } from '@/ui/live';
import { useSettings } from '@/ui/settings';
import { Module, Page } from '../layout';
import { Together } from '../parts/Together';
import { type DesktopSettings, TvWindow } from '../parts/TvWindow';

export function TelevisionPage() {
  const shell = realtime.topic('shell').value;
  const hasWindows = shell?.available !== false;
  return (
    <Page title="Televisão" intro={hasWindows ? 'A tela que o público vê, em tela cheia no monitor ligado por HDMI.' : 'O servidor está rodando sem janelas neste computador.'}>
      {shell && (
        <div class="columns">
          <div class="stack">
            <TvWindow />
            <Together />
            {hasWindows && <Behavior />}
          </div>
          <div class="stack">
            <Picture />
            <PreparedVideos />
          </div>
        </div>
      )}
    </Page>
  );
}

function Behavior() {
  const [settings, save] = useSettings<DesktopSettings>('desktop');
  return settings ? (
    <Module label="Comportamento">
      <Switch
        label="Abrir sozinha quando houver um segundo monitor"
        hint="Se o cabo HDMI cair, a tela volta sem precisar mexer no computador."
        checked={settings.openTvAutomatically}
        onChange={(openTvAutomatically) => void save({ openTvAutomatically })}
      />
      <Switch label="Manter o computador acordado" hint="Enquanto a televisão está aberta, o Windows não apaga a tela nem suspende." checked={settings.keepAwake} onChange={(keepAwake) => void save({ keepAwake })} />
    </Module>
  ) : null;
}

/** Ajustes que a televisão obedece na hora, com uma miniatura dela para quem está longe da tela. */
function Picture() {
  const screen = realtime.topic('screen').value;
  const save = (change: Partial<ScreenSettings>) => run(() => api.patch('/api/settings/screen', change));
  const [size, setSize] = useLive(screen?.lyricsSize ?? 100, (lyricsSize) => save({ lyricsSize }));
  const [margin, setMargin] = useLive(screen?.margin ?? 0, (value) => save({ margin: value }));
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
