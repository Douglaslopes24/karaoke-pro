import { useState } from 'preact/hooks';
import { Check, Plus } from 'lucide-preact';
import { api } from '@/api';
import type { DuetKind, Participant, SingingMode } from '@/protocol';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { Avatar } from '@/ui/visuals';
import { arrange, chooseDuet, type Lineup } from '../lineup';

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
