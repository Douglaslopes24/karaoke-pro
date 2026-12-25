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

## Erros da API

Todo erro tem o mesmo corpo, com um código estável e uma frase pronta para mostrar:

```json
{ "error": "pin_incorreto", "message": "PIN incorreto. Confira o número na televisão ou no computador." }
```
