import { useEffect, useState } from 'preact/hooks';
import { RotateCcw } from 'lucide-preact';
import { api } from '../api';
import { names } from '../format';
import type { ScoringSettings, StageSettings } from '../protocol';
import { realtime } from '../realtime';
import { FACTORY, LEVELS, levelOf, MEANINGS, sharesOf, WEIGHTS } from '../score';
import { run, Segmented, Slider, Switch } from './controls';
import { useLive } from './live';
import { Module } from './module';

type Save<T> = (change: Partial<T>) => Promise<unknown>;

/** Uma seção das configurações: a mudança aparece na hora, e volta atrás se o servidor não aceitar. */
export function useSettings<T extends object>(section: string): readonly [T | null, Save<T>] {
  const [settings, setSettings] = useState<T | null>(null);
  const load = () => run(async () => setSettings(await api.get<T>(`/api/settings/${section}`)));
  useEffect(() => void load(), [section]);
  const save = async (change: Partial<T>) => {
    setSettings((now) => now && { ...now, ...change });
    if (!(await run(async () => setSettings(await api.patch<T>(`/api/settings/${section}`, change))))) {
      await load();
    }
  };
  return [settings, save];
}

/** Tudo o que se ajusta na pontuação, igual no painel do PC e no tablet de quem opera. */
export function ScoringModules() {
  const [settings, save] = useSettings<ScoringSettings>('scoring');
  return settings ? (
    <div class="modules">
      <Module label="Durante a festa">
        <Switch label="Dar nota a quem canta" hint="Só nas músicas que têm a melodia escrita." checked={settings.enabled} onChange={(enabled) => void save({ enabled })} />
        <Switch label="Melodia na televisão" hint="As notas a cantar, com a voz de cada um por cima." checked={settings.showNotes} disabled={!settings.enabled} onChange={(showNotes) => void save({ showNotes })} />
        <Switch
          label="Nota durante a música"
          hint="Desligada, o número só aparece no fim: mais suspense."
          checked={settings.showLiveScore}
          disabled={!settings.enabled}
          onChange={(showLiveScore) => void save({ showLiveScore })}
        />
        <ResultTime />
      </Module>
      <RunningCompetitions />
      <Strictness settings={settings} save={save} />
      <Weights settings={settings} save={save} />
    </div>
  ) : null;
}

/** Mudar a régua no meio de uma competição é injusto com quem já cantou: melhor saber antes. */
function RunningCompetitions() {
  const running = realtime.topic('scoreboard').value?.competitions.filter((c) => c.endedAt === null) ?? [];
  return running.length > 0 ? (
    <p class="notice">
      {names(running.map((c) => c.name))} {running.length > 1 ? 'estão valendo' : 'está valendo'}. Mudar a exigência ou os pesos agora vale só para quem ainda vai cantar.
    </p>
  ) : null;
}

const TIMES = [
  { value: '0', label: 'Não' },
  { value: '10', label: '10 s' },
  { value: '18', label: '18 s' },
  { value: '30', label: '30 s' },
  { value: '60', label: '1 min' },
] as const;

/** Por quanto tempo o cartaz com a nota fica na televisão antes da próxima música. */
export function ResultTime() {
  const [settings, save] = useSettings<StageSettings>('stage');
  return settings ? (
    <div class="field">
      <span>Resultado na televisão</span>
      <Segmented
        label="Resultado na televisão"
        value={TIMES.find((t) => Number(t.value) === settings.resultsSeconds)?.value ?? null}
        options={TIMES}
        onChange={(value) => void save({ resultsSeconds: Number(value) })}
      />
    </div>
  ) : null;
}

function Strictness({ settings, save }: { settings: ScoringSettings; save: Save<ScoringSettings> }) {
  const [pitch, setPitch] = useLive(settings.pitchTolerance, (pitchTolerance) => save({ pitchTolerance }));
  const [rhythm, setRhythm] = useLive(settings.rhythmTolerance, (rhythmTolerance) => save({ rhythmTolerance }));
  const level = levelOf({ pitchTolerance: pitch, rhythmTolerance: rhythm });
  return (
    <Module label="Exigência">
      <Segmented
        label="Exigência"
        value={level}
        options={LEVELS}
        onChange={(value) => {
          const { pitchTolerance, rhythmTolerance } = LEVELS.find((l) => l.value === value)!;
          void save({ pitchTolerance, rhythmTolerance });
        }}
      />
      <div class="dial">
        <span>
          Folga no tom <small>centésimos de semitom</small>
        </span>
        <b>{pitch}</b>
        <Slider label="Folga no tom" min={10} max={80} step={5} value={pitch} text={`${pitch} centésimos de semitom`} onInput={setPitch} />
      </div>
      <div class="dial">
        <span>
          Folga na hora <small>milissegundos</small>
        </span>
        <b>{rhythm}</b>
        <Slider label="Folga na hora" min={30} max={250} step={10} value={rhythm} text={`${rhythm} milissegundos`} onInput={setRhythm} />
      </div>
      <p class="hint">Dentro da folga vale tudo; além dela, vai valendo menos. Notas já dadas não mudam.</p>
    </Module>
  );
}

function Weights({ settings, save }: { settings: ScoringSettings; save: Save<ScoringSettings> }) {
  const shares = sharesOf(settings);
  const isFactory = WEIGHTS.every(({ field }) => settings[field] === FACTORY[field]);
  return (
    <Module label="O que pesa na nota">
      {WEIGHTS.map(({ field, criterion, label }) => (
        <Weight key={field} label={label} meaning={MEANINGS[criterion]} value={settings[field]} share={shares[field]} send={(value) => save({ [field]: value })} />
      ))}
      <button type="button" class="button small" disabled={isFactory} onClick={() => void save(FACTORY)}>
        <RotateCcw size={16} /> Voltar aos pesos de fábrica
      </button>
    </Module>
  );
}

interface WeightProps {
  label: string;
  meaning: string;
  value: number;
  share: number;
  send: (value: number) => Promise<unknown>;
}

function Weight({ label, meaning, value, share, send }: WeightProps) {
  const [weight, setWeight] = useLive(value, send);
  return (
    <div class="dial">
      <span>
        {label} <small>{meaning}</small>
      </span>
      <b>{share}%</b>
      <Slider label={`Peso: ${label}`} step={5} value={weight} text={`${share}% da nota`} onInput={setWeight} />
    </div>
  );
}
