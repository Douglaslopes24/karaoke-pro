import type { ComponentChildren } from 'preact';
import { useEffect, useRef } from 'preact/hooks';
import { api } from '../api';
import { height, lit } from '../microphones';
import { BANDS, CURVES, curveOf, decibels, MOST_TONE, OUTPUT_VERDICTS, OutputCheck, placeOf, PLACES, type Room, TRAIL_SECONDS, trailOf, WORD_SECONDS } from '../mixer';
import type { Microphone, Mix } from '../protocol';
import { realtime } from '../realtime';
import { Dial, run, Segmented, Slider, Switch } from './controls';
import { useLive } from './live';
import { Module } from './module';

const save = (change: Partial<Mix>) => run(() => api.patch('/api/settings/mix', change));

const LIGHTS = 40;
const PEAK_STAYS = 1300;
/** A faixa da proteção fica cheia aqui, em decibéis. */
const MOST_HELD = 12;

/** O que sai nas caixas agora. A faixa de baixo cresce quando a proteção contra distorção trabalha. */
export function OutputLevel() {
  const level = realtime.topic('output-level').value;
  const peak = useRef({ db: -Infinity, at: 0 });
  const check = useRef(new OutputCheck());
  useEffect(() => {
    realtime.topic('output-level');
    return () => realtime.drop('output-level');
  }, []);

  const now = performance.now();
  if (level) {
    check.current.add(level, now);
    if (level.peakDb >= peak.current.db || now - peak.current.at > PEAK_STAYS) {
      peak.current = { db: level.peakDb, at: now };
    }
  }

  const verdict = check.current.verdict(now);
  return (
    <div class="output-level">
      <div
        class="lights output-lights"
        role="meter"
        aria-label="Som nas caixas"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={level ? Math.round(height(level.peakDb) * 100) : 0}
        style={{ '--count': LIGHTS, '--level': level ? lit(level.peakDb, LIGHTS) : 0, '--peak': level ? lit(peak.current.db, LIGHTS) : 0 }}
      >
        <i />
        <b />
      </div>
      <span class="output-held">
        <i style={{ transform: `scaleX(${level ? Math.min(1, level.heldDb / MOST_HELD) : 0})` }} />
      </span>
      <p class={`verdict ${verdict === 'held' ? 'loud' : verdict}`}>{OUTPUT_VERDICTS[verdict]}</p>
    </div>
  );
}

/** Os volumes que se mexem durante a festa: a música e cada voz que sai pelo computador. */
export function Volumes({ children }: { children?: ComponentChildren }) {
  const sound = realtime.topic('sound').value;
  const voices = realtime.topic('microphones').value?.microphones.filter((m) => m.monitor) ?? [];
  const [music, setMusic] = useLive(sound?.musicVolume ?? 0, (value) => run(() => api.put('/api/sound/volume', { music: value })));
  const [guide, setGuide] = useLive(sound?.guideVolume ?? 0, (value) => run(() => api.put('/api/sound/volume', { guide: value })));
  return (
    <Module label="Volumes">
      <Dial label="Música" value={music} text={`${music}%`} onInput={setMusic} />
      {voices.map((microphone) => (
        <VoiceVolume key={microphone.id} microphone={microphone} />
      ))}
      <Dial label="Melodia guia" hint="só nos arquivos MIDI e KAR" value={guide} text={`${guide}%`} onInput={setGuide} />
      {children}
    </Module>
  );
}

function VoiceVolume({ microphone }: { microphone: Microphone }) {
  const [volume, setVolume] = useLive(microphone.volume, (value) => run(() => api.patch(`/api/microphones/${microphone.id}`, { volume: value })));
  return <Dial label={microphone.name} hint="voz nas caixas" value={volume} text={`${volume}%`} onInput={setVolume} />;
}

/** Graves, agudos e as sete faixas do equalizador da música. */
export function MusicTone() {
  const mix = realtime.topic('sound').value?.mix;
  const [bass, setBass] = useLive(mix?.bass ?? 0, (value) => save({ bass: value }));
  const [treble, setTreble] = useLive(mix?.treble ?? 0, (value) => save({ treble: value }));
  const [bands, setBands] = useLive<number[]>(mix?.equalizer ?? [], (equalizer) => save({ equalizer }));
  if (!mix) {
    return null;
  }

  return (
    <Module label="Tom da música">
      <Dial label="Graves" min={-MOST_TONE} max={MOST_TONE} value={bass} text={decibels(bass)} spoken={`${bass} decibéis`} onInput={setBass} />
      <Dial label="Agudos" min={-MOST_TONE} max={MOST_TONE} value={treble} text={decibels(treble)} spoken={`${treble} decibéis`} onInput={setTreble} />
      <div class="equalizer" role="group" aria-label="Equalizador">
        {BANDS.map((name, i) => (
          <label key={name} class="fader">
            <b>{signed(bands[i]!)}</b>
            <span>
              <Slider
                label={`Faixa de ${name}`}
                min={-MOST_TONE}
                max={MOST_TONE}
                value={bands[i]!}
                text={`${bands[i]} decibéis`}
                onInput={(value) => setBands(bands.map((db, other) => (other === i ? value : db)))}
              />
            </span>
            <small>{name.replace(' Hz', '').replace(' kHz', 'k')}</small>
          </label>
        ))}
      </div>
      <Segmented label="Curva pronta" value={curveOf(bands)} options={CURVES} onChange={(value) => setBands([...CURVES.find((curve) => curve.value === value)!.equalizer])} />
    </Module>
  );
}

