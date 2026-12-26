import { useEffect, useMemo, useState } from 'preact/hooks';
import { Search } from 'lucide-preact';
import { clock } from '@/format';
import { useSettled } from '@/fresh';
import { Listing, useShown } from '@/listing';
import type { LyricsKind, MediaKind, Song } from '@/protocol';
import { realtime } from '@/realtime';
import { Module, Page } from '../layout';
import { Folders, MissingPieces, Scan } from '../parts/Folders';
import { SongEditor } from './SongEditor';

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
  const query = useSettled(text);
  const list = useMemo(() => new Listing<Song>(`/api/songs?${new URLSearchParams({ q: query, unavailable: 'true' })}`, true), [query]);
  const { items, total, error } = useShown(list);
  const [editing, setEditing] = useState<Song | null>(null);
  useEffect(() => void list.refresh(version), [list, version]);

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
          onInput={(event) => setText(event.currentTarget.value)}
        />
      </label>
      {error.value && <p class="hint">{error.value}</p>}
      {total.value !== null && (
        <>
          <ul class="rows">
            {items.value.map((song) => (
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
          {total.value === 0 && <p class="hint">{query ? `Nada com “${query}”.` : 'As músicas aparecem aqui assim que forem lidas.'}</p>}
          {items.value.length < total.value && (
            <button type="button" class="button small" onClick={() => void list.more()}>
              Mostrar mais ({(total.value - items.value.length).toLocaleString('pt-BR')})
            </button>
          )}
        </>
      )}
      {editing && <SongEditor key={editing.id} song={editing} onClose={() => setEditing(null)} />}
    </Module>
  );
}
