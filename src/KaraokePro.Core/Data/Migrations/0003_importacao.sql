-- Resumo dos arquivos de onde a música saiu; enquanto não mudar, a varredura não relê nada.
ALTER TABLE songs ADD COLUMN signature TEXT NOT NULL DEFAULT '';

-- Quanto o vídeo está adiantado em relação ao áudio separado (UltraStar).
ALTER TABLE songs ADD COLUMN video_gap_ms INTEGER NOT NULL DEFAULT 0;

-- Duração e volume foram medidos na decodificação, não lidos das etiquetas.
ALTER TABLE songs ADD COLUMN measured INTEGER NOT NULL DEFAULT 0;

-- Letra com tempos em JSON, na linha de tempo da música.
CREATE TABLE song_lyrics (
    song_id INTEGER PRIMARY KEY REFERENCES songs(id) ON DELETE CASCADE,
    data    TEXT NOT NULL
);

-- Arquivos que não viraram música, com o motivo pronto para mostrar no painel.
CREATE TABLE import_problems (
    path      TEXT PRIMARY KEY,
    signature TEXT NOT NULL,
    reason    TEXT NOT NULL,
    found_at  INTEGER NOT NULL
);
