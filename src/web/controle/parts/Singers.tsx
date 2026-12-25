import { useState } from 'preact/hooks';
import { Check, Plus } from 'lucide-preact';
import { api } from '@/api';
import type { DuetKind, Participant, SingingMode } from '@/protocol';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { Avatar } from '@/ui/visuals';
import { arrange, chooseDuet, type Lineup } from '@/lineup';

const MODES: Record<SingingMode, { label: string; hint: string }> = {
  solo: { label: 'Sozinho', hint: '' },
  duet: { label: 'Dueto', hint: 'Cantam juntos; cada um tem a sua nota e há uma nota da dupla.' },
  duel: { label: 'Duelo', hint: 'Os dois cantam a mesma melodia e a maior nota vence.' },
  group: { label: 'Grupo', hint: 'Todos no mesmo microfone, com uma nota só para o grupo.' },
};

const DUETS: Record<DuetKind, { label: string; hint: string }> = {
  together: { label: 'Juntos', hint: 'As duas vozes seguem a mesma melodia do começo ao fim.' },
  alternating: { label: 'Revezando', hint: 'Uma voz de cada vez, frase por frase.' },
  parts: { label: 'Cada um a sua parte', hint: 'Seguem as duas vozes escritas na música.' },
};

interface SingerPickerProps {
  lineup: Lineup;
  parts: number;
  onChange: (lineup: Lineup) => void;
}

export function SingerPicker({ lineup, parts, onChange }: SingerPickerProps) {
  const participants = realtime.topic('participants').value ?? [];
  const [adding, setAdding] = useState(false);
  const toggle = (id: number) => {
    const people = lineup.people.includes(id) ? lineup.people.filter((p) => p !== id) : [...lineup.people, id];
    onChange(arrange(people, lineup, parts));
  };

  const setMode = (mode: SingingMode) => onChange({ ...lineup, mode, duet: mode === 'duet' ? chooseDuet(lineup.duet, parts) : null });

  return (
    <div class="singer-picker">
      <h3>Quem vai cantar?</h3>
      <ul class="people-chips">
        {participants.map((person) => {
          const order = lineup.people.indexOf(person.id);
          return (
            <li key={person.id}>
              <button type="button" class="person-chip" aria-pressed={order >= 0} onClick={() => toggle(person.id)}>
                <span class="chip-avatar">
                  <Avatar person={person} size={52} />
                  {order >= 0 && (
                    <span class="chip-check">
                      <Check size={14} strokeWidth={3} />
                    </span>
                  )}
                </span>
                <span class="ellipsis">{person.name}</span>
              </button>
            </li>
          );
        })}
        {!adding && (
          <li>
            <button type="button" class="person-chip" onClick={() => setAdding(true)}>
              <span class="chip-add">
                <Plus size={24} />
              </span>
              <span>Novo</span>
            </button>
          </li>
        )}
      </ul>
      {adding && (
        <NewPerson
          onDone={(person) => {
            setAdding(false);
            if (person) {
              onChange(arrange([...lineup.people, person.id], lineup, parts));
            }
          }}
        />
      )}
      {lineup.people.length === 2 && (
        <div class="mode-choice">
          <Choice options={(['duet', 'duel', 'group'] as const).map((m) => ({ value: m, ...MODES[m] }))} value={lineup.mode} onChange={setMode} label="Como vão cantar" />
          {lineup.mode === 'duet' && (
            <Choice
              label="Tipo de dueto"
              options={(['together', 'alternating', ...(parts > 1 ? (['parts'] as const) : [])] as DuetKind[]).map((d) => ({ value: d, ...DUETS[d] }))}
              value={lineup.duet ?? 'together'}
              onChange={(duet) => onChange({ ...lineup, duet })}
            />
          )}
        </div>
      )}
      {lineup.mode === 'group' && lineup.people.length > 2 && <p class="hint">{MODES.group.hint}</p>}
    </div>
  );
}

interface MicrophonePickerProps {
  lineup: Lineup;
  chosen: Record<number, string | null>;
  onChange: (change: Record<number, string | null>) => void;
}

/** Com qual microfone cada um canta. Só aparece quando há mais de um para escolher. */
export function MicrophonePicker({ lineup, chosen, onChange }: MicrophonePickerProps) {
  const microphones = realtime.topic('microphones').value?.microphones ?? [];
  const everyone = realtime.topic('participants').value ?? [];
  const people = lineup.people.map((id) => everyone.find((p) => p.id === id)).filter((p) => p !== undefined);
  if (microphones.length < 2 || people.length === 0) {
    return null;
  }

  // Um grupo canta todo no mesmo microfone.
  const rows = lineup.mode === 'group' ? [people] : people.map((person) => [person]);
  return (
    <div class="microphone-picker">
      <h3>Com qual microfone?</h3>
      {rows.map((row) => {
        const own = microphones.find((m) => row.some((p) => p.id === m.participantId));
        const name = row.length > 1 ? 'o grupo' : row[0]!.name;
        return (
          <label key={row[0]!.id}>
            <span class="microphone-people">
              {row.slice(0, 4).map((person) => (
                <Avatar key={person.id} person={person} size={32} />
              ))}
            </span>
            {row.length === 1 && <span class="ellipsis">{name}</span>}
            <select
              class="select"
              aria-label={`Microfone para ${name}`}
              value={chosen[row[0]!.id] ?? ''}
              onChange={(event) => {
                const value = event.currentTarget.value || null;
                onChange(Object.fromEntries(row.map((p) => [p.id, value])));
              }}
            >
              <option value="">{own ? `O de sempre: ${own.name}` : 'O que estiver livre'}</option>
              {microphones.map((m) => (
                <option key={m.id} value={m.id}>
                  {m.name}
                  {m.state === 'missing' || m.state === 'failed' ? ' (desligado)' : ''}
                </option>
              ))}
            </select>
          </label>
        );
      })}
    </div>
  );
}

interface ChoiceProps<T extends string> {
  label: string;
  value: T;
  options: { value: T; label: string; hint: string }[];
  onChange: (value: T) => void;
}

function Choice<T extends string>({ label, value, options, onChange }: ChoiceProps<T>) {
  return (
    <div class="choice">
      <div class="segmented" role="group" aria-label={label}>
        {options.map((option) => (
          <button key={option.value} type="button" aria-pressed={option.value === value} onClick={() => onChange(option.value)}>
            {option.label}
          </button>
        ))}
      </div>
      <p class="hint">{options.find((o) => o.value === value)?.hint}</p>
    </div>
  );
}

/** Cadastro rápido: só o nome. Cor e foto ficam para a tela de cantores. */
export function NewPerson({ onDone }: { onDone: (person: Participant | null) => void }) {
  const [name, setName] = useState('');
  const save = () =>
    run(async () => {
      onDone(await api.post<Participant>('/api/participants', { name }));
    });
  return (
    <form
      class="new-person"
      onSubmit={(event) => {
        event.preventDefault();
        void save();
      }}
    >
      <input class="input" autofocus maxLength={32} placeholder="Nome de quem vai cantar" aria-label="Nome" value={name} onInput={(event) => setName(event.currentTarget.value)} />
      <button type="submit" class="button primary" disabled={!name.trim()}>
        Cadastrar
      </button>
      <button type="button" class="button quiet" onClick={() => onDone(null)}>
        Cancelar
      </button>
    </form>
  );
}
