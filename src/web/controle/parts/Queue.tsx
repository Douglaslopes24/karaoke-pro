import { useEffect, useRef, useState } from 'preact/hooks';
import { ChevronsUp, GripVertical, ListMusic, ListPlus, Pencil, Play, Trash2, Trophy } from 'lucide-preact';
import { api } from '@/api';
import { count } from '@/format';
import type { QueueItem } from '@/protocol';
import { realtime } from '@/realtime';
import { navigate } from '@/router';
import { isOperator, session } from '@/session';
import { askText, confirm, run } from '@/ui/controls';
import { Avatar, Poster } from '@/ui/visuals';
import { lineupText } from '@/lineup';
import { editItem } from '../state';

/** A fila inteira: arrastar pela alça reordena; tocar na linha abre as mesmas opções em botões. */
export function QueueList() {
  const queue = realtime.topic('queue').value;
  const items = queue?.items ?? [];
  const list = useRef<HTMLOListElement>(null);
  const drag = useDrag(items, list);

  if (!queue) {
    return null;
  }

  if (items.length === 0) {
    return (
      <div class="empty queue-empty">
        <ListMusic size={40} />
        <h3>Ninguém na fila</h3>
        <p>Escolha uma música para abrir a noite.</p>
        <button type="button" class="button" onClick={() => navigate('/musicas')}>
          Escolher música
        </button>
      </div>
    );
  }

  return (
    <>
      <header class="queue-header">
        <span class="hint">
          {count(items.length, 'música', 'músicas')} · {Math.max(1, Math.round(queue.durationMs / 60000))} min
        </span>
        {isOperator.value && <QueueMenu />}
      </header>
      <ol class="queue-list" ref={list}>
        {drag.order.map((item, index) => (
          <QueueRow key={item.id} item={item} index={index} last={index === items.length - 1} order={drag.order} dragging={drag.id === item.id} offset={drag.id === item.id ? drag.offset : 0} onGrab={drag.grab} />
        ))}
      </ol>
    </>
  );
}

interface RowProps {
  item: QueueItem;
  index: number;
  last: boolean;
  order: QueueItem[];
  dragging: boolean;
  offset: number;
  onGrab: (event: PointerEvent, item: QueueItem) => void;
}

function QueueRow({ item, index, last, order, dragging, offset, onGrab }: RowProps) {
  const [menu, setMenu] = useState(false);
  const mine = item.addedBy === session.value?.device?.id;
  const canEdit = isOperator.value || mine;
  const people = item.singers.map((s) => s.participant);
  const move = (beforeId: number | null) => run(() => api.post(`/api/queue/${item.id}/move`, { beforeId }));
  const singNow = async () => {
    const current = realtime.topic('stage').value;
    const busy = current?.phase === 'playing' || current?.phase === 'paused';
    if (!busy || (await confirm('Trocar a música agora?', `${current.item?.song.title} termina aqui e ${item.song.title} vai para o palco.`, 'Trocar'))) {
      await run(() => api.post('/api/stage/start', { itemId: item.id }));
    }
  };

  return (
    <li class={`queue-row ${dragging ? 'dragging' : ''} ${menu ? 'open' : ''}`} style={dragging ? { transform: `translateY(${offset}px)` } : undefined}>
      <div class="queue-line">
        <button type="button" class="queue-item" disabled={!canEdit} aria-expanded={canEdit ? menu : undefined} onClick={() => setMenu(!menu)}>
          <span class="queue-number">{index + 1}</span>
          <span class="queue-cover">
            <Poster title={item.song.title} artist={item.song.artist} cover={item.song.cover} />
          </span>
          <span class="queue-text">
            <strong class="ellipsis">{item.song.title}</strong>
            <span class="queue-people">
              {people.slice(0, 3).map((p) => (
                <Avatar key={p.id} person={p} size={20} />
              ))}
              {item.competition && <Trophy class="queue-trophy" size={15} aria-label="Vale para a competição" />}
              <span class="ellipsis">{[item.competition?.name, lineupText(people, item.mode, item.duet)].filter(Boolean).join(' · ')}</span>
            </span>
          </span>
        </button>
        {isOperator.value && (
          <span class="queue-grip" onPointerDown={(event) => onGrab(event, item)} aria-hidden="true">
            <GripVertical size={20} />
          </span>
        )}
      </div>
      {menu && (
        <div class="queue-actions">
          <button
            type="button"
            class="button small"
            onClick={() => {
              setMenu(false);
              editItem(item);
            }}
          >
            <Pencil size={16} /> Mudar quem canta
          </button>
          {isOperator.value && (
            <button type="button" class="button small" onClick={() => void singNow()}>
              <Play size={16} /> Cantar agora
            </button>
          )}
          {isOperator.value && index > 0 && (
            <button type="button" class="button small" onClick={() => void move(order[0]!.id).then(() => setMenu(false))}>
              <ChevronsUp size={16} /> Passar na frente
            </button>
          )}
          {isOperator.value && index > 0 && (
            <button type="button" class="button small" onClick={() => void move(order[index - 1]!.id)}>
              Subir
            </button>
          )}
          {isOperator.value && !last && (
            <button type="button" class="button small" onClick={() => void move(order[index + 2]?.id ?? null)}>
              Descer
            </button>
          )}
          <button type="button" class="button small danger" onClick={() => void run(() => api.delete(`/api/queue/${item.id}`))}>
            <Trash2 size={16} /> Tirar da fila
          </button>
        </div>
      )}
    </li>
  );
}

