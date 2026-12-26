import type { ComponentChildren } from 'preact';
import { api } from '../api';
import { ago, count } from '../format';
import { decibels, MOST_TONE } from '../mixer';
import type { Microphone, NoiseReduction } from '../protocol';
import { realtime } from '../realtime';
import { Dial, run, Segmented, Slider, Switch } from './controls';
import { useLive } from './live';
import { Ladder, LevelVerdict, Tuner, useMeter } from './meters';

const SCALE = [0, -6, -12, -24, -36, -48, -60];

const NOISE: readonly { value: NoiseReduction; label: string }[] = [
  { value: 'off', label: 'Não' },
  { value: 'light', label: 'Leve' },
  { value: 'strong', label: 'Forte' },
];

const isLost = (microphone: Microphone) => microphone.state === 'missing' || microphone.state === 'failed';

const patch = (microphone: Microphone, values: Partial<Microphone>) => run(() => api.patch(`/api/microphones/${microphone.id}`, values));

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
  const people = realtime.topic('participants').value ?? [];
  return (
    <ChannelStrip microphone={microphone} actions={actions}>
      <label class="field">
        <span>De quem é</span>
        <select class="select" value={microphone.participantId ?? ''} onChange={(event) => void patch(microphone, { participantId: event.currentTarget.value ? Number(event.currentTarget.value) : null })}>
          <option value="">De quem estiver na vez</option>
          {people.map((person) => (
            <option key={person.id} value={person.id}>
              {person.name}
            </option>
          ))}
        </select>
      </label>
      <ChannelDelay microphone={microphone} calibrating={calibrating} />
      <VoiceInSpeakers microphone={microphone} />
      {children}
    </ChannelStrip>
  );
}

/** O começo de toda tira: o nome, o que há de errado e a passagem de som. */
export function ChannelStrip({ microphone, actions, children }: { microphone: Microphone; actions?: ComponentChildren; children?: ComponentChildren }) {
  const [gain, setGain] = useLive(microphone.gainDb, (gainDb) => patch(microphone, { gainDb }));
  return (
    <section class="module channel" aria-label={microphone.name}>
      <header>
        <Light microphone={microphone} />
        <input class="inline-input" aria-label="Nome do microfone" maxLength={40} value={microphone.name} onChange={(event) => void patch(microphone, { name: event.currentTarget.value })} />
        {actions}
      </header>

      {microphone.problem && <p class={isLost(microphone) ? 'notice bad' : 'notice'}>{microphone.problem}</p>}

      {!isLost(microphone) && (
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
      {children}
    </section>
  );
}

export function Light({ microphone }: { microphone: Microphone }) {
  return <span class={isLost(microphone) ? 'led bad' : microphone.state === 'listening' ? (microphone.problem ? 'led warn' : 'led on') : 'led'} />;
}

/** Quanto o som demora da caixa até este microfone, medido com bipes. */
export function ChannelDelay({ microphone, calibrating }: { microphone: Microphone; calibrating: string | null }) {
  const isMeasuring = calibrating === microphone.id;
  const { delay } = microphone;
  return (
    <div class="channel-delay">
      <div>
        <strong>{delay ? `Atraso de ${delay.ms} ms` : 'Atraso não medido'}</strong>
        <span class="hint">
          {isMeasuring ? 'Faça silêncio até os bipes acabarem.' : delay ? `com ${delay.outputName}, medido ${ago(delay.measuredAt)}` : 'Medir deixa a pontuação no tempo certo.'}
        </span>
      </div>
      <button
        type="button"
        class="button small"
        disabled={calibrating !== null || isLost(microphone)}
        onClick={() => void run(() => api.post(`/api/microphones/${microphone.id}/calibration`), `Atraso de ${microphone.name} medido`)}
      >
        {isMeasuring ? 'Ouvindo os bipes…' : delay ? 'Medir de novo' : 'Medir'}
      </button>
      {isMeasuring && <span class="channel-progress" />}
    </div>
  );
}

/** A voz que o computador devolve às caixas, com o volume e o som dela. */
export function VoiceInSpeakers({ microphone }: { microphone: Microphone }) {
  const [volume, setVolume] = useLive(microphone.volume, (value) => patch(microphone, { volume: value }));
  const outputDelay = realtime.topic('sound').value?.latencyMs;
  return (
    <>
      <Switch
        label="Voz nas caixas"
        hint={
          microphone.monitor && microphone.latencyMs !== null && outputDelay !== undefined
            ? `A voz sai ${Math.round(microphone.latencyMs + outputDelay)} ms depois de cantada.`
            : 'Para quem não tem mesa de som nem caixa com entrada de microfone.'
        }
        checked={microphone.monitor}
        onChange={(monitor) => void patch(microphone, { monitor })}
      />
      {microphone.monitor && (
        <>
          <Howl id={microphone.id} />
          <label class="field">
            <span>Volume da voz: {volume}%</span>
            <Slider label={`Volume de ${microphone.name}`} value={volume} text={`${volume}%`} onInput={setVolume} />
          </label>
          <VoiceSound microphone={microphone} />
        </>
      )}
    </>
  );
}

/** O que a proteção contra microfonia está fazendo nesta voz. */
function Howl({ id }: { id: string }) {
  const meter = useMeter(id);
  if (!meter || (meter.cuts === 0 && meter.loweredDb === 0)) {
    return null;
  }

  const actions = [meter.cuts > 0 && `cortada em ${count(meter.cuts, 'frequência', 'frequências')}`, meter.loweredDb >= 1 && `voz ${Math.round(meter.loweredDb)} dB mais baixa`];
  return (
    <p class="readout-line howl">
      <span class="led warn" />
      <span>Microfonia: {actions.filter(Boolean).join(', ') || 'passando'}</span>
    </p>
  );
}

/** Tom, ruído e eco só desta voz. Fica recolhido: na festa, o que se mexe é o volume. */
function VoiceSound({ microphone }: { microphone: Microphone }) {
  const [bass, setBass] = useLive(microphone.bass, (value) => patch(microphone, { bass: value }));
  const [mid, setMid] = useLive(microphone.mid, (value) => patch(microphone, { mid: value }));
  const [treble, setTreble] = useLive(microphone.treble, (value) => patch(microphone, { treble: value }));
  const [effects, setEffects] = useLive(microphone.effects, (value) => patch(microphone, { effects: value }));
  const tones = [
    { label: 'Graves', value: bass, set: setBass },
    { label: 'Médios', value: mid, set: setMid },
    { label: 'Agudos', value: treble, set: setTreble },
  ];
  return (
    <details class="folded">
      <summary>Tom, ruído e eco desta voz</summary>
      {tones.map(({ label, value, set }) => (
        <Dial key={label} label={label} min={-MOST_TONE} max={MOST_TONE} value={value} text={decibels(value)} spoken={`${value} decibéis`} onInput={set} />
      ))}
      <Dial label="Eco e reverb" hint="quanto desta voz vai para o lugar escolhido" value={effects} text={`${effects}%`} onInput={setEffects} />
      <div class="field">
        <span>Redução de ruído</span>
        <Segmented label={`Redução de ruído de ${microphone.name}`} value={microphone.noise} options={NOISE} onChange={(noise) => void patch(microphone, { noise })} />
        <small>Abaixa o microfone aos poucos enquanto ninguém canta nele.</small>
      </div>
    </details>
  );
}
