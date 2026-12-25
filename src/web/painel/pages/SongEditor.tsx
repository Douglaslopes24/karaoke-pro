import { useEffect, useState } from 'preact/hooks';
import { ArrowUpDown } from 'lucide-preact';
import { api } from '@/api';
import type { Genre, Song, SongDetails } from '@/protocol';
import { run, Sheet, Slider } from '@/ui/controls';

/** Correção dos dados de uma música. Vale mais que o nome e as etiquetas do arquivo. */
export function SongEditor({ song, onClose }: { song: Song; onClose: () => void }) {
  const [title, setTitle] = useState(song.title);
  const [artist, setArtist] = useState(song.artist);
  const [album, setAlbum] = useState(song.album ?? '');
  const [genre, setGenre] = useState(song.genre ?? '');
  const [year, setYear] = useState(song.year ? String(song.year) : '');
  const [offset, setOffset] = useState<number | null>(null);
  const [details, setDetails] = useState<SongDetails | null>(null);
  const [genres, setGenres] = useState<Genre[]>([]);

  useEffect(() => {
    void run(async () => {
      const loaded = await api.get<SongDetails>(`/api/songs/${song.id}`);
      setDetails(loaded);
      setOffset(loaded.lyricsOffsetMs);
      setGenres(await api.get('/api/genres'));
    });
  }, [song.id]);

  const save = async () => {
    const body = { title, artist, album: album || null, genre: genre || null, year: Number(year) || null, lyricsOffsetMs: offset };
    if (await run(() => api.put(`/api/songs/${song.id}`, body), 'Música atualizada')) {
      onClose();
    }
  };

  const timed = song.lyrics === 'line' || song.lyrics === 'word';
  return (
    <Sheet
      title="Corrigir música"
      onClose={onClose}
      footer={
        <button type="submit" form="corrigir-musica" class="button primary" disabled={!title.trim() || !artist.trim() || offset === null}>
          Salvar
        </button>
      }
    >
      <form
        id="corrigir-musica"
        class="song-form"
        onSubmit={(event) => {
          event.preventDefault();
          void save();
        }}
      >
        <label class="field">
          <span>Música</span>
          <input class="input" maxLength={200} value={title} onInput={(event) => setTitle(event.currentTarget.value)} />
        </label>
        <button
          type="button"
          class="button small quiet"
          onClick={() => {
            setTitle(artist);
            setArtist(title);
          }}
        >
          <ArrowUpDown size={16} /> Trocar música e artista
        </button>
        <label class="field">
          <span>Artista</span>
          <input class="input" maxLength={200} value={artist} onInput={(event) => setArtist(event.currentTarget.value)} />
        </label>
        <div class="song-form-row">
          <label class="field">
            <span>Álbum</span>
            <input class="input" maxLength={200} value={album} onInput={(event) => setAlbum(event.currentTarget.value)} />
          </label>
          <label class="field">
            <span>Gênero</span>
            <input class="input" list="generos" maxLength={60} value={genre} onInput={(event) => setGenre(event.currentTarget.value)} />
            <datalist id="generos">
              {genres.map((g) => (
                <option key={g.name} value={g.name} />
              ))}
            </datalist>
          </label>
          <label class="field year">
            <span>Ano</span>
            <input class="input" inputMode="numeric" maxLength={4} value={year} onInput={(event) => setYear(event.currentTarget.value.replace(/\D/g, ''))} />
          </label>
        </div>
        {timed && offset !== null && (
          <div class="field">
            <span>
              Ajuste da letra: {offset === 0 ? 'no tempo do arquivo' : `${Math.abs(offset / 1000).toLocaleString('pt-BR')} s ${offset > 0 ? 'mais tarde' : 'mais cedo'}`}
            </span>
            <Slider label="Ajuste da letra" min={-3000} max={3000} step={50} value={offset} text={`${offset} milissegundos`} onInput={setOffset} />
          </div>
        )}
        {details && (
          <p class="hint">
            {song.parts > 0
              ? `Vale pontos: ${details.reference!.noteCount.toLocaleString('pt-BR')} notas de referência${song.parts > 1 ? ', em duas vozes' : ''}.`
              : `Não vale pontos: ${details.reference?.problem ?? 'nenhuma melodia de referência acompanha esta música.'}`}
          </p>
        )}
      </form>
    </Sheet>
  );
}
