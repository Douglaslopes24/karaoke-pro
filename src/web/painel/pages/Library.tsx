import { useEffect, useState } from 'preact/hooks';
import { Search } from 'lucide-preact';
import { api } from '@/api';
import { clock } from '@/format';
import type { LyricsKind, MediaKind, Page as PageOf, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { run } from '@/ui/controls';
import { Module, Page } from '../layout';
import { Folders, MissingPieces, Scan } from '../parts/Folders';
import { SongEditor } from './SongEditor';

const PAGE = 50;

const MEDIA: Record<MediaKind, string> = { audio: 'áudio', video: 'vídeo', cdg: 'CD+G', midi: 'MIDI' };
const LYRICS: Record<LyricsKind, string> = { none: 'sem letra', line: 'letra por linha', word: 'letra por palavra', embedded: 'letra na imagem' };

export function LibraryPage() {
  const state = realtime.topic('import').value;
  return (
    <Page title="Biblioteca" intro="As pastas de músicas deste computador. O que for copiado para elas entra no cardápio sozinho.">
      {state && <MissingPieces state={state} />}
      <div class="columns">
        {state && <Folders state={state} />}
        {state && <Scan state={state} />}
        <Catalog />
      </div>
    </Page>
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
