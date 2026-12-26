import { useEffect, useRef, useState } from 'preact/hooks';
import { Maximize } from 'lucide-preact';
import { silentMicrophone } from '@/microphones';
import type { StageState } from '@/protocol';
import { realtime } from '@/realtime';
import { session, sessionError } from '@/session';
import { Logo } from '@/ui/visuals';
import { Diagnostics } from './Diagnostics';
import { Announce } from './scenes/Announce';
import { Idle } from './scenes/Idle';
import { Pair } from './scenes/Pair';
import { Performance } from './scenes/Performance';
import { Result } from './scenes/Result';
import { SyncTest } from './scenes/SyncTest';
import { Strip } from './Strip';

/** Uma queda curta nem aparece: a letra continua, porque a tela calcula o tempo sozinha. */
const PATIENCE = 3000;
const POINTER_IDLE = 2500;
/** Um cabo mexido volta antes disto, e ninguém precisa saber. */
const CABLE_PATIENCE = 1500;
/** Tempo de um cartaz sair da frente. */
const LEAVING = 650;

export function Tv() {
  const stage = realtime.topic('stage').value;
  const settings = realtime.topic('screen').value;
  const margin = settings?.margin ?? 0;
  const isAwake = usePointer();
  const isLost = useDelayed(realtime.status.value !== 'online', PATIENCE);
  const silent = silentMicrophone(realtime.topic('microphones').value);
  const isSilent = useDelayed(!!silent, CABLE_PATIENCE);
  const hasDiagnostics = useToggleKey('d');
  const item = stage?.item;
  const isAnnouncing = stage?.phase === 'announcing';
  const hasPoster = usePresence(isAnnouncing, LEAVING);
  const result = useLast(stage, stage?.phase === 'results' && !!stage.item);

  let scene;
  if (!session.value) {
    scene = <Waiting text={sessionError.value ?? 'Procurando o karaokê…'} />;
  } else if (!session.value.paired) {
    scene = <Pair />;
  } else if (!stage) {
    scene = <Waiting text="Conectando ao karaokê…" />;
  } else if (item && stage.phase !== 'results') {
    scene = (
      <>
        <Performance key={item.id} item={item} stage={stage} />
        {/* Montada desde a chamada: a letra e o vídeo já estão prontos quando o cartaz sai. */}
        {hasPoster && <Announce key={item.id} item={item} stage={stage} isLeaving={!isAnnouncing} />}
      </>
    );
  } else if (!item) {
    scene = settings?.syncTest ? <SyncTest /> : <Idle stage={stage} />;
  }

  return (
    <div class={isAwake ? 'tv awake' : 'tv'} style={{ '--margin-x': `${margin}vw`, '--margin-y': `${margin}vh` }}>
      {scene}
      {/* A próxima chamada é colada por cima do resultado; sem próxima, ele é arrancado. */}
      {result && <Result key={result.take} item={result.item!} stage={result} isLeaving={stage !== result && !item} />}
      {session.value?.paired &&
        (isLost ? (
          <Strip place="top">Sem contato com o computador. Tentando de novo…</Strip>
        ) : (
          isSilent && <Strip place="top">{silent!.name} sem som. Confira o cabo, a pilha ou o receptor.</Strip>
        ))}
      {isAwake && innerHeight < screen.height && !document.fullscreenElement && (
        <button type="button" class="button primary fullscreen" onClick={() => void document.documentElement.requestFullscreen()}>
          <Maximize size={20} /> Tela cheia
        </button>
      )}
      {hasDiagnostics && <Diagnostics />}
    </div>
  );
}

function Waiting({ text }: { text: string }) {
  return (
    <main class="waiting">
      <Logo size={120} />
      <p>{text}</p>
    </main>
  );
}

/** Verdadeiro quando a condição dura mais que o tempo dado. */
function useDelayed(condition: boolean, delay: number): boolean {
  const [isDue, setDue] = useState(false);
  useEffect(() => {
    setDue(false);
    if (condition) {
      const timer = setTimeout(() => setDue(true), delay);
      return () => clearTimeout(timer);
    }

    return undefined;
  }, [condition, delay]);
  return condition && isDue;
}

/** Continua verdadeiro o tempo de a peça sair da tela. */
function usePresence(isShown: boolean, leaving: number): boolean {
  const [isPresent, setPresent] = useState(isShown);
  useEffect(() => {
    if (isShown) {
      setPresent(true);
      return undefined;
    }

    const timer = setTimeout(() => setPresent(false), leaving);
    return () => clearTimeout(timer);
  }, [isShown, leaving]);
  return isShown || isPresent;
}

/** O último resultado, que fica na parede o tempo de o próximo cartaz ser colado por cima. */
function useLast(stage: StageState | undefined, isResult: boolean): StageState | null {
  const last = useRef<StageState | null>(null);
  if (isResult) {
    last.current = stage!;
  }

  return usePresence(isResult, LEAVING) ? last.current : null;
}

/** O cursor some da televisão até alguém mexer no mouse. */
function usePointer(): boolean {
  const [isAwake, setAwake] = useState(false);
  useEffect(() => {
    let timer = 0;
    const wake = (event: PointerEvent) => {
      if (event.movementX === 0 && event.movementY === 0) {
        return;
      }

      setAwake(true);
      clearTimeout(timer);
      timer = window.setTimeout(() => setAwake(false), POINTER_IDLE);
    };
    addEventListener('pointermove', wake);
    return () => {
      removeEventListener('pointermove', wake);
      clearTimeout(timer);
    };
  }, []);
  return isAwake;
}

function useToggleKey(key: string): boolean {
  const [isOn, setOn] = useState(false);
  useEffect(() => {
    const listen = (event: KeyboardEvent) => {
      if (event.key.toLowerCase() === key && !event.ctrlKey && !event.metaKey && !(event.target instanceof HTMLInputElement)) {
        setOn((value) => !value);
      }
    };
    addEventListener('keydown', listen);
    return () => removeEventListener('keydown', listen);
  }, [key]);
  return isOn;
}
