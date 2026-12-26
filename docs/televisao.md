# Televisão

A tela da televisão é uma página (`src/web/tv`) que o programa abre em tela cheia no segundo
monitor. Qualquer navegador da rede também serve: abra `/tv` e entre com o PIN. Ela só mostra; quem
decide o que está no palco é o servidor.

| Momento | O que aparece |
| --- | --- |
| Espera | cartazes de músicas da casa, revezados com o ranking da noite e as competições; próximos da fila, QR Code e PIN |
| Chamada | quem canta, com qual microfone, a música, a contagem para começar, o que está em jogo e a nota a bater; se for o caso, por que esta não vale nota |
| Apresentação | vídeo, disco CD+G ou fundo próprio; letra pintada no tempo; faixa de notas; a nota até aqui; quem canta e quem vem depois |
| Resultado | a nota, a categoria, o boletim com os quatro critérios, o melhor verso e quem vem depois |

## Imagem junto do som

O som sai pela placa do PC, e a imagem o segue. A corrente inteira:

1. A placa informa qual ponto da música está saindo da caixa ([áudio](audio.md)).
2. O servidor publica `{ ms, at, moving }`: o ponto da música num instante do relógio dele.
3. A página conhece a diferença entre o relógio dela e o do servidor, pela medida de menor ida e
   volta do último minuto.
4. Cada quadro é desenhado para o momento em que vai aparecer, não para o momento em que é feito.

A posição não é enviada a cada instante. Se a conexão cair, a letra e o vídeo continuam no tempo;
depois de 3 segundos aparece um aviso, que some sozinho na volta.

O atraso da própria televisão ao processar a imagem não é visível para o computador, e o de um
receiver ou de uma caixa Bluetooth também não. Os dois são acertados num controle só, em **Painel ›
Televisão › Imagem e som juntos**: para um lado ele adianta a imagem (`pictureLagMs`), para o outro
conta a demora do som (`outputDelayMs`), que a [análise da voz](audio.md) também usa.

### Teste de imagem e som

Uma bola quica na televisão e as caixas estalam. O estalo sai em cada segundo inteiro do relógio do
servidor, na hora em que é ouvido; a bola toca o chão no mesmo segundo, na hora em que é vista. Quem
olha mexe no controle até os dois baterem juntos.

O teste para sozinho depois de três minutos, quando alguém é chamado ao palco ou quando se sai da
página do painel. `tests/e2e/som.spec.ts` confere a hora da batida pela altura da bola em cada quadro.

### Vídeo

O vídeo toca mudo e nunca manda no tempo. A cada quadro a página compara o carimbo dele com o ponto
da música:

| Afastamento | Correção |
| --- | --- |
| até 22 ms | nenhuma: ninguém percebe |
| até 400 ms | velocidade entre 0,92 e 1,08 até ficar a menos de 7 ms |
| mais que isso, por três quadros | salto, já contando o tempo que os saltos levam neste computador |

O ponto do vídeo soma `#VIDEOGAP`, dos arquivos UltraStar, e o tempo escrito no começo do arquivo:
muitos vídeos não começam em zero.

O teste `tests/e2e/palco.spec.ts` toca um vídeo com o número de cada quadro desenhado na imagem e
compara com a música sem usar nada do programa. Ele falha se a imagem típica estiver a 45 ms ou mais
do som, no começo, depois de pular, em pausa, ao continuar e depois de recarregar a página.

## Vídeos de qualquer formato

A tela conta ao servidor o que sabe mostrar (`POST /api/screen`) e ele escolhe o caminho mais curto:

1. **Original**, se a tela já entende.
2. **Copiar** para outra embalagem, sem mexer na imagem: segundos.
3. **Converter** para H.264, pela placa de vídeo quando há, ou VP8, que abre em todo lugar.

Isso acontece com as cinco próximas da fila, uma por vez e com prioridade baixa. Enquanto um vídeo
não fica pronto a música toca do mesmo jeito, com a letra sobre o fundo próprio, e ele entra no ponto
certo quando estiver. Se a tela disser que não conseguiu abrir, o servidor tenta o passo seguinte.

Os preparados ficam em `preparados/`, até 12 GB e deixando sempre 3 GB livres no disco. Saem os
usados há mais tempo, nunca os da fila.

## Letra

