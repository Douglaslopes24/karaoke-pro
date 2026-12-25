import { useState } from 'preact/hooks';
import { Camera, Check, Plus, Trash2 } from 'lucide-preact';
import { api, ApiError } from '@/api';
import { points } from '@/format';
import { useFresh } from '@/fresh';
import type { Participant, Ranking } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator, session } from '@/session';
import { confirm, run, Sheet } from '@/ui/controls';
import { Avatar, inkGradient } from '@/ui/visuals';
import { shrinkPhoto } from '../photo';

const COLORS = ['Pôr do sol', 'Limão', 'Rosa', 'Mar', 'Brasa', 'Areia', 'Menta', 'Céu'];

export function PeoplePage() {
  const people = realtime.topic('participants').value;
  const { data: ranking } = useFresh<Ranking>('/api/ranking?period=all&by=best', realtime.topic('scoreboard').value?.version);
  const [isAdding, setAdding] = useState(false);

  return (
    <>
      <header class="page-title">
        <h1>Cantores</h1>
        <button type="button" class="button primary" onClick={() => setAdding(true)}>
          <Plus size={20} /> Cadastrar
        </button>
      </header>
      {people?.length === 0 && (
        <div class="empty">
          <h2>Quem canta hoje?</h2>
          <p>Cadastre cada pessoa uma vez. A fila, as notas e os recordes ficam no nome dela.</p>
        </div>
      )}
      <ul class="people-grid">
        {people?.map((person) => {
          const best = ranking?.singers.find((s) => s.participant.id === person.id)?.best;
          return (
            <li key={person.id}>
              <button type="button" class="person-card" onClick={() => navigate(`/cantores/${person.id}`)}>
                <Avatar person={person} size={96} />
                <strong class="ellipsis">{person.name}</strong>
                <span class="hint">{best !== undefined ? `maior nota ${points(best)}` : 'sem nota ainda'}</span>
              </button>
            </li>
          );
        })}
      </ul>
      {isAdding && <PersonSheet person={null} onClose={() => setAdding(false)} />}
    </>
  );
}

/** Cadastro de alguém, novo ou já conhecido. */
export function PersonSheet({ person, onClose }: { person: Participant | null; onClose: () => void }) {
  const canEdit = !person || isOperator.value || person.createdBy === session.value?.device?.id;
  const [name, setName] = useState(person?.name ?? '');
  const [color, setColor] = useState<number | null>(person?.color ?? null);
  const [photo, setPhoto] = useState<{ blob: Blob; url: string } | null>(null);
  const [busy, setBusy] = useState(false);

  const choose = (file: File | undefined) =>
    file &&
    run(async () => {
      try {
        const blob = await shrinkPhoto(file);
        setPhoto({ blob, url: URL.createObjectURL(blob) });
      } catch {
        throw new ApiError(0, 'foto', 'Não deu para abrir essa imagem. Tente outra foto.');
      }
    });

  const save = async () => {
    setBusy(true);
    const saved = await run(async () => {
      const body = { name, color };
      const result = person ? await api.put<Participant>(`/api/participants/${person.id}`, body) : await api.post<Participant>('/api/participants', body);
      if (photo) {
        await api.put(`/api/participants/${result.id}/avatar`, photo.blob);
      }
    });
    setBusy(false);
    if (saved) {
      onClose();
    }
  };

  const remove = async () => {
    if (await confirm(`Tirar ${person!.name}?`, 'O nome sai do cadastro e da fila. O histórico de apresentações continua guardado.', 'Tirar do cadastro')) {
      if (await run(() => api.delete(`/api/participants/${person!.id}`))) {
        onClose();
        navigate('/cantores', true);
      }
    }
  };

  const preview = { name: name || '?', color: color ?? 0, avatar: person?.avatar ?? null };
  return (
    <Sheet
      title={person ? person.name : 'Novo cantor'}
      onClose={onClose}
      footer={
        canEdit && (
          <>
            {person && (
              <button type="button" class="button danger" onClick={() => void remove()}>
                <Trash2 size={18} /> Tirar
              </button>
            )}
            <button type="button" class="button primary" disabled={busy || !name.trim()} onClick={() => void save()}>
              {person ? 'Salvar' : 'Cadastrar'}
            </button>
          </>
        )
      }
    >
      <div class="person-form">
        <span class="photo-preview">
          {photo ? <img class="avatar" style={{ '--size': '120px' }} src={photo.url} alt="Foto escolhida" /> : <Avatar person={preview} size={120} />}
          {canEdit && (
            <label class="button small photo-button">
              <Camera size={18} /> {person?.avatar || photo ? 'Trocar foto' : 'Pôr foto'}
              <input
                type="file"
                accept="image/*"
                class="visually-hidden"
                onChange={(event) => {
                  void choose(event.currentTarget.files?.[0]);
                  event.currentTarget.value = '';
                }}
              />
            </label>
          )}
        </span>
        <fieldset disabled={!canEdit}>
          <label class="field">
            <span>Nome</span>
            <input class="input" autofocus={!person} maxLength={32} value={name} onInput={(event) => setName(event.currentTarget.value)} />
          </label>
          <div class="field">
            <span>Cor</span>
            <div class="color-choice" role="group" aria-label="Cor">
              {COLORS.map((label, index) => (
                <button key={label} type="button" aria-label={label} aria-pressed={color === index} style={{ background: inkGradient(index) }} onClick={() => setColor(index)}>
                  {color === index && <Check size={20} strokeWidth={3} />}
                </button>
              ))}
            </div>
          </div>
        </fieldset>
      </div>
    </Sheet>
  );
}
