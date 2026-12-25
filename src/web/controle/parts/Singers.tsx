import { useState } from 'preact/hooks';
import { Check, Plus } from 'lucide-preact';
import { api } from '@/api';
import type { DuetKind, Participant, SingingMode } from '@/protocol';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { Avatar } from '@/ui/visuals';
import { arrange, chooseKind, type Lineup } from '@/lineup';

const MODES: Record<SingingMode, { label: string; hint: string }> = {
  solo: { label: 'Sozinho', hint: '' },
  duet: { label: 'Dueto', hint: 'Cantam juntos; cada um tem a sua nota e há uma nota da dupla.' },
  duel: { label: 'Duelo', hint: 'Cada um por si, na mesma música: a maior nota vence.' },
  group: { label: 'Grupo', hint: 'Todos no mesmo microfone, com uma nota só para o grupo.' },
};

const DUETS: Record<Exclude<DuetKind, 'turns'>, { label: string; hint: string }> = {
  together: { label: 'Juntos', hint: 'As duas vozes seguem a mesma melodia do começo ao fim.' },
  alternating: { label: 'Revezando', hint: 'Uma voz de cada vez, frase por frase.' },
  parts: { label: 'Cada um a sua parte', hint: 'Seguem as duas vozes escritas na música.' },
};

const DUELS = [
  { value: 'same', label: 'Ao mesmo tempo', hint: 'Cada um no seu microfone. Havendo só um, cantam um de cada vez.' },
  { value: 'turns', label: 'Um de cada vez', hint: 'A música toca duas vezes, e cada um a canta inteira.' },
] as const;

interface SingerPickerProps {
  lineup: Lineup;
  parts: number;
  onChange: (lineup: Lineup) => void;
}

/** Todos os cadastrados, para tocar em quem entra. Quem ainda não está no cadastro entra por aqui mesmo. */
export function PeopleChips({ chosen, onChange }: { chosen: readonly number[]; onChange: (people: number[]) => void }) {
  const participants = realtime.topic('participants').value ?? [];
  const [adding, setAdding] = useState(false);
  return (
    <>
      <ul class="people-chips">
        {participants.map((person) => {
          const isChosen = chosen.includes(person.id);
          return (
            <li key={person.id}>
              <button type="button" class="person-chip" aria-pressed={isChosen} onClick={() => onChange(isChosen ? chosen.filter((id) => id !== person.id) : [...chosen, person.id])}>
                <span class="chip-avatar">
                  <Avatar person={person} size={52} />
                  {isChosen && (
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
              onChange([...chosen, person.id]);
            }
          }}
        />
      )}
    </>
  );
}

export function SingerPicker({ lineup, parts, onChange }: SingerPickerProps) {
  const setMode = (mode: SingingMode) => onChange({ ...lineup, mode, duet: chooseKind(mode, lineup.duet, parts) });

  return (
    <div class="singer-picker">
      <h3>Quem vai cantar?</h3>
      <PeopleChips chosen={lineup.people} onChange={(people) => onChange(arrange(people, lineup, parts))} />
      {lineup.people.length === 2 && (
        <div class="mode-choice">
          <Choice options={(['duet', 'duel', 'group'] as const).map((m) => ({ value: m, ...MODES[m] }))} value={lineup.mode} onChange={setMode} label="Como vão cantar" />
          {lineup.mode === 'duet' && (
            <Choice
              label="Tipo de dueto"
              options={(['together', 'alternating', ...(parts > 1 ? (['parts'] as const) : [])] as const).map((d) => ({ value: d, ...DUETS[d] }))}
              value={lineup.duet && lineup.duet !== 'turns' ? lineup.duet : 'together'}
              onChange={(duet) => onChange({ ...lineup, duet })}
            />
          )}
          {lineup.mode === 'duel' && <Choice label="Tipo de duelo" options={DUELS} value={lineup.duet === 'turns' ? 'turns' : 'same'} onChange={(duel) => onChange({ ...lineup, duet: duel === 'turns' ? 'turns' : null })} />}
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
  options: readonly { value: T; label: string; hint: string }[];
  onChange: (value: T) => void;
}

/** Opções lado a lado, com a explicação da escolhida embaixo. */
export function Choice<T extends string>({ label, value, options, onChange }: ChoiceProps<T>) {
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
