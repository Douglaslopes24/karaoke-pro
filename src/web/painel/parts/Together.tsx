import { useEffect } from 'preact/hooks';
import { CircleStop, Minus, Plus, Timer } from 'lucide-preact';
import { api } from '@/api';
import { realtime } from '@/realtime';
import { run, Slider } from '@/ui/controls';
import { useLive } from '@/ui/live';
import { Module } from '../layout';

const MOST_MS = 500;
const STEP_MS = 10;

const setTest = (enabled: boolean) => api.put('/api/screen/sync-test', { enabled });

/**
 * Acerta a imagem com o som. Para quem olha é uma coisa só: um chega antes do outro. Por baixo são
 * dois ajustes, porque a demora do som também interessa à análise da voz.
 */
export function Together() {
  const screen = realtime.topic('screen').value;
  const isIdle = realtime.topic('stage').value?.phase === 'idle';
  const sound = realtime.topic('sound').value;
  const [shift, setShift] = useLive(screen && sound ? screen.pictureLagMs - sound.outputDelayMs : 0, async (value) => {
    const [pictureLagMs, outputDelayMs] = [Math.max(0, value), Math.max(0, -value)];
    await Promise.all([
      screen!.pictureLagMs !== pictureLagMs && run(() => api.patch('/api/settings/screen', { pictureLagMs })),
      sound!.outputDelayMs !== outputDelayMs && run(() => api.patch('/api/settings/sound', { outputDelayMs })),
    ]);
  });

  // Quem sai da página não deixa a sala estalando.
  useEffect(
    () => () => {
      if (realtime.topic('screen').peek()?.syncTest) {
        void setTest(false).catch(() => undefined);
      }
    },
    [],
  );
  if (!screen || !sound) {
    return null;
  }

  const move = (by: number) => setShift(Math.min(MOST_MS, Math.max(-MOST_MS, shift + by)));
  return (
    <Module label="Imagem e som juntos">
      <p>
        {screen.syncTest
          ? 'Olhe para a televisão: a bola tem que bater no chão junto com o estalo das caixas.'
          : 'Se a letra anda na frente ou atrás da música, faça o teste e mexa aqui até os dois se encontrarem.'}
      </p>
      <button type="button" class={screen.syncTest ? 'button' : 'button primary'} disabled={!isIdle} onClick={() => void run(() => setTest(!screen.syncTest))}>
        {screen.syncTest ? <CircleStop size={18} /> : <Timer size={18} />} {screen.syncTest ? 'Parar o teste' : 'Testar imagem e som'}
      </button>
      {!isIdle && <p class="hint">Com música no palco não dá para testar. Pare a festa ou espere a fila acabar.</p>}
      <div class="shift">
        <strong>{shift === 0 ? 'Sem ajuste' : `Imagem ${shift > 0 ? 'adiantada' : 'atrasada'} ${Math.abs(shift)} ms`}</strong>
        <div>
          <button type="button" class="icon-button" aria-label="Atrasar a imagem um pouco" disabled={shift <= -MOST_MS} onClick={() => move(-STEP_MS)}>
            <Minus size={20} />
          </button>
          <Slider label="Imagem em relação ao som" min={-MOST_MS} max={MOST_MS} step={5} value={shift} text={`${shift} milissegundos`} onInput={setShift} />
          <button type="button" class="icon-button" aria-label="Adiantar a imagem um pouco" disabled={shift >= MOST_MS} onClick={() => move(STEP_MS)}>
            <Plus size={20} />
          </button>
        </div>
        <p class="hint">
          <span>se a imagem vem antes</span>
          <span>se a imagem vem depois</span>
        </p>
      </div>
    </Module>
  );
}
