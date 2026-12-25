import { X } from 'lucide-preact';
import { lineupText } from '@/lineup';
import { realtime } from '@/realtime';
import { choosing } from '../state';

/** Lembra para quem é a música enquanto a pessoa procura no cardápio. */
export function ChoosingBar() {
  const people = realtime.topic('participants').value ?? [];
  if (!choosing.value) {
    return null;
  }

  const { competition, lineup } = choosing.value;
  const singers = lineup.people.map((id) => people.find((p) => p.id === id)).filter((p) => p !== undefined);
  return (
    <div class="choosing" role="status">
      <p>
        Escolhendo para <strong>{lineupText(singers, lineup.mode, lineup.duet)}</strong>
        <span>{competition.name}</span>
      </p>
      <button
        type="button"
        class="icon-button"
        aria-label="Desistir de escolher"
        onClick={() => {
          choosing.value = null;
        }}
      >
        <X size={22} />
      </button>
    </div>
  );
}
