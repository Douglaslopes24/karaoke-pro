# API

As três telas usam só esta API e o [WebSocket](rede.md#websocket). Corpos e respostas em JSON, nomes
em `camelCase`. Cada linha diz o papel mínimo; um teste confere esta página com o servidor.

- **Autenticação**: o cookie recebido em `POST /api/session`. A televisão usa um cookie próprio e
  acrescenta `?as=tv` às chamadas.
- **Sem corpo**: comandos que dão certo respondem 204.
- **Erros**: sempre o mesmo corpo, com um código estável e uma frase pronta para mostrar.

```json
{ "error": "pin_incorreto", "message": "PIN incorreto. Confira o número na televisão ou no computador." }
```

| Código | Quando |
| --- | --- |
| 400 | um valor não é aceito |
| 401 | o aparelho não está pareado |
| 403 | o papel do aparelho não permite, ou o pedido veio de outro site |
| 404 | o item não existe mais |
| 409 | o comando não faz sentido agora: pular sem ninguém no palco, por exemplo |
| 429 | PIN errado vezes demais; `retryAfterSeconds` diz quanto esperar |
| 503 | o banco não aceitou agora (`dados_indisponiveis`): disco cheio, arquivo preso por outro programa ou estragado; a mensagem diz qual |

## Aparelhos

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /healthz` | qualquer um | responde `ok` |
| `GET /api/info` | qualquer um | nome e versão do servidor |
| `GET /api/certificate` | qualquer um | certificado raiz, para instalar o aplicativo no Android |
| `GET /api/session` | qualquer um | se este aparelho está pareado e com qual papel |
| `POST /api/session` | qualquer um | pareia com `{ pin }` ou `{ ticket }`, mais `name`, `kind`, `platform` |
| `PATCH /api/session` | convidado | muda o nome deste aparelho: `{ name }` |
| `DELETE /api/session` | convidado | esquece este aparelho |
| `POST /api/session/handoff` | convidado | endereço para abrir em `karaoke.local` já pareado |
| `GET /api/devices` | administrador | aparelhos pareados e conectados |
| `PUT /api/devices/{id}` | administrador | `{ name, role }` |
| `DELETE /api/devices/{id}` | administrador | remove e desconecta na hora |
| `POST /api/pairing/pin` | administrador | sorteia outro PIN |

## Catálogo

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/home` | convidado | prateleiras da página inicial |
| `GET /api/songs` | convidado | busca: `q`, `artist`, `genre`, `letter`, `media`, `scored`, `favorites`, `favoritesOf`, `sort`, `offset`, `after`, `limit` |
| `GET /api/songs/{id}` | convidado | uma música, a referência de pontuação dela, as maiores notas (`marks`, uma por pessoa) e, em `scoring`, se a pontuação está ligada |
| `PUT /api/songs/{id}` | operador | corrige `title`, `artist`, `genre`, `year`, `lyricsOffsetMs` |
| `PUT /api/songs/{id}/favorite` | convidado | favorita da casa, ou de `?participant=` |
| `DELETE /api/songs/{id}/favorite` | convidado | desfaz |
| `GET /api/artists` | convidado | `q`, `letter`, `offset`, `after`, `limit` |
| `GET /api/artists/{id}` | convidado | um artista |
| `GET /api/genres` | convidado | gêneros e quantas músicas cada um tem |
| `GET /media/covers/{file}` | convidado, TV | capa |
| `GET /media/avatars/{file}` | convidado, TV | foto de participante |

As listas vêm em páginas: `limit` (até 200) e `offset`. Em ordem de nome, que é a das músicas sem busca e a
dos artistas, `after` é o último item que o aparelho já tem e vale mais que `offset`: o que entrou no meio
da lista não faz ninguém repetir nem sumir.

## Participantes, fila e listas

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/participants` | convidado | todos |
| `GET /api/participants/{id}/profile` | convidado | a ficha: quantas vezes cantou, posição no ranking, médias, últimas notas e melhores músicas |
| `POST /api/participants` | convidado | cadastra: `{ name, color }` |
| `PUT /api/participants/{id}` | convidado | só quem cadastrou, ou um operador |
| `DELETE /api/participants/{id}` | convidado | idem |
| `PUT /api/participants/{id}/avatar` | convidado | a imagem é o corpo do pedido |
| `DELETE /api/participants/{id}/avatar` | convidado | remove a foto |
| `GET /api/queue` | convidado | a fila, igual ao tópico |
| `POST /api/queue` | convidado | `{ songId, mode, duet, singers: [{ participantId, microphoneId }], next, competitionId }` |
| `PUT /api/queue/{id}` | convidado | altera um pedido; o de outro aparelho, só operador |
| `DELETE /api/queue/{id}` | convidado | retira um pedido; idem |
| `POST /api/queue/{id}/move` | operador | `{ beforeId }`; nulo manda para o fim |
| `DELETE /api/queue` | operador | esvazia |
| `POST /api/queue/save` | operador | guarda a fila como lista: `{ name }` |
| `GET /api/playlists` | convidado | listas guardadas |
| `GET /api/playlists/{id}` | convidado | as músicas de uma lista |
| `POST /api/playlists` | operador | `{ name, songIds }` |
| `PUT /api/playlists/{id}` | operador | muda o nome |
| `PUT /api/playlists/{id}/songs` | operador | troca as músicas e a ordem: `{ songIds }` |
| `POST /api/playlists/{id}/songs/{songId}` | operador | acrescenta uma |
| `DELETE /api/playlists/{id}` | operador | apaga a lista |
| `POST /api/playlists/{id}/queue` | operador | põe a lista na fila: `{ shuffle }` |

## Palco e som

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/stage` | convidado, TV | estado atual, igual ao tópico |
| `POST /api/stage/play` | operador | começa, adianta a contagem ou continua |
| `POST /api/stage/start` | operador | leva um pedido da fila direto ao palco: `{ itemId }` |
| `POST /api/stage/pause` | operador | pausa a música ou segura a contagem |
| `POST /api/stage/skip` | operador | próxima música; com `{ take }`, dois toques não pulam duas |
| `POST /api/stage/restart` | operador | recomeça |
| `POST /api/stage/seek` | operador | vai a um ponto: `{ positionMs }` |
| `POST /api/stage/stop` | operador | interrompe e devolve a música à fila |
| `PUT /api/sound/volume` | operador | `{ music, guide }`, de 0 a 100 |
| `POST /api/sound/test` | administrador | toca um som de teste |

## Microfones

O tópico [`microphones`](rede.md#tópicos) traz o cadastro, o estado de cada um e quem canta com qual.
Os medidores ao vivo vêm no tópico `meters`, só enquanto alguém assina.

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/microphones` | convidado, TV | o mesmo que o tópico |
| `POST /api/microphones` | administrador | cadastra um canal de uma entrada: `{ deviceId, channel, name }`, canal a partir de zero |
| `PATCH /api/microphones/{id}` | operador | só os campos que mudam: `name`, `gainDb`, `monitor`, `volume`, `bass`, `mid`, `treble`, `noise` (`off`, `light`, `strong`), `effects`, `participantId`; `deviceId`, `channel` e `exclusive`, só administrador |
| `DELETE /api/microphones/{id}` | administrador | retira |
| `POST /api/microphones/{id}/calibration` | operador | toca bipes por uns 5 segundos (10 se eles discordarem e for preciso repetir) e devolve `{ outputId, outputName, totalMs, spreadMs, measuredAt }`; 409 com o motivo quando não dá |

## Pontuação e apresentações

A nota da música do palco vem no tópico [`score`](rede.md#tópicos). Como ela é calculada está em
[pontuacao.md](pontuacao.md).

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/stage/melody` | convidado, TV | as notas que cada microfone deve cantar na música do palco; 204 quando ela não é avaliada |
| `GET /api/performances` | convidado | o histórico, do mais novo ao mais antigo: `participant`, `song`, `offset`, `limit` |
| `GET /api/performances/{id}` | convidado, TV | uma apresentação: quem cantou, as notas e os motivos quando não há nota |
| `DELETE /api/performances/{id}` | operador | apaga do histórico; recordes, rankings e competições se refazem sem ela |
| `PUT /api/performances/{id}/singers` | operador | corrige quem cantou, na mesma ordem: `{ participants: [id, …] }`, a mesma quantidade de pessoas |
| `GET /api/performances/{id}/analysis` | convidado, TV | a comparação com a melodia: cada nota, cada linha e o traço da voz; 404 se não há mais o detalhe, que fica guardado das 2000 apresentações mais novas |
| `POST /api/performances/{id}/verify` | operador | refaz a conta a partir das medidas guardadas: `{ matches, engine, voices }` |
| `GET /api/ranking` | convidado, TV | `period` (`night`, até as 6 da manhã; `month`; `all`) e `by` (`best`, `average`, `duels`): `{ since, singers }` |

## Competições

As que estão valendo e a última encerrada chegam ao vivo no tópico [`scoreboard`](rede.md#tópicos).
Uma apresentação vale para a competição quando o pedido na fila leva `competitionId`.

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/competitions` | convidado | todas, primeiro as que estão valendo: `offset`, `limit` |
| `GET /api/competitions/{id}` | convidado | uma, com a classificação ou a chave |
| `POST /api/competitions` | operador | `{ name, kind, songsEach, participants: [id, …] }`; `kind` é `league` (pontos corridos) ou `knockout` (mata-mata, com sorteio) |
| `PATCH /api/competitions/{id}` | operador | `{ name, ended }`: muda o nome, encerra como está ou volta a valer |
| `DELETE /api/competitions/{id}` | operador | apaga a competição; as apresentações continuam no histórico |
| `POST /api/competitions/{id}/entries` | operador | inscreve nos pontos corridos: `{ participantId }` |
| `DELETE /api/competitions/{id}/entries/{participant}` | operador | retira a inscrição |
| `PUT /api/competitions/{id}/matches/{round}/{slot}` | operador | decide um confronto fora do palco: `{ winnerId }`; nulo desfaz |

## Televisão

| Rota | Papel | O que faz |
| --- | --- | --- |
| `POST /api/screen` | administrador, TV | a tela conta quais formatos de vídeo mostra: `{ plays }` |
| `PUT /api/screen/sync-test` | administrador | liga ou desliga o teste de imagem e som: `{ enabled }`; 409 com música no palco |
| `GET /api/screen/wall` | operador, TV | músicas dos cartazes da tela de espera |
| `GET /api/stage/sheet` | operador, TV | letra, vídeo e CD+G da música do palco; 204 sem ninguém |
| `POST /api/stage/video-problem` | administrador, TV | o vídeo não abriu: `{ take, message }` |
| `GET /media/songs/{id}/video` | operador, TV | o vídeo já no formato da tela, com pedidos por faixa |
| `GET /media/songs/{id}/cdg` | operador, TV | as imagens do disco de karaokê |

## Biblioteca

| Rota | Papel | O que faz |
| --- | --- | --- |
| `PUT /api/library/folders` | administrador | `{ folders: [{ path, order }], demoSongs }` |
| `GET /api/library/browse` | administrador | pastas do computador, para escolher na tela |
| `POST /api/library/scan` | administrador | lê as pastas de novo: `{ rereadAll }` |
| `GET /api/library/problems` | administrador | arquivos que não puderam ser usados, e por quê |
| `GET /api/library/prepared` | administrador | espaço usado pelos vídeos convertidos |
| `DELETE /api/library/prepared` | administrador | apaga os que não estão na fila |

## Configurações

`GET` devolve a seção inteira. `PATCH` recebe só os campos que mudam e devolve o resultado, já
trazido para dentro dos limites: dois aparelhos mexendo ao mesmo tempo não desfazem um ao outro.
`sound`, `mix`, os volumes e os microfones valem na hora, mesmo que o banco ainda não aceite; as outras
seções respondem 503 e continuam como estavam.

| Rota | Papel | Campos |
| --- | --- | --- |
| `GET /api/settings/server` | administrador | nome, portas, HTTPS, papel de quem entra, PIN ligado |
| `PATCH /api/settings/server` | administrador | |
| `GET /api/settings/stage` | operador | emenda automática e tempos de troca |
| `PATCH /api/settings/stage` | operador | |
| `GET /api/settings/scoring` | operador | ligada ou não, peso das quatro partes, tolerâncias, o que aparece na televisão |
| `PATCH /api/settings/scoring` | operador | |
| `GET /api/settings/sound` | administrador | saída, modo exclusivo, folga, atraso |
| `PATCH /api/settings/sound` | administrador | |
| `GET /api/settings/mix` | operador | graves, agudos e equalizador da música; eco, reverb e corte da microfonia nas vozes |
| `PATCH /api/settings/mix` | operador | |
| `GET /api/settings/screen` | administrador | tamanho da letra, margem, adiantamento da imagem |
| `PATCH /api/settings/screen` | administrador | |
| `GET /api/settings/desktop` | administrador | monitor da televisão, abertura automática |
| `PATCH /api/settings/desktop` | administrador | |
| `GET /api/settings/setup` | administrador | se o assistente inicial já foi concluído |
| `PATCH /api/settings/setup` | administrador | |

## Computador

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/system` | administrador | versão, memória, processador, linhas de execução, arquivos abertos, banco, sistema; em `copiedAt`, a última cópia do banco; `isDamaged` e `restoration` dizem se ele está estragado e de que cópia voltou |
| `GET /api/system/log` | administrador | últimos registros |
| `POST /api/system/backup` | administrador | copia o banco agora |
| `POST /api/shell/tv` | administrador | abre ou fecha a janela da televisão: `{ enabled }` |
| `POST /api/shell/startup` | administrador | abrir junto com o Windows: `{ enabled }` |
