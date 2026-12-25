import { useEffect, useState } from 'preact/hooks';
import { ArrowLeft, Folder, FolderPlus, HardDrive, RefreshCw, Search, Trash2 } from 'lucide-preact';
import { api } from '@/api';
import { ago, clock, count } from '@/format';
import type { ImportState, LyricsKind, MediaKind, NameOrder, Page as PageOf, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { confirm, run, Sheet, Switch } from '@/ui/controls';
import { Module, Page } from '../layout';
import { SongEditor } from './SongEditor';

const PAGE = 50;

const ORDERS: { value: NameOrder; label: string }[] = [
  { value: 'auto', label: 'Descobrir sozinho' },
  { value: 'artistFirst', label: 'Artista - Música' },
  { value: 'titleFirst', label: 'Música - Artista' },
];

const MEDIA: Record<MediaKind, string> = { audio: 'áudio', video: 'vídeo', cdg: 'CD+G', midi: 'MIDI' };
const LYRICS: Record<LyricsKind, string> = { none: 'sem letra', line: 'letra por linha', word: 'letra por palavra', embedded: 'letra na imagem' };

export function LibraryPage() {
  const state = realtime.topic('import').value;
  return (
    <Page title="Biblioteca" intro="As pastas de músicas deste computador. O que for copiado para elas entra no cardápio sozinho.">
      {state && !state.hasMediaTools && <p class="notice page-notice">O FFmpeg não foi encontrado: MP3, vídeos e outros formatos não tocam. Reinstale o Karaokê Pro para repor esse componente.</p>}
      {state && !state.hasSoundFont && <p class="notice page-notice">Falta o banco de instrumentos: arquivos MIDI e KAR aparecem no cardápio, mas não tocam. Ponha um arquivo .sf2 na pasta “instrumentos” dos dados do programa.</p>}
      <div class="columns">
        {state && <Folders state={state} />}
        {state && <Scan state={state} />}
        <Catalog />
      </div>
    </Page>
  );
}

function Folders({ state }: { state: ImportState }) {
  const [adding, setAdding] = useState(false);
  const save = (folders: { path: string; order: NameOrder }[], demoSongs = state.demoSongs) =>
    run(() => api.put('/api/library/folders', { folders: folders.map(({ path, order }) => ({ path, order })), demoSongs }));
  const remove = async (path: string) => {
    if (await confirm('Tirar esta pasta?', `As músicas de ${path} saem do cardápio. Os arquivos continuam no computador.`, 'Tirar')) {
      await save(state.folders.filter((f) => f.path !== path));
    }
  };

  return (
    <Module label="Pastas">
      <ul class="rows">
        {state.folders.map((folder) => (
          <li key={folder.path} class="folder">
            <span class={folder.present ? 'led on' : 'led warn'} title={folder.present ? 'Conectada' : 'Não encontrada'} />
            <span class="folder-path">
              <strong>{folder.path}</strong>
              {!folder.present && <span class="hint">Não está acessível. As músicas voltam quando ela for ligada de novo.</span>}
            </span>
            <select
              class="select"
              aria-label={`Nomes dos arquivos em ${folder.path}`}
              value={folder.order}
              onChange={(event) => void save(state.folders.map((f) => (f.path === folder.path ? { ...f, order: event.currentTarget.value as NameOrder } : f)))}
            >
              {ORDERS.map((order) => (
                <option key={order.value} value={order.value}>
                  {order.label}
                </option>
              ))}
            </select>
            <button type="button" class="icon-button" aria-label={`Tirar ${folder.path}`} onClick={() => void remove(folder.path)}>
              <Trash2 size={18} />
            </button>
          </li>
        ))}
      </ul>
      {state.folders.length === 0 && <p class="hint">Nenhuma pasta escolhida.</p>}
      <button type="button" class="button" onClick={() => setAdding(true)}>
        <FolderPlus size={18} /> Adicionar pasta
      </button>
      <Switch label="Cantigas de demonstração" hint="Músicas em domínio público que acompanham o programa, com melodia para dar nota." checked={state.demoSongs} onChange={(on) => void save(state.folders, on)} />
      {adding && (
        <FolderPicker
          onClose={() => setAdding(false)}
          onPick={(path) => {
            setAdding(false);
            if (!state.folders.some((f) => f.path === path)) {
              void save([...state.folders, { path, order: 'auto' }]);
            }
          }}
        />
      )}
    </Module>
  );
}

interface Place {
  path: string | null;
  parent: string | null;
  files: number;
  folders: { name: string; path: string }[];
}

/** Navega pelas pastas do computador do karaokê, mesmo quando o painel está aberto em outro aparelho. */
function FolderPicker({ onPick, onClose }: { onPick: (path: string) => void; onClose: () => void }) {
  const [place, setPlace] = useState<Place | null>(null);
  const open = (path: string | null) => run(async () => setPlace(await api.get(`/api/library/browse${path ? `?path=${encodeURIComponent(path)}` : ''}`)));
  useEffect(() => void open(null), []);

  return (
    <Sheet
      title="Escolher pasta"
      onClose={onClose}
      footer={
        <button type="button" class="button primary" disabled={!place?.path} onClick={() => onPick(place!.path!)}>
          Usar esta pasta
        </button>
      }
    >
      <div class="picker-place">
        {place?.path && (
          <button type="button" class="icon-button" aria-label="Voltar" onClick={() => void open(place.parent)}>
            <ArrowLeft size={20} />
          </button>
        )}
        <div>
          <strong>{place?.path ?? 'Neste computador'}</strong>
          {place?.path && <span class="hint">{place.files > 0 ? `${count(place.files, 'arquivo de música', 'arquivos de música')} aqui, fora as subpastas` : 'As subpastas também entram'}</span>}
        </div>
      </div>
      <ul class="picker">
        {place?.folders.map((folder) => (
          <li key={folder.path}>
            <button type="button" onClick={() => void open(folder.path)}>
              {place.path ? <Folder size={19} /> : <HardDrive size={19} />}
              <span class="ellipsis">{folder.name}</span>
            </button>
          </li>
        ))}
        {place?.path && place.folders.length === 0 && <li class="hint">Não há subpastas aqui.</li>}
      </ul>
    </Sheet>
  );
}

interface Problem {
  path: string;
  reason: string;
}

function Scan({ state }: { state: ImportState }) {
  const { running, progress, last, finishedAt, error } = state.scan;
  const [problems, setProblems] = useState<Problem[]>([]);
  useEffect(() => {
    if (!running) {
      void run(async () => setProblems(await api.get('/api/library/problems')));
    }
  }, [running, finishedAt]);

  const news = last ? [last.added > 0 && count(last.added, 'nova', 'novas'), last.updated > 0 && count(last.updated, 'atualizada', 'atualizadas'), last.missing > 0 && count(last.missing, 'saiu', 'saíram')].filter(Boolean).join(', ') : '';
  return (
    <Module label="Leitura das pastas">
      {running ? (
        <div class="scan" role="status">
          <strong>{progress && progress.total > 0 ? `Lendo ${progress.done.toLocaleString('pt-BR')} de ${progress.total.toLocaleString('pt-BR')}` : 'Procurando músicas…'}</strong>
          <progress max={progress?.total || undefined} value={progress && progress.total > 0 ? progress.done : undefined} />
        </div>
      ) : (
        <div>
          <p class="readout-line">
            <strong>{count(last?.songs ?? 0, 'música', 'músicas')}</strong>
          </p>
          <p class="hint">{error ?? (finishedAt ? `Conferida ${ago(finishedAt)}${news ? `: ${news}` : ', sem novidades'}` : '')}</p>
        </div>
      )}
      <div class="module-actions">
        <button type="button" class="button small" disabled={running} onClick={() => void run(() => api.post('/api/library/scan', { rereadAll: false }))}>
          <RefreshCw size={16} /> Conferir agora
        </button>
        <button type="button" class="button small quiet" disabled={running} onClick={() => void run(() => api.post('/api/library/scan', { rereadAll: true }))}>
          Reler todos os arquivos
        </button>
      </div>
      {problems.length > 0 && (
        <details class="problems">
          <summary>{count(problems.length, 'arquivo não entrou', 'arquivos não entraram')}</summary>
          <ul class="rows">
            {problems.map((problem) => (
              <li key={problem.path}>
                <strong>{problem.path.split(/[\\/]/).pop()}</strong>
                <span>{problem.reason}</span>
                <span class="hint">{problem.path}</span>
              </li>
            ))}
          </ul>
        </details>
      )}
    </Module>
  );
}

function Catalog() {
  const version = realtime.topic('library').value?.version;
  const [text, setText] = useState('');
  const [limit, setLimit] = useState(PAGE);
  const [page, setPage] = useState<PageOf<Song> | null>(null);
  const [editing, setEditing] = useState<Song | null>(null);

  useEffect(() => {
    let current = true;
    const timer = setTimeout(
      () => void run(async () => {
        const found = await api.get<PageOf<Song>>(`/api/songs?${new URLSearchParams({ q: text, limit: String(limit), unavailable: 'true' })}`);
        if (current) {
          setPage(found);
        }
      }),
      text ? 180 : 0,
    );
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, [text, limit, version]);

  return (
    <Module label="Músicas" class="span">
      <label class="panel-search">
        <Search size={18} aria-hidden="true" />
        <input
          type="search"
          class="input"
          aria-label="Buscar no catálogo"
          placeholder="Buscar para corrigir nome, artista ou letra"
          value={text}
          onInput={(event) => {
            setText(event.currentTarget.value);
            setLimit(PAGE);
          }}
        />
      </label>
      {page && (
        <>
          <ul class="rows">
            {page.items.map((song) => (
              <li key={song.id}>
                <button type="button" class="catalog-song" onClick={() => setEditing(song)}>
                  <span class="catalog-name">
                    <strong class="ellipsis">{song.title}</strong>
                    <span class="hint ellipsis">{song.artist}</span>
                  </span>
                  <span class="catalog-tags">
                    {!song.available && <span class="tag warn">arquivo ausente</span>}
                    <span class="tag">{MEDIA[song.media]}</span>
                    <span class="tag">{LYRICS[song.lyrics]}</span>
                    <span class={song.parts > 0 ? 'tag good' : 'tag'}>{song.parts > 0 ? 'vale pontos' : 'sem nota'}</span>
                  </span>
                  <span class="numbers hint">{clock(song.durationMs)}</span>
                </button>
              </li>
            ))}
          </ul>
          {page.items.length === 0 && <p class="hint">{text ? `Nada com “${text}”.` : 'As músicas aparecem aqui assim que forem lidas.'}</p>}
          {page.items.length < page.total && (
            <button type="button" class="button small" onClick={() => setLimit(limit + PAGE)}>
              Mostrar mais ({(page.total - page.items.length).toLocaleString('pt-BR')})
            </button>
          )}
        </>
      )}
      {editing && <SongEditor key={editing.id} song={editing} onClose={() => setEditing(null)} />}
    </Module>
  );
}