- Uma linha é a da vez, no alto; as próximas ficam abaixo, mais apagadas. A troca acontece um pouco
  antes de a linha ser cantada, para dar tempo de ler.
- A tinta avança sílaba por sílaba quando o arquivo traz esses tempos (UltraStar, KAR, LRC com
  palavras). Com tempo só por linha, ela atravessa a linha inteira.
- Depois de 4 segundos de silêncio a entrada é contada; numa pausa de 10 ou mais aparece quanto falta.
- A linha comprida é dividida no menor número de fileiras que cabe, com larguras parecidas.

### Quem canta cada linha

`VoicePlan` decide, e a pontuação usa a mesma regra.

| Apresentação | Música com uma voz | Música com duas vozes escritas |
| --- | --- | --- |
| Solo, duelo, grupo | todas as linhas | todas; se as vozes se sobrepõem, cada uma no seu lado |
| Dueto alternado | troca a cada duas linhas ou ao fim da estrofe | as partes escritas |
| Dueto junto | as duas pessoas em todas | idem; se as vozes se sobrepõem, as partes escritas |
| Dueto em partes | igual ao solo: não há partes para dividir | as partes escritas |

## Faixa de notas

Entre o cabeçalho e a letra fica a melodia que cada microfone deve cantar (`GET /api/stage/melody`),
em páginas de até 9 segundos que viram junto com a letra. Um semitom tem a mesma altura em todas as
páginas.

| Na tela | Quer dizer |
| --- | --- |
| barra apagada | nota que ainda vem |
| barra cheia de tinta | trecho cantado na altura certa |
| traço fino | altura em que a voz está, fora da nota |
| bolinha | a voz agora |
| barra com estrela | nota dourada, vale mais |
| barra listrada | trecho falado: só o ritmo conta |
| só o contorno | trecho livre, sem nota |

A voz chega pelo tópico `voice`, a cada 50 ms, já no ponto da música em que foi cantada e na oitava
da melodia. Com um microfone sem atraso medido, a linha se acerta depois das primeiras notas.

- **Duas vozes**: amarelo e azul, as mesmas cores da letra. Na nota que as duas cantam, cada uma pinta
  a sua metade.
- **Letras diferentes ao mesmo tempo**: cada voz tem a sua faixa, junto da sua letra.
- **Letra na imagem** (CD+G e vídeos prontos de karaokê): não há faixa, porque ela taparia a letra.

No fim de cada linha aparece um carimbo, de "Quase" a "Perfeito". Abaixo de 40 pontos não aparece nada.
Em **Painel › Pontuação** dá para esconder a faixa e a nota ao vivo.

## Resultado

Fica 18 segundos na tela, ou o tempo escolhido em **Painel › Pontuação**. Quando a próxima música é
chamada, o cartaz dela é colado por cima. A comparação completa fica no **Placar** do tablet.

| Nota | Categoria |
| --- | --- |
| 95 ou mais | Lenda do palco |
| 85 | Voz de ouro |
| 75 | Estrela da noite |
| 60 | Mandou bem |
| 40 | No caminho |
| menos | Valeu a coragem |

- **Uma voz**: nota, boletim, a tendência da afinação e das entradas, e o verso mais bem cantado com a
  voz desenhada sobre a melodia.
- **Duas vozes**: metade do cartaz para cada uma; no duelo, quem venceu; no dueto, a nota conjunta.
- **Recorde**: um carimbo diz qual foi e quanto era a marca anterior.
- **Competição**: quem segue na chave, quem venceu, ou que o duelo se repete e por quê.
- **Verso a verso**: uma barra para cada linha da letra.
- **Captura ruim**: com ressalva, a nota vem com o motivo; sem confiança, só o motivo, sem número.
- **Sem melodia, sem microfone ou música interrompida**: não há cartaz; a festa segue.

## Disco de karaokê (CD+G)

As imagens são desenhadas na página, a 300 pacotes por segundo da música: blocos, blocos com XOR,
moldura, rolagem, paleta e cor transparente. Voltar na música refaz o desenho desde o começo, então
qualquer ponto mostra a imagem certa.

## Quadro técnico

A tecla **D** mostra a conexão e a precisão do relógio, os quadros por segundo, o ponto da música e o
afastamento do vídeo em relação ao som.
