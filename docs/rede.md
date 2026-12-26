# Rede e segurança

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
{ "t": "event", "topic": "stage", "name": "sheet-changed", "data": { } }
{ "t": "pong", "c": 1234.5, "s": 88125.1 }
{ "t": "denied", "topic": "devices" }
{ "t": "access-changed" }
```

`epoch` muda quando o servidor reinicia; é o sinal para zerar as revisões.

`pong` devolve a hora do aparelho e a do servidor. O cliente mede ao conectar, ao voltar para a tela e a
cada quatro segundos, e usa a medida em que menos se pode errar: a de menor ida e volta, com um desconto
pelo tempo que já passou desde ela, porque dois relógios nunca andam exatamente juntos. Se o computador ou
o aparelho dormiu, as medidas antigas deixam de combinar com a nova e são jogadas fora.

Um aparelho que manda mais de 100 mensagens num segundo espera o segundo acabar; os outros não percebem.
Uma tela que não responde por 15 segundos é desligada e volta quando puder.

## Tópicos

| Tópico | Quem recebe | Conteúdo |
| --- | --- | --- |
| `server` | todos | nome, endereços, versão, configurações visíveis |
| `pairing` | operador e televisão | PIN e QR Code |
| `devices` | administrador | aparelhos pareados e conectados |
| `queue`, `participants` | todos | fila e cantores |
| `playlists` | controles | listas guardadas |
| `library` | todos | total de músicas e versão do catálogo |
| `stage` | todos | fase, música, cantores, de quem é a vez no duelo em rodadas, posição; eventos `song-failed` e `sheet-changed` |
| `sound` | todos | volumes, tom da música, efeitos das vozes, saída em uso, atraso da placa e o acertado à mão, problema |
| `output-level` | operador | o que sai nas caixas, 20 vezes por segundo: o pico e quanto a proteção segurou, em decibéis |
| `screen` | todos | tamanho da letra, margem, adiantamento da imagem, teste de imagem e som no ar |
| `microphones` | todos | microfones cadastrados, estado, quem canta com qual, medição em andamento |
| `meters` | operador | nível, voz, nota e cortes de microfonia de cada microfone, 20 vezes por segundo; assinar mantém os microfones abertos |
| `score` | todos | a nota da música do palco: o que já passou de cada microfone, o motivo quando não há nota e, no fim, a apresentação guardada; evento `performance` |
| `scoreboard` | todos | as competições que estão valendo e a última encerrada; `version` muda quando muda algum ranking, recorde ou ficha |
| `voice` | todos | a voz de cada microfone sobre a melodia, 20 vezes por segundo: números de três em três (tempo, altura, acerto) dos últimos 600 ms |
| `import`, `audio-devices` | administrador | leitura das pastas; saídas e entradas de som |
| `shell` | administrador | monitores e janela da televisão deste computador |

As rotas HTTP estão em [API](api.md).
