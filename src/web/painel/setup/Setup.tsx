import { useEffect } from 'preact/hooks';
import { signal } from '@preact/signals';
import { ArrowLeft, ArrowRight, Check, X } from 'lucide-preact';
import { names } from '@/format';
import { realtime } from '@/realtime';
import { match, navigate, path } from '@/router';
import { Overlays } from '@/ui/controls';
import { useSettings } from '@/ui/settings';
import { type Step, STEPS } from './steps';

export interface SetupSettings {
  isDone: boolean;
}

const HOME = '/painel/comecar';
const END = 'pronto';

/** Até onde a pessoa já foi: só o que ficou para trás é riscado do roteiro. */
const reached = signal(0);

export const isSetup = () => path.value.startsWith(HOME);

/** Na primeira vez, o painel abre pelo assistente. Quem já o terminou, ou o dispensou, não o vê mais. */
export function useFirstTime(): boolean {
  const [settings] = useSettings<SetupSettings>('setup');
  const isHome = path.value.replace(/\/$/, '') === '/painel';
  useEffect(() => {
    if (settings && !settings.isDone && isHome) {
      navigate(HOME, true);
    }
  }, [settings, isHome]);
  return isHome && settings?.isDone !== true;
}

/** A montagem da casa, um passo de cada vez, com o roteiro colado ao lado. */
export function Setup() {
  const [, save] = useSettings<SetupSettings>('setup');
  const id = match(`${HOME}/:step`)?.step;
  const found = STEPS.findIndex((step) => step.id === id);
  const index = id === END ? STEPS.length : Math.max(0, found);
  useEffect(() => {
    reached.value = Math.max(reached.value, index);
  }, [index]);

  const step = STEPS[index];
  const go = (to: number) => navigate(`${HOME}/${STEPS[to]?.id ?? END}`);
  const leave = async () => {
    await save({ isDone: true });
    navigate('/painel');
  };
  return (
    <div class="setup">
      <Setlist current={index} go={go} />
      <main key={index}>
        <header>
          <div>
            <p class="setup-count">{step ? `Passo ${index + 1} de ${STEPS.length}` : 'Roteiro completo'}</p>
            <h1>{step ? step.question : 'Pode abrir a casa'}</h1>
            {step && <p>{step.help}</p>}
          </div>
          {step && (
            <button type="button" class="button small quiet" onClick={() => void leave()}>
              <X size={18} /> Sair do assistente
            </button>
          )}
        </header>
        {step ? <step.body /> : <Ending go={go} />}
        <footer>
          {index > 0 && (
            <button type="button" class="button" onClick={() => go(index - 1)}>
              <ArrowLeft size={18} /> Voltar
            </button>
          )}
          {step ? (
            <button type="button" class={step.isReady() ? 'button primary' : 'button'} onClick={() => go(index + 1)}>
              {step.isReady() ? 'Continuar' : 'Deixar para depois'} <ArrowRight size={18} />
            </button>
          ) : (
            <button type="button" class="button primary" onClick={() => void leave()}>
              <Check size={18} /> Terminar
            </button>
          )}
        </footer>
      </main>
      <Overlays />
    </div>
  );
}

/** O roteiro que as bandas colam no chão do palco: o que passou sai riscado. */
function Setlist({ current, go }: { current: number; go: (to: number) => void }) {
  const server = realtime.topic('server').value;
  return (
    <aside class="setlist">
      <div class="setlist-paper">
        <h2>Roteiro</h2>
        <p class="ellipsis">{server?.name ?? ' '}</p>
        <ol>
          {STEPS.map((step, i) => {
            const isPast = i !== current && i < Math.max(reached.value, current);
            return (
              <li key={step.id} class={isPast ? (step.isReady() ? 'done' : 'later') : ''}>
                <button type="button" aria-current={i === current ? 'step' : undefined} onClick={() => go(i)}>
                  <span>{step.name}</span>
                  {isPast && <small>{step.isReady() ? <Check size={20} strokeWidth={3.5} aria-label="pronto" /> : 'depois'}</small>}
                </button>
              </li>
            );
          })}
        </ol>
      </div>
    </aside>
  );
}

function Ending({ go }: { go: (to: number) => void }) {
  const missing = STEPS.filter((step) => !step.isReady());
  return (
    <div class="setup-end">
      <p>
        {missing.length === 0
          ? 'Som, microfones, televisão e tablet no lugar. Escolha as músicas no tablet e aperte Começar.'
          : `Dá para começar assim mesmo. Ficou para depois: ${names(missing.map((step) => step.name.toLocaleLowerCase('pt-BR')))}.`}
      </p>
      <ul>
        {STEPS.map((step, i) => (
          <Outcome key={step.id} step={step} onOpen={() => go(i)} />
        ))}
      </ul>
      <p class="hint">Este assistente continua em Sistema, para quando a sala mudar.</p>
    </div>
  );
}

function Outcome({ step, onOpen }: { step: Step; onOpen: () => void }) {
  const isReady = step.isReady();
  return (
    <li>
      <span class={isReady ? 'led on' : 'led warn'} />
      <strong>{step.name}</strong>
      <span class="hint">{isReady ? 'pronto' : 'ficou para depois'}</span>
      {!isReady && (
        <button type="button" class="button small" onClick={onOpen}>
          Fazer agora
        </button>
      )}
    </li>
  );
}
