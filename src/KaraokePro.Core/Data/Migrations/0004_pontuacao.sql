-- Etapa 6: apresentações com nota, e a análise que permite conferir cada uma.

CREATE TABLE performances (
    id       INTEGER PRIMARY KEY,
    song_id  INTEGER NOT NULL REFERENCES songs(id),
    mode     TEXT NOT NULL,                -- solo, duet, duel, group
    duet     TEXT,                         -- alternating, together, parts
    sung_at  INTEGER NOT NULL,
    unscored TEXT,                         -- por que não foi avaliada: disabled, noreference, nomicrophone, interrupted
    combined REAL,                         -- nota da dupla, quando as duas vozes têm nota
    engine   INTEGER NOT NULL              -- versão da conta que deu a nota
);

CREATE INDEX performances_by_date ON performances (sung_at DESC);
CREATE INDEX performances_by_song ON performances (song_id, sung_at DESC);

-- Uma linha por microfone avaliado. Sem "total", a captura não permitiu uma nota honesta.
CREATE TABLE performance_voices (
    performance_id INTEGER NOT NULL REFERENCES performances(id) ON DELETE CASCADE,
    voice          INTEGER NOT NULL,       -- 0 ou 1
    total          REAL,
    pitch          REAL NOT NULL,
    accuracy       REAL NOT NULL,
    rhythm         REAL,
    continuity     REAL NOT NULL,
    coverage       REAL NOT NULL,
    confidence     TEXT NOT NULL,          -- reliable, flagged, unreliable
    issues         TEXT NOT NULL,          -- separados por vírgula
    PRIMARY KEY (performance_id, voice)
);

CREATE TABLE performance_singers (
    performance_id INTEGER NOT NULL REFERENCES performances(id) ON DELETE CASCADE,
    slot           INTEGER NOT NULL,
    participant_id INTEGER NOT NULL REFERENCES participants(id),
    voice          INTEGER,                -- quem divide o microfone divide a voz; nulo sem avaliação
    PRIMARY KEY (performance_id, slot)
);

CREATE INDEX performance_singers_by_person ON performance_singers (participant_id);

-- Medidas da voz, melodia e regras, comprimidas. Refaz a nota; não contém som.
CREATE TABLE performance_analyses (
    performance_id INTEGER PRIMARY KEY REFERENCES performances(id) ON DELETE CASCADE,
    data           BLOB NOT NULL
);

-- Quanto a gravação está acima de lá 440 Hz, em centésimos de semitom; nula quando não deu para medir.
-- Sai da mesma leitura que mede o volume, então as músicas já medidas são medidas de novo.
ALTER TABLE songs ADD COLUMN tuning_cents REAL;
UPDATE songs SET measured = 0;