function QueueMenu() {
  const save = async () => {
    const name = await askText('Salvar a fila', 'Nome da lista', 'Salvar lista');
    if (name) {
      await run(() => api.post('/api/queue/save', { name }), `Lista ${name} salva`);
    }
  };

  const clear = async () => {
    if (await confirm('Esvaziar a fila?', 'Todas as músicas que estão esperando saem da fila. A que está tocando continua.', 'Esvaziar')) {
      await run(() => api.delete('/api/queue'));
    }
  };

  return (
    <span class="queue-menu">
      <button type="button" class="button small quiet" onClick={() => void save()}>
        <ListPlus size={17} /> Salvar
      </button>
      <button type="button" class="button small quiet" onClick={() => void clear()}>
        <Trash2 size={17} /> Esvaziar
      </button>
    </span>
  );
}

/**
 * Arrastar com o dedo ou o mouse. As linhas trocam de lugar na tela durante o gesto e só ao
 * soltar o servidor recebe a nova posição.
 */
function useDrag(items: QueueItem[], list: { current: HTMLOListElement | null }) {
  const [state, setState] = useState<{ id: number; offset: number; order: QueueItem[] } | null>(null);
  const cleanup = useRef<(() => void) | null>(null);

  useEffect(() => () => cleanup.current?.(), []);

  const grab = (event: PointerEvent, item: QueueItem) => {
    if (event.button !== 0 || !list.current) {
      return;
    }

    event.preventDefault();
    const scroller = list.current.closest<HTMLElement>('.queue-scroll, .content');
    const rows = [...list.current.children] as HTMLElement[];
    const from = items.findIndex((i) => i.id === item.id);
    const tops = rows.map((r) => r.offsetTop);
    const height = rows[from]!.offsetHeight;
    const startY = event.clientY;
    const startScroll = scroller?.scrollTop ?? 0;
    let order = items;
    let pointerY = startY;
    let frame = 0;

    const update = () => {
      frame = 0;
      if (scroller) {
        // Perto da borda a lista rola sozinha.
        const box = scroller.getBoundingClientRect();
        const push = pointerY < box.top + 48 ? -9 : pointerY > box.bottom - 48 ? 9 : 0;
        if (push) {
          scroller.scrollTop += push;
          frame = requestAnimationFrame(update);
        }
      }

      const delta = pointerY - startY + ((scroller?.scrollTop ?? 0) - startScroll);
      const middle = tops[from]! + delta + height / 2;
      let target = tops.findIndex((top, i) => middle < top + rows[i]!.offsetHeight);
      target = target < 0 ? items.length - 1 : target;
      order = items.filter((i) => i.id !== item.id);
      order.splice(target, 0, item);
      setState({ id: item.id, offset: tops[from]! + delta - (tops[target] ?? 0), order });
    };

    const onMove = (move: PointerEvent) => {
      pointerY = move.clientY;
      frame ||= requestAnimationFrame(update);
    };
    const finish = (cancelled: boolean) => {
      cleanup.current?.();
      const target = order.findIndex((i) => i.id === item.id);
      if (cancelled || target === from) {
        setState(null);
        return;
      }

      // Mantém a ordem nova na tela até o servidor confirmar.
      setState({ id: -1, offset: 0, order });
      void run(() => api.post(`/api/queue/${item.id}/move`, { beforeId: order[target + 1]?.id ?? null })).then(() => setState(null));
    };
    const onUp = () => finish(false);
    const onCancel = () => finish(true);

    addEventListener('pointermove', onMove);
    addEventListener('pointerup', onUp);
    addEventListener('pointercancel', onCancel);
    cleanup.current = () => {
      cancelAnimationFrame(frame);
      removeEventListener('pointermove', onMove);
      removeEventListener('pointerup', onUp);
      removeEventListener('pointercancel', onCancel);
      cleanup.current = null;
    };
    setState({ id: item.id, offset: 0, order: items });
  };

  // Se a fila mudou no servidor durante o gesto, vale a do servidor.
  const valid = state && state.order.length === items.length && state.order.every((i) => items.some((x) => x.id === i.id));
  return { order: valid ? state.order : items, id: valid ? state.id : -1, offset: valid ? state.offset : 0, grab };
}
