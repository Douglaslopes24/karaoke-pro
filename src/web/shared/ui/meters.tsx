import { useEffect, useRef } from 'preact/hooks';
import { cents, height, lit, SoundCheck, VERDICTS } from '../microphones';
import type { Meter } from '../protocol';
import { realtime } from '../realtime';

const LIGHTS = 30;
const PEAK_STAYS = 1300;
const CLIP_STAYS = 2000;

/** Recebe os medidores só enquanto a tela está aberta: assinar mantém os microfones ligados. */
export function useMeters(): void {
  useEffect(() => {
    realtime.topic('meters');
    return () => realtime.drop('meters');
  }, []);
}

export function useMeter(id: string): Meter | undefined {
  return realtime.topic('meters').value?.find((m) => m.id === id);
}

/** O medidor, menos durante uma medição de atraso: ali o que se ouve são bipes, e não voz. */
function useVoice(id: string): Meter | undefined {
  const meter = useMeter(id);
  return realtime.topic('microphones').value?.calibrating ? undefined : meter;
}

/** Escada de luzes: o nível, o maior pico recente e a luz de estouro no topo. */
export function Ladder({ id, label }: { id: string; label: string }) {
  const meter = useMeter(id);
  const peak = useRef({ db: -Infinity, at: 0, clippedAt: -Infinity });
  const now = performance.now();
  if (meter) {
    if (meter.peakDb >= peak.current.db || now - peak.current.at > PEAK_STAYS) {
      peak.current.db = meter.peakDb;
      peak.current.at = now;
    }

    if (meter.clipped) {
      peak.current.clippedAt = now;
    }
  }

  return (
    <div
      class="ladder"
      role="meter"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={meter ? Math.round(height(meter.peakDb) * 100) : 0}
      style={{ '--count': LIGHTS, '--level': meter ? lit(meter.peakDb, LIGHTS) : 0, '--peak': meter ? lit(peak.current.db, LIGHTS) : 0 }}
    >
      <span class={now - peak.current.clippedAt < CLIP_STAYS ? 'ladder-clip on' : 'ladder-clip'} />
      <span class="lights ladder-lights">
        <i />
        <b />
      </span>
    </div>
  );
}

/** A nota que está soando, com um ponteiro de afinador. */
export function Tuner({ id }: { id: string }) {
  const meter = useVoice(id);
  const last = useRef<{ name: string; cents: number } | null>(null);
  const isSinging = !!meter && meter.note !== null;
  if (isSinging) {
    last.current = { name: meter.noteName!, cents: cents(meter.note!) };
  }

  // Ao parar de cantar, a última nota fica apagada em vez de sumir.
  const shown = last.current;
  return (
    <div class={isSinging ? 'tuner on' : shown ? 'tuner' : 'tuner unused'}>
      <strong>{shown?.name ?? 'Nota'}</strong>
      <span class="tuner-scale">
        <i style={{ transform: `translateX(${shown ? shown.cents : 0}%)` }} class={shown && Math.abs(shown.cents) <= 15 ? 'centered' : ''} />
      </span>
      <span class="hint">{isSinging && meter.wobble !== null ? steadiness(meter.wobble) : ' '}</span>
    </div>
  );
}

function steadiness(wobble: number): string {
  return wobble < 15 ? 'voz firme' : wobble < 40 ? 'voz balançando' : 'voz solta';
}

/** Diz em palavras o que o medidor mostra. */
export function LevelVerdict({ id }: { id: string }) {
  const meter = useVoice(id);
  const check = useRef(new SoundCheck());
  const now = performance.now();
  if (meter) {
    check.current.add(meter, now);
  }

  const verdict = check.current.verdict(now);
  return <span class={`verdict ${verdict}`}>{VERDICTS[verdict]}</span>;
}
