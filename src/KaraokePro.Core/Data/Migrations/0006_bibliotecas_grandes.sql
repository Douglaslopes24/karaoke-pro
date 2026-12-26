-- Etapa 9: bibliotecas de dezenas de milhares de músicas.

-- Quais valem pontos, sem abrir as melodias: cada uma ocupa uma página inteira do arquivo.
CREATE INDEX song_references_usable ON song_references (song_id) WHERE problem IS NULL;
