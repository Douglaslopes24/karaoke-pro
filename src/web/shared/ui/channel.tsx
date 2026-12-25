import type { ComponentChildren } from 'preact';
import { api } from '../api';
import { ago } from '../format';
import type { Microphone } from '../protocol';
import { realtime } from '../realtime';
import { run, Slider, Switch } from './controls';
import { useLive } from './live';
import { Ladder, LevelVerdict, Tuner } from './meters';

const SCALE = [0, -6, -12, -24, -36, -48, -60];

interface ChannelProps {
  microphone: Microphone;
  /** O microfone que está sendo medido agora, este ou outro. */
  calibrating: string | null;
  /** Botões ao lado do nome. */
  actions?: ComponentChildren;
  /** Ajustes que só o painel do PC tem. */
  children?: ComponentChildren;
}

/** Um microfone como uma tira de mesa de som: ouvir, ajustar e dizer de quem é. A mesma no PC e no tablet. */
export function Channel({ microphone, calibrating, actions, children }: ChannelProps) {
  const url = `/api/microphones/${microphone.id}`;
  const change = (values: Partial<Microphone>) => run(() => api.patch(url, values));
  const [gain, setGain] = useLive(microphone.gainDb, (gainDb) => change({ gainDb }));
  const [volume, setVolume] = useLive(microphone.volume, (value) => change({ volume: value }));
  const people = realtime.topic('participants').value ?? [];
  const outputDelay = realtime.topic('sound').value?.latencyMs;
  const isOpen = microphone.state === 'listening';
  const isLost = microphone.state === 'missing' || microphone.state === 'failed';
  const isMeasuring = calibrating === microphone.id;
  const { delay } = microphone;

  return (
    <section class="module channel" aria-label={microphone.name}>
      <header>
        <span class={isLost ? 'led bad' : isOpen ? (microphone.problem ? 'led warn' : 'led on') : 'led'} />
        <input class="inline-input" aria-label="Nome do microfone" maxLength={40} value={microphone.name} onChange={(event) => void change({ name: event.currentTarget.value })} />
        {actions}
      </header>

      {microphone.problem && <p class={isLost ? 'notice bad' : 'notice'}>{microphone.problem}</p>}

      {!isLost && (
        <div class="channel-check">
          <div class="channel-meter">
            <Ladder id={microphone.id} label={`Nível de ${microphone.name}`} />
            <ol aria-hidden="true">
              {SCALE.map((db) => (
                <li key={db} style={{ '--at': 1 + db / 60 }}>
                  {db === 0 ? '0' : `−${-db}`}
                </li>
              ))}
            </ol>
          </div>
          <div class="channel-voice">
            <Tuner id={microphone.id} />
            <LevelVerdict id={microphone.id} />
            <label class="field">
              <span>
                Ganho: {gain > 0 && '+'}
                {gain.toLocaleString('pt-BR')} dB
              </span>
              <Slider label={`Ganho de ${microphone.name}`} min={-20} max={40} value={gain} text={`${gain} decibéis`} onInput={setGain} />
            </label>
          </div>
        </div>
      )}

      <label class="field">
        <span>De quem é</span>
        <select class="select" value={microphone.participantId ?? ''} onChange={(event) => void change({ participantId: event.currentTarget.value ? Number(event.currentTarget.value) : null })}>
          <option value="">De quem estiver na vez</option>
          {people.map((person) => (
            <option key={person.id} value={person.id}>
              {person.name}
            </option>
          ))}
        </select>
      </label>

      <div class="channel-delay">
        <div>
          <strong>{delay ? `Atraso de ${delay.ms} ms` : 'Atraso não medido'}</strong>
          <span class="hint">
            {isMeasuring ? 'Faça silêncio até os bipes acabarem.' : delay ? `com ${delay.outputName}, medido ${ago(delay.measuredAt)}` : 'Medir deixa a pontuação no tempo certo.'}
          </span>
        </div>
        <button type="button" class="button small" disabled={calibrating !== null || isLost} onClick={() => void run(() => api.post(`${url}/calibration`), `Atraso de ${microphone.name} medido`)}>
          {isMeasuring ? 'Ouvindo os bipes…' : delay ? 'Medir de novo' : 'Medir'}
        </button>
        {isMeasuring && <span class="channel-progress" />}
      </div>

      <Switch
        label="Voz nas caixas"
        hint={
          microphone.monitor && microphone.latencyMs !== null && outputDelay !== undefined
            ? `A voz sai ${Math.round(microphone.latencyMs + outputDelay)} ms depois de cantada.`
            : 'Para quem não tem mesa de som nem caixa com entrada de microfone.'
        }
        checked={microphone.monitor}
        onChange={(monitor) => void change({ monitor })}
      />
      {microphone.monitor && (
        <label class="field">
          <span>Volume da voz: {volume}%</span>
          <Slider label={`Volume de ${microphone.name}`} value={volume} text={`${volume}%`} onInput={setVolume} />
        </label>
      )}
      {children}
    </section>
  );
}
