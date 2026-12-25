-- Etapa 7: de quem é cada nota, para recordes e rankings, e as competições.

CREATE TABLE competitions (
    id         INTEGER PRIMARY KEY,
    name       TEXT NOT NULL,
    kind       TEXT NOT NULL,              -- league (pontos corridos), knockout (mata-mata)
    songs_each INTEGER NOT NULL,           -- nos pontos corridos, quantas músicas cada um canta
    created_at INTEGER NOT NULL,
    ended_at   INTEGER                     -- nulo enquanto está valendo
);

CREATE TABLE competition_entries (
    competition_id INTEGER NOT NULL REFERENCES competitions(id) ON DELETE CASCADE,
    seat           INTEGER NOT NULL,       -- ordem de inscrição; no mata-mata, o número sorteado
    participant_id INTEGER NOT NULL REFERENCES participants(id),
    PRIMARY KEY (competition_id, seat)
);

CREATE UNIQUE INDEX competition_entries_once ON competition_entries (competition_id, participant_id);

-- Os confrontos já decididos. Quem se enfrenta sai do sorteio e de quem venceu antes.
CREATE TABLE competition_matches (
    competition_id INTEGER NOT NULL REFERENCES competitions(id) ON DELETE CASCADE,
    round          INTEGER NOT NULL,       -- 0 é a primeira fase
    slot           INTEGER NOT NULL,       -- de cima para baixo na chave
    winner_id      INTEGER NOT NULL REFERENCES participants(id),
    performance_id INTEGER REFERENCES performances(id) ON DELETE SET NULL, -- nulo: decidido fora do palco
    PRIMARY KEY (competition_id, round, slot)
);

ALTER TABLE queue_items ADD COLUMN competition_id INTEGER REFERENCES competitions(id) ON DELETE SET NULL;
ALTER TABLE performances ADD COLUMN competition_id INTEGER REFERENCES competitions(id) ON DELETE SET NULL;
CREATE INDEX performances_by_competition ON performances (competition_id) WHERE competition_id IS NOT NULL;

-- As notas que contam para recordes, rankings e competições: sem ressalva e de uma pessoa só. Quem divide
-- o microfone divide a nota, e ela fica apenas no histórico. "is_whole": cantou a melodia inteira, e não só
-- a sua parte num dueto.
CREATE VIEW own_scores AS
SELECT s.participant_id, s.performance_id, s.voice, p.song_id, p.mode, p.sung_at, p.competition_id,
       COALESCE(p.duet, '') NOT IN ('alternating', 'parts') AS is_whole,
       v.total, v.pitch, v.accuracy, v.rhythm, v.continuity
FROM performance_singers s
JOIN performances p ON p.id = s.performance_id
JOIN performance_voices v ON v.performance_id = s.performance_id AND v.voice = s.voice
WHERE v.confidence = 'reliable' AND v.total IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM performance_singers o WHERE o.performance_id = s.performance_id AND o.voice = s.voice AND o.slot <> s.slot);
