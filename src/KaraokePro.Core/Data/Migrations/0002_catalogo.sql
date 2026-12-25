-- Etapa 2: catálogo, participantes, favoritas, listas e fila.

CREATE TABLE artists (
    id       INTEGER PRIMARY KEY,
    name     TEXT NOT NULL,
    sort_key TEXT NOT NULL UNIQUE           -- sem acento e em minúsculas: junta "Zezé" e "ZEZE"
);

CREATE TABLE albums (
    id        INTEGER PRIMARY KEY,
    artist_id INTEGER NOT NULL REFERENCES artists(id) ON DELETE CASCADE,
    title     TEXT NOT NULL,
    sort_key  TEXT NOT NULL,
    UNIQUE (artist_id, sort_key)
);

CREATE TABLE songs (
    id               INTEGER PRIMARY KEY,
    source_key       TEXT NOT NULL UNIQUE,  -- pasta e nome sem extensão: a mesma música entre varreduras
    title            TEXT NOT NULL,
    sort_key         TEXT NOT NULL,
    artist_id        INTEGER NOT NULL REFERENCES artists(id),
    album_id         INTEGER REFERENCES albums(id) ON DELETE SET NULL,
    genre            TEXT,
    year             INTEGER,
    language         TEXT,
    duration_ms      INTEGER NOT NULL,
    media            TEXT NOT NULL,         -- audio, video, cdg, midi
    lyrics           TEXT NOT NULL,         -- none, line, word, embedded (dentro do vídeo ou do CDG)
    cover            TEXT,                  -- nome do arquivo em capas/
    lyrics_offset_ms INTEGER NOT NULL DEFAULT 0,
    gain_db          REAL,                  -- correção de volume medida na importação
    available        INTEGER NOT NULL DEFAULT 1,
    edited           INTEGER NOT NULL DEFAULT 0, -- corrigida à mão: a varredura não sobrescreve os textos
    play_count       INTEGER NOT NULL DEFAULT 0,
    last_played_at   INTEGER,
    added_at         INTEGER NOT NULL,
    updated_at       INTEGER NOT NULL
);

CREATE INDEX songs_by_title  ON songs (sort_key, id);
CREATE INDEX songs_by_artist ON songs (artist_id, sort_key);
CREATE INDEX songs_by_genre  ON songs (genre, sort_key);
CREATE INDEX songs_by_added  ON songs (added_at DESC);
CREATE INDEX songs_by_plays  ON songs (play_count DESC);

CREATE TABLE song_files (
    id          INTEGER PRIMARY KEY,
    song_id     INTEGER NOT NULL REFERENCES songs(id) ON DELETE CASCADE,
    role        TEXT NOT NULL,              -- audio, video, cdg, midi, lyrics, reference, cover
    path        TEXT NOT NULL,
    size        INTEGER NOT NULL,
    modified_at INTEGER NOT NULL,
    UNIQUE (song_id, role)
);

CREATE INDEX song_files_by_path ON song_files (path);

-- Melodia de referência para a pontuação. Uma linha com "problem" preenchido registra por que o
-- arquivo encontrado não serve; a música fica sem nota.
CREATE TABLE song_references (
    song_id    INTEGER PRIMARY KEY REFERENCES songs(id) ON DELETE CASCADE,
    source     TEXT NOT NULL,               -- ultrastar, midi, kar, lrc
    parts      INTEGER NOT NULL,            -- 1 ou 2 vozes escritas
    note_count INTEGER NOT NULL,
    hash       TEXT NOT NULL,
    problem    TEXT,
    data       TEXT NOT NULL,               -- notas em JSON
    created_at INTEGER NOT NULL
);

CREATE VIRTUAL TABLE song_search USING fts5 (
    title, artist, album, genre, lyrics,
    tokenize = "unicode61 remove_diacritics 2",
    prefix = '2 3'
);

CREATE TABLE participants (
    id         INTEGER PRIMARY KEY,
    name       TEXT NOT NULL,
    sort_key   TEXT NOT NULL,
    color      INTEGER NOT NULL,            -- tinta do cartaz
    avatar     TEXT,                        -- nome do arquivo em avatares/
    archived   INTEGER NOT NULL DEFAULT 0,  -- removido da lista, mas o histórico continua
    created_by TEXT NOT NULL,               -- aparelho; o convidado só altera quem ele cadastrou
    created_at INTEGER NOT NULL
);

CREATE UNIQUE INDEX participants_by_name ON participants (sort_key) WHERE archived = 0;

-- Sem participante, a favorita é "da casa".
CREATE TABLE favorites (
    song_id        INTEGER NOT NULL REFERENCES songs(id) ON DELETE CASCADE,
    participant_id INTEGER REFERENCES participants(id) ON DELETE CASCADE,
    added_at       INTEGER NOT NULL
);

CREATE UNIQUE INDEX favorites_unique ON favorites (song_id, COALESCE(participant_id, 0));

CREATE TABLE playlists (
    id         INTEGER PRIMARY KEY,
    name       TEXT NOT NULL,
    created_at INTEGER NOT NULL,
    updated_at INTEGER NOT NULL
);

CREATE TABLE playlist_items (
    playlist_id INTEGER NOT NULL REFERENCES playlists(id) ON DELETE CASCADE,
    position    INTEGER NOT NULL,
    song_id     INTEGER NOT NULL REFERENCES songs(id) ON DELETE CASCADE,
    PRIMARY KEY (playlist_id, position)
);

CREATE TABLE queue_items (
    id              INTEGER PRIMARY KEY,
    position        INTEGER NOT NULL,
    song_id         INTEGER NOT NULL REFERENCES songs(id) ON DELETE CASCADE,
    mode            TEXT NOT NULL,          -- solo, duet, duel, group
    duet            TEXT,                   -- alternating, together, parts
    on_stage        INTEGER NOT NULL DEFAULT 0, -- a que está tocando; volta ao início da fila se o servidor cair
    added_by        TEXT NOT NULL,          -- aparelho
    added_by_name   TEXT NOT NULL,
    added_at        INTEGER NOT NULL
);

CREATE INDEX queue_by_position ON queue_items (position);

CREATE TABLE queue_singers (
    item_id        INTEGER NOT NULL REFERENCES queue_items(id) ON DELETE CASCADE,
    slot           INTEGER NOT NULL,        -- 0 é o primeiro
    participant_id INTEGER NOT NULL REFERENCES participants(id) ON DELETE CASCADE,
    microphone_id  TEXT,                    -- nulo: o servidor distribui pela ordem
    PRIMARY KEY (item_id, slot)
);
