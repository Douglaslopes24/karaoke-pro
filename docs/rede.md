# Rede, API e segurança

## Como os aparelhos encontram o karaokê

- **QR Code**: leva o endereço numérico e um bilhete de uso temporário (10 minutos, renovado na
  metade do tempo). Quem lê já entra pareado.
- **`karaoke.local`**: o servidor responde mDNS (RFC 6762) e anuncia os serviços
  `_karaokepro._tcp` e `_http._tcp` (RFC 6763). Se outro computador já usa o nome, passa para
  `karaoke-2.local`.
- **Endereço numérico + PIN** de 6 dígitos, para quando a câmera não ajuda.

A porta preferida é a 80, para o endereço não precisar de número. Se outro programa a ocupa, o
servidor abre na 8080 (ou na próxima livre) e avisa no painel.

## Papéis

| Papel | Pode |
| --- | --- |
| `display` | só acompanhar: televisão |
| `guest` | procurar músicas e pôr na fila |
| `operator` | tudo no palco: tocar, pausar, pular, volume, fila de todos |
| `admin` | também configurar o servidor: painel do PC |

O papel de quem entra é escolhido no painel e nunca é administrador.

## Segurança

O servidor aceita conexões da rede local, então não confia nela:

- Toda rota declara o papel mínimo. Uma rota sem regra é recusada, e um teste percorre todas.
- A identidade do aparelho é um cookie `HttpOnly` e `SameSite=Strict`; o banco guarda só o hash.
- O PIN trava depois de 5 erros: 30 segundos, dobrando até 15 minutos por endereço, com um limite
  geral para tentativas distribuídas.
- Requisições com `Host` que não seja deste computador são recusadas (DNS rebinding), assim como
  alterações e WebSocket vindos de outra origem (CSRF).
- As páginas têm `Content-Security-Policy` restrita ao próprio servidor.
- O HTTPS usa uma autoridade certificadora criada em cada instalação, com restrição de nomes: ela
  só vale para `.local`, `localhost` e faixas de IP privadas. A chave não sai do computador.

## WebSocket

Endereço `/ws`, uma conexão por tela. Mensagens JSON.

Do aparelho:

```json
{ "t": "subscribe", "topics": ["server", "queue"] }
{ "t": "unsubscribe", "topics": ["queue"] }
{ "t": "ping", "c": 1234.5 }
```

Do servidor:

```json
{ "t": "hello", "epoch": "9f2c…", "now": 88123.4, "device": { "id": "…", "role": "operator" } }
{ "t": "state", "topic": "queue", "rev": 41, "data": { } }
{ "t": "event", "topic": "playback", "name": "…", "data": { } }
{ "t": "pong", "c": 1234.5, "s": 88125.1 }
{ "t": "denied", "topic": "devices" }
{ "t": "access-changed" }
```

`epoch` muda quando o servidor reinicia; é o sinal para zerar as revisões. `pong` devolve a hora do
aparelho e a do servidor: o cliente fica com a medida de menor ida e volta do último minuto.

## Tópicos

| Tópico | Quem recebe | Conteúdo |
| --- | --- | --- |
| `server` | todos | nome, endereços, versão, configurações visíveis |
| `pairing` | televisão e painel | PIN e QR Code |
| `devices` | administrador | aparelhos pareados e conectados |
| `queue`, `participants`, `playlists` | controles | fila, cantores e listas |
| `library` | controles | total de músicas e versão do catálogo |
| `stage` | todos | fase, música, cantores, posição; evento `song-failed` |
| `sound` | todos | volumes, saída em uso, atraso, problema |
| `import`, `audio-devices` | administrador | leitura das pastas; dispositivos de som |

## Palco e som

| Rota | Papel | O que faz |
| --- | --- | --- |
| `GET /api/stage` | convidado | estado atual, igual ao tópico |
| `POST /api/stage/play` | operador | começa, adianta a contagem ou continua |
| `POST /api/stage/pause` | operador | pausa a música ou segura a contagem |
| `POST /api/stage/start` `{ itemId }` | operador | leva um pedido da fila direto ao palco |
| `POST /api/stage/skip` `{ take }` | operador | próxima música; `take` evita pular duas |
| `POST /api/stage/restart`, `/stop` | operador | recomeça; interrompe e devolve à fila |
| `POST /api/stage/seek` `{ positionMs }` | operador | vai a um ponto da música |
| `PUT /api/sound/volume` `{ music, guide }` | operador | volumes de 0 a 100 |
| `GET/PUT /api/settings/stage` | operador | emenda automática e tempos de troca |
| `GET/PUT /api/settings/sound` | administrador | saída, modo exclusivo, folga, atraso |
| `PUT /api/library/folders`, `POST /api/library/scan` | administrador | pastas e nova leitura |

Um comando que não faz sentido no momento devolve 409 com uma frase explicando.

## Erros da API

Todo erro tem o mesmo corpo, com um código estável e uma frase pronta para mostrar:

```json
{ "error": "pin_incorreto", "message": "PIN incorreto. Confira o número na televisão ou no computador." }
```