/** Sem a unidade: em cima de sete colunas estreitas ela só atrapalha. */
const signed = (db: number) => decibels(db).replace(' dB', '');

/** O lugar em que as vozes das caixas parecem estar, com o ajuste fino e o corte da microfonia. */
export function VoicePlace({ onMicrophones }: { onMicrophones: () => void }) {
  const mix = realtime.topic('sound').value?.mix;
  const hasVoices = realtime.topic('microphones').value?.microphones.some((m) => m.monitor);
  if (!mix) {
    return null;
  }

  return (
    <Module label="Lugar das vozes">
      {!hasVoices && (
        <p class="hint">
          Nenhuma voz sai pelo computador agora. Para ouvir estes efeitos, ligue “Voz nas caixas” em{' '}
          <button type="button" class="text-link" onClick={onMicrophones}>
            Microfones
          </button>
          .
        </p>
      )}
      <PlacePicker />
      <FineTuning mix={mix} />
      <Switch
        label="Cortar a microfonia"
        hint="Reconhece o apito e tira só ele da voz nas caixas. Se voltar sempre, abaixa a voz."
        checked={mix.cutsHowl}
        onChange={(cutsHowl) => void save({ cutsHowl })}
      />
    </Module>
  );
}

/** Lugares prontos. Cada um mostra o que sobra de uma palavra curta dita nele. */
export function PlacePicker() {
  const mix = realtime.topic('sound').value?.mix;
  if (!mix) {
    return null;
  }

  const current = placeOf(mix);
  return (
    <div class="places-sound" role="group" aria-label="Lugar das vozes">
      {PLACES.map(({ value, label, room }) => (
        <button key={value} type="button" aria-pressed={value === current} onClick={() => void save(room)}>
          <TrailDrawing room={{ ...mix, ...room }} />
          <span>{label}</span>
        </button>
      ))}
    </div>
  );
}

function FineTuning({ mix }: { mix: Mix }) {
  const [echo, setEcho] = useLive(mix.echo, (value) => save({ echo: value }));
  const [echoMs, setEchoMs] = useLive(mix.echoMs, (value) => save({ echoMs: value }));
  const [echoRepeats, setEchoRepeats] = useLive(mix.echoRepeats, (value) => save({ echoRepeats: value }));
  const [reverb, setReverb] = useLive(mix.reverb, (value) => save({ reverb: value }));
  const [reverbSeconds, setReverbSeconds] = useLive(mix.reverbSeconds, (value) => save({ reverbSeconds: value }));
  return (
    <details class="folded">
      <summary>Ajuste fino</summary>
      <TrailDrawing room={{ echo, echoMs, echoRepeats, reverb, reverbSeconds }} hasScale />
      <Dial label="Eco" hint={<i class="mark-echo">as repetições da voz</i>} value={echo} text={`${echo}%`} onInput={setEcho} />
      <Dial label="Intervalo do eco" min={80} max={600} step={10} disabled={echo === 0} value={echoMs} text={`${echoMs} ms`} spoken={`${echoMs} milissegundos`} onInput={setEchoMs} />
      <Dial label="Repetições" hint="quanto sobra de uma para a outra" max={80} disabled={echo === 0} value={echoRepeats} text={`${echoRepeats}%`} onInput={setEchoRepeats} />
      <Dial label="Reverb" hint={<i class="mark-reverb">o som do lugar</i>} value={reverb} text={`${reverb}%`} onInput={setReverb} />
      <Dial
        label="Tamanho do lugar"
        min={0.4}
        max={5}
        step={0.1}
        disabled={reverb === 0}
        value={reverbSeconds}
        text={`${reverbSeconds.toLocaleString('pt-BR')} s`}
        spoken={`${reverbSeconds.toLocaleString('pt-BR')} segundos`}
        onInput={setReverbSeconds}
      />
    </details>
  );
}

const WIDTH = 240;
const HEIGHT = 60;
const BAR = 5;

/** Uma palavra curta e o que sobra dela: as repetições em barras, o lugar em volta como uma sombra que cai. */
function TrailDrawing({ room, hasScale = false }: { room: Room; hasScale?: boolean }) {
  const { repeats, tail } = trailOf(room);
  const x = (seconds: number) => (seconds / TRAIL_SECONDS) * WIDTH;
  return (
    <div class={hasScale ? 'trail scaled' : 'trail'} aria-hidden="true">
      <svg viewBox={`0 0 ${WIDTH} ${HEIGHT}`} preserveAspectRatio="none">
        {tail && <path class="trail-reverb" d={`M${x(WORD_SECONDS)} ${HEIGHT}V${HEIGHT * (1 - tail.height)}L${x(tail.end)} ${HEIGHT}Z`} />}
        <rect class="trail-voice" width={x(WORD_SECONDS)} height={HEIGHT} />
        {repeats.map(({ at, height: tall }) => (
          <rect key={at} class="trail-echo" x={x(at)} y={HEIGHT * (1 - tall)} width={BAR} height={HEIGHT * tall} />
        ))}
      </svg>
      {hasScale && (
        <ol>
          <li>voz</li>
          {[0.5, 1, 1.5, 2].map((seconds) => (
            <li key={seconds} style={{ left: `${(seconds / TRAIL_SECONDS) * 100}%` }}>
              {seconds.toLocaleString('pt-BR')} s
            </li>
          ))}
        </ol>
      )}
    </div>
  );
}
