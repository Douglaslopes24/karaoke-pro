-- Etapa 1: configurações e aparelhos pareados.

CREATE TABLE settings (
    section    TEXT PRIMARY KEY,
    value      TEXT NOT NULL,
    updated_at INTEGER NOT NULL
);

CREATE TABLE devices (
    id           TEXT PRIMARY KEY,
    name         TEXT NOT NULL,
    kind         TEXT NOT NULL,            -- tablet, phone, computer, tv
    platform     TEXT NOT NULL,            -- Android, iPadOS, Windows...
    role         TEXT NOT NULL,            -- display, guest, operator, admin
    token_hash   BLOB NOT NULL UNIQUE,     -- SHA-256; o token em si nunca é gravado
    paired_by    TEXT NOT NULL,            -- qr, pin, local
    created_at   INTEGER NOT NULL,
    last_seen_at INTEGER NOT NULL,
    last_address TEXT
);
